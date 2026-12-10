using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using WoD.Sdk.Beta.Be.Foundation.Options;

namespace WoD.Sdk.Beta.Be.Identity.Core.Endpoints;

/// <summary>Opts the account HTTP API's email support and its sign-up switch into an identity registration.</summary>
public static class AccountEndpointIdentityBuilderExtensions
{
    /// <summary>
    /// Register <see cref="UserAccountMailService"/> with <see cref="UserAccountEmailSettings"/> bound live from
    /// the container's <c>UserAccounts:Emails</c> section, <see cref="SignUpOptions"/>, <see cref="SignInMethodOptions"/>, and the credential routes' rate-limit
    /// policy (<see cref="AccountRateLimitPolicyConstants.Credentials"/>); map the API with <c>MapUserAccountEndpoints</c>.
    /// </summary>
    /// <param name="builder">The identity builder.</param>
    /// <param name="signUp">Optional sign-up mode, by invitation only by default; the host section <c>Identity:SignUp</c> is applied last.</param>
    /// <param name="methods">Optional method switches, every one on by default; the host section <c>Identity:Methods</c> is applied last.</param>
    public static IdentityBuilder AddAccountEndpoints(this IdentityBuilder builder, Action<SignUpOptions>? signUp = null, Action<SignInMethodOptions>? methods = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var services = builder.Services;
        if (!services.Any(descriptor => descriptor.ServiceType == typeof(IOptionsChangeTokenSource<UserAccountEmailSettings>)))
        {
            services.AddOptions<UserAccountEmailSettings>()
                .Configure<IServiceProvider>((settings, provider) =>
                    provider.GetService<IConfiguration>()?.GetSection(UserAccountEmailSettings.SectionName).Bind(settings));
            services.AddSingleton<IOptionsChangeTokenSource<UserAccountEmailSettings>>(provider =>
                new ConfigurationChangeTokenSource<UserAccountEmailSettings>(
                    (IConfiguration?)provider.GetService<IConfiguration>()?.GetSection(UserAccountEmailSettings.SectionName)
                        ?? new ConfigurationBuilder().Build()));
        }

        services.AddModuleOptions(
            SignUpOptions.SectionName,
            signUp,
            options => options
                .Validate(o => Enum.IsDefined(o.Mode), "Identity:SignUp:Mode must be Invite or Open.")
                .Validate(
                    o => Enum.IsDefined(o.Profile.DisplayName) && Enum.IsDefined(o.Profile.Picture),
                    "Identity:SignUp:Profile:DisplayName and :Picture must be Off, Optional or Required."));
        services.AddModuleOptions(SignInMethodOptions.SectionName, methods, _ => { });
        services.TryAddScoped<UserAccountMailService>();
        services.AddAccountRateLimit();
        return builder;
    }
}
