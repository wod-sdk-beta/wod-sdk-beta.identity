using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using OpenIddict.Server;
using OpenIddict.Server.AspNetCore;
using WoD.Sdk.Beta.Be.Foundation.Options;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Core.AccessChanges;
using WoD.Sdk.Beta.Be.Identity.Core.Organizations;
using WoD.Sdk.Beta.Be.Identity.Core.Sessions;
using WoD.Sdk.Beta.Be.Identity.Core.Signals;
using WoD.Sdk.Beta.Be.Identity.Keys;
using WoD.Sdk.Beta.Be.Identity.Signals;
using WoD.Sdk.Beta.Be.Jobs.Core;
using WoD.Sdk.Beta.Be.Messaging;
using WoD.Sdk.Beta.Be.Messaging.Webhooks;
using WoD.Sdk.Beta.Be.Messaging.Webhooks.Issuers;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace WoD.Sdk.Beta.Be.Identity.OidcServer;

/// <summary>Turns an identity registration into an OpenID Connect provider.</summary>
public static class OidcServerIdentityBuilderExtensions
{
    /// <summary>
    /// Register the OpenID Connect server over the Module's store: OpenIddict's server with its EF Core stores on
    /// <see cref="IdentityDbContext"/>, the authorization code flow with PKCE (S256 only) and rotating refresh tokens,
    /// client credentials and token exchange for the clients that name them, discovery, JWKS, userinfo and end-session; keys from <see cref="ISigningKeySource"/> (the settings by default),
    /// checked at boot; and the clients of <see cref="OidcServerOptions.Clients"/>, seeded at startup. Map the
    /// pass-through endpoints with <c>MapOidcServerEndpoints</c> behind <c>UseAuthentication</c>.
    /// </summary>
    /// <remarks>
    ///   - the response modes are <c>query</c> and <c>fragment</c>; <c>form_post</c> is refused (<c>invalid_request</c>) and not advertised
    ///   - no implicit or password grant; access tokens are unencrypted JWTs that resource servers
    ///     verify offline against the JWKS, while codes and refresh tokens stay encrypted
    ///   - the authorization endpoint reads the cookie sign-in session (<c>MapUserAccountEndpoints</c> with
    ///     <c>useCookies</c>) and sends a person without one to <see cref="OidcServerOptions.SignInPath"/>
    ///   - with the sessions slice, every grant hangs off the sign-in session's <c>sid</c>: the tokens carry it, the token
    ///     and userinfo endpoints refuse an ended session, and revoking the session revokes its grants and tokens
    ///   - a boot fails closed on unusable keys, and on ephemeral keys outside a local run
    ///   - the endpoints answer HTTPS only; a local run with an <c>http</c> issuer (a <c>*.localhost</c> name) lifts that, a deployed boot never does
    /// </remarks>
    /// <param name="builder">The identity builder from <c>AddUserAccounts</c>.</param>
    /// <param name="configure">Optional server options; the host section <c>Identity:Server</c> is applied last.</param>
    public static IdentityBuilder AddOidcServer(this IdentityBuilder builder, Action<OidcServerOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var services = builder.Services;

        services.AddModuleOptions(OidcServerOptions.SectionName, configure);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<OidcServerOptions>, OidcServerOptionsValidator>());
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<ISigningKeySource, SettingsSigningKeySource>();
        services.TryAddScoped<OidcClaimMapper>();
        services.TryAddScoped<OidcClientSeeder>();
        services.TryAddScoped<OidcSessionRevocationHandler>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<ISessionRevocationHandler, OidcSessionRevocationHandler>(provider => provider.GetRequiredService<OidcSessionRevocationHandler>()));
        AddSignals(services);
        AddStorePrune(services);
        AddKeysCheck(services);
        services.AddHostedService<OidcClientSeedingService>();

        services.AddOpenIddict()
            .AddCore(core =>
            {
                core.UseEntityFrameworkCore()
                    .UseDbContext<IdentityDbContext>()
                    .ReplaceDefaultEntities<IdentityOidcApplicationEntity, IdentityOidcAuthorizationEntity, IdentityOidcScopeEntity, IdentityOidcTokenEntity, Guid>();

                // A client's previous secret stays valid beside its current one while the setting names it.
                core.ReplaceApplicationManager(typeof(OidcApplicationManager<>));
            })
            .AddServer(server =>
            {
                server.SetAuthorizationEndpointUris(Relative(OidcServerPathConstants.Authorization))
                    .SetTokenEndpointUris(Relative(OidcServerPathConstants.Token))
                    .SetUserInfoEndpointUris(Relative(OidcServerPathConstants.UserInfo))
                    .SetEndSessionEndpointUris(Relative(OidcServerPathConstants.EndSession))
                    .SetIntrospectionEndpointUris(Relative(OidcServerPathConstants.Introspection))
                    .SetConfigurationEndpointUris(Relative(OidcServerPathConstants.Configuration))
                    .SetJsonWebKeySetEndpointUris(Relative(OidcServerPathConstants.JsonWebKeySet));

                server.AllowAuthorizationCodeFlow()
                    .AllowRefreshTokenFlow()
                    .AllowClientCredentialsFlow()
                    .AllowTokenExchangeFlow()
                    .RequireProofKeyForCodeExchange()
                    .DisableAccessTokenEncryption();

                server.RegisterScopes(Scopes.OpenId, Scopes.Profile, Scopes.Email, Scopes.Phone, Scopes.OfflineAccess);
                server.RegisterClaims([.. OidcClaimMapper.IssuedClaimTypes]);

                // The default content policy's form-action 'self' blocks the auto-posted form, so the mode would only fail; the BFF uses query.
                server.Configure(options => options.ResponseModes.Remove(ResponseModes.FormPost));

                server.AddEventHandler(ActiveKeySelectionHandler.Descriptor);
                server.AddEventHandler(OidcServiceTokenEntryHandler.Descriptor);
                server.AddEventHandler(OidcServiceTargetCheckHandler.Descriptor);
                server.RemoveEventHandler(OpenIddictServerHandlers.Introspection.ValidateAuthorizedParty.Descriptor);
                server.AddEventHandler(OidcLiveTokenCheckHandler.Descriptor);
                server.UseAspNetCore()
                    .EnableAuthorizationEndpointPassthrough()
                    .EnableTokenEndpointPassthrough()
                    .EnableUserInfoEndpointPassthrough()
                    .EnableEndSessionEndpointPassthrough();
            });

        // Settings read late, so a host's configuration (a test host's included) reaches them; the keys check runs at boot.
        services.AddOptions<OpenIddictServerOptions>()
            .Configure<OidcServerOptions>(static (server, options) =>
            {
                server.Issuer = options.Issuer;
                server.AuthorizationCodeLifetime = options.AuthorizationCodeLifetime;
                server.AccessTokenLifetime = options.AccessTokenLifetime;
                server.IdentityTokenLifetime = options.IdentityTokenLifetime;
                server.RefreshTokenLifetime = options.RefreshTokenLifetime;
                server.CodeChallengeMethods.Clear();
                server.CodeChallengeMethods.Add(CodeChallengeMethods.Sha256);

                // Only a person's access token can be exchanged, the authenticated client is the actor, and only registered resources and scopes pass.
                server.SubjectTokenTypes.Clear();
                server.SubjectTokenTypes.Add(TokenTypeIdentifiers.AccessToken);
                server.ActorTokenTypes.Clear();
                server.Resources.UnionWith(options.Resources.Where(resource => Uri.IsWellFormedUriString(resource.Uri, UriKind.Absolute)).Select(resource => new Uri(resource.Uri, UriKind.Absolute)));
                server.Scopes.UnionWith(options.Resources.SelectMany(resource => resource.Scopes));
            })
            .ValidateOnStart();
        services.AddSingleton<IConfigureOptions<OpenIddictServerOptions>, ServerKeyConfiguration>();
        AddTransportSecurity(services);
        return builder;
    }

    /// <summary>
    /// The certificates' expiry: the <c>identity-keys</c> health check, and a daily job that logs a warning while a certificate
    /// role is near its end or has none valid. Every replica runs it.
    /// </summary>
    private static void AddKeysCheck(IServiceCollection services)
    {
        services.TryAddSingleton<ServerKeysHealthCheck>();
        services.AddHealthChecks().AddCheck<ServerKeysHealthCheck>(ServerKeysHealthCheck.Name, tags: ["ready"]);
        services.AddPeriodicJob<ServerKeysHealthCheck>(
            ServerKeysHealthCheck.WarningJobName,
            static (check, cancellationToken) => check.WarnAsync(cancellationToken),
            static (job, _) =>
            {
                job.Interval = TimeSpan.FromDays(1);
                job.InitialDelay = TimeSpan.FromMinutes(1);
            });
    }

    /// <summary>
    /// The prune: OpenIddict keeps every token and authorization, so a periodic job removes the used-up ones past
    /// <see cref="OidcServerOptions.StoreRetention"/>. Every replica runs it; each pass is idempotent.
    /// </summary>
    private static void AddStorePrune(IServiceCollection services)
    {
        services.TryAddScoped<OidcStorePruner>();
        services.AddPeriodicJob<OidcStorePruner>(
            OidcStorePruner.JobName,
            static (pruner, cancellationToken) => pruner.PruneAsync(cancellationToken),
            static (job, provider) =>
            {
                job.Interval = provider.GetRequiredService<IOptions<OidcServerOptions>>().Value.StorePruneInterval;
                job.InitialDelay = TimeSpan.FromMinutes(1);
            });
    }

    /// <summary>
    /// OpenIddict's endpoints refuse plain HTTP (<c>ID2083</c>); a local run whose pinned issuer is <c>http</c> has nothing else to
    /// answer on, so only that run lifts the requirement. Any other boot, a deployed one whatever its issuer, keeps it.
    /// </summary>
    internal static void AddTransportSecurity(IServiceCollection services)
        => services.AddOptions<OpenIddictServerAspNetCoreOptions>()
            .Configure<OidcServerOptions, IServiceProvider>(static (aspNet, options, provider) =>
                aspNet.DisableTransportSecurityRequirement = options.Issuer is { Scheme: "http" } && OidcServerOptionsValidator.IsLocalRun(provider));

    /// <summary>
    /// Signals: an ended session and a changed access go on the local bus, off the request, then over <c>Messaging/Webhooks</c>
    /// to every client and resource naming a signal URL, signed with the token key.
    /// </summary>
    private static void AddSignals(IServiceCollection services)
    {
        services.TryAddScoped<OidcSignalRelay>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<ISessionRevocationHandler, OidcSignalRelay>(provider => provider.GetRequiredService<OidcSignalRelay>()));
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAccessChangeHandler, OidcSignalRelay>(provider => provider.GetRequiredService<OidcSignalRelay>()));
        services.AddInMemoryEventBus(typeof(OidcSignalForwarder).Assembly, typeof(SessionEndedEvent).Assembly);

        // Each event waits on its slowest target's retries, so one hanging service mustn't hold every other event back.
        services.AddMessagingConcurrency(static concurrency => concurrency.MaxConcurrentMessages = 8);
        services.TryAddSingleton<IWebhookSubscriptionRepository, OidcSignalSubscriptionRepository>();
        services.AddWebhooks();
        services.AddOptions<WebhookOptions>().Configure<OidcServerOptions>(static (webhooks, options) =>
        {
            webhooks.RequireHttps = options.Signals.RequireHttps;
            webhooks.AllowPrivateNetworkTargets = options.Signals.AllowPrivateNetworkTargets;
            webhooks.RequestTimeout = options.Signals.RequestTimeout;
        });
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IWebhookSignatureIssuer, OidcSignalSignatureIssuer>());
    }

    /// <summary>OpenIddict takes endpoint paths relative to the issuer, without the leading slash.</summary>
    private static string Relative(string path) => path.TrimStart('/');
}
