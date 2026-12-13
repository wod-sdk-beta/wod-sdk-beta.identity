using Microsoft.AspNetCore.Authentication;
using WoD.Sdk.Beta.Be.Identity.Core.AccessChanges;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using WoD.Sdk.Beta.Be.Caching.Core;
using WoD.Sdk.Beta.Be.Foundation.Options;
using WoD.Sdk.Beta.Be.Identity.Core.Passwords;
using WoD.Sdk.Beta.Be.Web.ErrorTranslation;
using WoD.Sdk.Beta.Be.Identity.Core.OneTimeCodes;
using WoD.Sdk.Beta.Be.Identity.Core.Retention;
using WoD.Sdk.Beta.Be.Identity.Otp;

namespace WoD.Sdk.Beta.Be.Identity.Core;

/// <summary>DI entry point for identity core — the mandatory slice every app starts from.</summary>
public static class IdentityCoreServiceCollectionExtensions
{
    /// <summary>
    /// Register identity core: options, the <see cref="UserAccountService"/> facade, the principal factory, the ru and uz
    /// texts of <see cref="IdentityErrorCodeConstants"/> for error translation, and the Module's own database —
    /// <see cref="IdentityDbContext"/> with its user store, and the embedded SQL as the be sdk migration set
    /// <see cref="IdentityDatabaseOptions.MigrationSetName"/>. It also starts the retention jobs of <see cref="IdentityRetentionIdentityBuilderExtensions.AddIdentityRetention"/>.
    /// Chain further slices on the returned builder.
    /// </summary>
    /// <remarks>
    ///   - the rules come from <paramref name="configure"/>, then the host sections <c>Identity:Password</c>,
    ///     <c>Identity:SignIn</c> and <c>Identity:Lockout</c>, which are applied last; a value invalid on its own fails the start
    ///   - the database comes from <paramref name="configureDatabase"/>, then the host section <c>Identity:Database</c>
    ///   - the host applies the set with the be sdk's boot or deploy helpers (<c>MigrateBespokeOnStartupAsync</c>,
    ///     <c>MigrateBespokeForDeployAsync</c>) beside its own sets
    /// </remarks>
    /// <param name="services">The service collection.</param>
    /// <param name="configure">Optional identity options.</param>
    /// <param name="configureDatabase">Optional database options: engine, schema, connection and the schema owner kind.</param>
    public static IdentityBuilder AddUserAccounts(
        this IServiceCollection services,
        Action<IdentityCoreOptions>? configure = null,
        Action<IdentityDatabaseOptions>? configureDatabase = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddValidatedOptions<IdentityCoreOptions>(
            configure,
            builder => builder
                .Validate(options => options.Password.MinLength > 0, "IdentityCoreOptions.Password.MinLength must be positive.")
                .Validate(
                    options => options.Password.MaxLength >= options.Password.MinLength,
                    "IdentityCoreOptions.Password.MaxLength must not be below MinLength.")
                .Validate(
                    options => options.Password.RequiredUniqueChars >= 0 && options.Password.RequiredUniqueChars <= options.Password.MaxLength,
                    "IdentityCoreOptions.Password.RequiredUniqueChars must lie between 0 and MaxLength.")
                .Validate(options => options.Lockout.MaxFailedAttempts > 0, "IdentityCoreOptions.Lockout.MaxFailedAttempts must be positive.")
                .Validate(options => options.Lockout.DefaultLockout > TimeSpan.Zero, "IdentityCoreOptions.Lockout.DefaultLockout must be positive.")
                .Validate(
                    options => Enum.IsDefined(options.Password.Change.Confirmation),
                    "Identity:Password:Change:Confirmation must be None, Code or Link.")
                .Validate(options => options.Password.Change.Lifetime > TimeSpan.Zero, "Identity:Password:Change:Lifetime must be positive.")
                .Validate(
                    options => options.Password.Change.Confirmation != PasswordChangeConfirmationType.Link || options.Password.Change.IsLinkTemplateValid,
                    "Identity:Password:Change:LinkTemplate must hold {token} when Confirmation is Link."));
        services.AddOptions<IdentityCoreOptions>().PostConfigure<IServiceProvider>((options, provider) =>
        {
            // Host configuration comes last, so an environment changes the rules without a rebuild.
            if (provider.GetService<IConfiguration>() is not { } configuration)
                return;

            configuration.GetSection(PasswordOptions.SectionName).Bind(options.Password);
            configuration.GetSection(SignInOptions.SectionName).Bind(options.SignIn);
            configuration.GetSection(LockoutOptions.SectionName).Bind(options.Lockout);
        });
        // The same three sections as a record of their own, so config check follows their members and refuses a misspelt key.
        services.AddModuleOptions<IdentityRuleSettings>(IdentityRuleSettings.SectionName, configure: null);
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddScoped<UserAccountService>();
        services.TryAddScoped<IOtpRepository, EfOtpRepository>();
        services.TryAddScoped<UserClaimsPrincipalFactory>();
        services.AddScoped<IClaimsTransformation, CurrentAccessClaimsTransformation>();

        // The cookie principal is cached only where the host registered an ICacheRepository (AddHybridCaching): a library imposes none.
        services.AddHttpContextAccessor();
        services.TryAddScoped<RequestUser>();
        services.TryAddSingleton(provider => new PrincipalCache(provider.GetService<ICacheRepository>()));
        services.TryAddScoped(provider => new PrincipalCacheInvalidator(provider.GetRequiredService<IdentityDbContext>(), provider.GetService<ICacheRepository>()));
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAccessChangeHandler, PrincipalCacheAccessChangeHandler>());
        services.AddIdentityDatabase(configureDatabase);

        // The texts left core with Identity; the contract carries them and the module contributes them, once per culture.
        foreach (var (culture, messages) in IdentityErrorTextConstants.Messages)
            services.AddErrorTexts(culture, messages);

        // Rows that only grow leave on schedule unless the host turns the jobs off (Identity:Retention:Interval).
        return new IdentityBuilder(services).AddIdentityRetention();
    }
}
