using System.Security.Claims;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using OpenIddict.Abstractions;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Core.Sessions;
using WoD.Sdk.Beta.Be.Identity.OidcServer;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace WoD.Sdk.Beta.Be.Identity.Tests.Server;

/// <summary>An OIDC grant hangs off the sign-in session that made it: revoking the session revokes its authorizations and their tokens, and nothing else.</summary>
public sealed class OidcSessionRevocationTests : IAsyncLifetime
{
    private readonly IdentityTestDatabase _database = new();
    private readonly FakeTimeProvider _clock = new(DateTimeOffset.UtcNow);
    private ServiceProvider _provider = null!;

    public async Task InitializeAsync()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(_clock);
        _database.Register(services);
        services.AddUserAccounts()
            .AddSessions()
            .AddOidcServer(options =>
            {
                options.Issuer = new Uri("https://id.example.test/");
                options.Clients.Add(new OidcClientOptions { ClientId = "app", ClientSecret = "test-only-secret", RedirectUris = ["https://app.example.test/cb"] });
            });
        _provider = services.BuildServiceProvider();
        await IdentityTestDatabase.MigrateAsync(_provider);
        await using var scope = _provider.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<OidcClientSeeder>().SeedAsync(CancellationToken.None);
    }

    [Fact]
    public async Task RevokingASession_ShouldRevokeItsAuthorizationsAndTokens_Only()
    {
        var user = new IdentityUserEntity { UserName = "faye", Email = "faye@example.test" };
        await using (var scope = _provider.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<UserAccountService>().CreateAsync(user);
        var ended = await StartAsync(user);
        var kept = await StartAsync(user);
        var (endedAuthorization, endedToken) = await GrantAsync(user, ended.Id);
        var (keptAuthorization, keptToken) = await GrantAsync(user, kept.Id);

        await using (var scope = _provider.CreateAsyncScope())
            (await scope.ServiceProvider.GetRequiredService<UserSessionService>().RevokeAsync(user.Id, ended.Id)).Should().BeTrue();

        await using var read = _provider.CreateAsyncScope();
        var authorizations = read.ServiceProvider.GetRequiredService<IOpenIddictAuthorizationManager>();
        var tokens = read.ServiceProvider.GetRequiredService<IOpenIddictTokenManager>();
        (await authorizations.GetStatusAsync((await authorizations.FindByIdAsync(endedAuthorization))!)).Should().Be(Statuses.Revoked);
        (await tokens.GetStatusAsync((await tokens.FindByIdAsync(endedToken))!)).Should().Be(Statuses.Revoked, "the refresh chain dies with the session");
        (await authorizations.GetStatusAsync((await authorizations.FindByIdAsync(keptAuthorization))!)).Should().Be(Statuses.Valid);
        (await tokens.GetStatusAsync((await tokens.FindByIdAsync(keptToken))!)).Should().Be(Statuses.Valid);
    }

    [Fact]
    public async Task Prune_ShouldRemoveEndedGrantsPastTheRetention_AndNeverALiveOne()
    {
        var user = new IdentityUserEntity { UserName = "gus", Email = "gus@example.test" };
        await using (var scope = _provider.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<UserAccountService>().CreateAsync(user);
        var ended = await StartAsync(user);
        var live = await StartAsync(user);
        var (endedAuthorization, endedToken) = await GrantAsync(user, ended.Id);
        var (liveAuthorization, liveToken) = await GrantAsync(user, live.Id, TimeSpan.FromDays(60));
        await using (var scope = _provider.CreateAsyncScope())
            (await scope.ServiceProvider.GetRequiredService<UserSessionService>().RevokeAsync(user.Id, ended.Id)).Should().BeTrue();

        _clock.Advance(TimeSpan.FromDays(2));
        await PruneAsync();
        (await ExistsAsync(endedAuthorization, endedToken)).Should().BeTrue("inside the retention an ended grant stays");

        _clock.Advance(TimeSpan.FromDays(13));
        await PruneAsync();
        (await ExistsAsync(endedAuthorization, endedToken)).Should().BeFalse("past the retention the ended grant goes");
        (await ExistsAsync(liveAuthorization, liveToken)).Should().BeTrue("a live grant is never pruned");
    }

    [Fact]
    public async Task RevokingASession_ShouldLeaveAnotherPersonsGrantAlone_EvenUnderTheSameSessionId()
    {
        var user = new IdentityUserEntity { UserName = "hal", Email = "hal@example.test" };
        var other = new IdentityUserEntity { UserName = "ivy", Email = "ivy@example.test" };
        await using (var scope = _provider.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<UserAccountService>().CreateAsync(user);
            await scope.ServiceProvider.GetRequiredService<UserAccountService>().CreateAsync(other);
        }

        var session = await StartAsync(user);
        var (authorization, token) = await GrantAsync(other, session.Id);

        await using (var scope = _provider.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<OidcSessionRevocationHandler>().RevokeAsync(user.Id.ToString("D"), [session.Id], CancellationToken.None);

        await using var read = _provider.CreateAsyncScope();
        var authorizations = read.ServiceProvider.GetRequiredService<IOpenIddictAuthorizationManager>();
        (await authorizations.GetStatusAsync((await authorizations.FindByIdAsync(authorization))!)).Should().Be(Statuses.Valid, "the lookup is by person and session");
        _ = token;
    }

    private async Task PruneAsync()
    {
        await using var scope = _provider.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<OidcStorePruner>().PruneAsync(CancellationToken.None);
    }

    private async Task<bool> ExistsAsync(string authorization, string token)
    {
        await using var scope = _provider.CreateAsyncScope();
        var found = await scope.ServiceProvider.GetRequiredService<IOpenIddictAuthorizationManager>().FindByIdAsync(authorization) is not null;
        return found && await scope.ServiceProvider.GetRequiredService<IOpenIddictTokenManager>().FindByIdAsync(token) is not null;
    }

    public async Task DisposeAsync()
    {
        await _provider.DisposeAsync();
        await _database.DisposeAsync();
    }

    private async Task<IdentitySessionEntity> StartAsync(IdentityUserEntity user)
    {
        await using var scope = _provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<UserSessionService>().StartAsync(user, ["pwd"]);
    }

    /// <summary>An authorization made as the authorize endpoint makes it, and a refresh token under it.</summary>
    private async Task<(string Authorization, string Token)> GrantAsync(IdentityUserEntity user, Guid sessionId, TimeSpan? lifetime = null)
    {
        await using var scope = _provider.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var applications = services.GetRequiredService<IOpenIddictApplicationManager>();
        var applicationId = (await applications.GetIdAsync((await applications.FindByClientIdAsync("app"))!))!;
        var authorizations = services.GetRequiredService<IOpenIddictAuthorizationManager>();
        var identity = new ClaimsIdentity("Tests");
        identity.SetScopes(Scopes.OpenId, Scopes.OfflineAccess);
        var principal = new ClaimsPrincipal(identity);

        await OidcSessionRevocationHandler.AttachAsync(authorizations, applicationId, user.Id.ToString("D"), sessionId, principal, DateTimeOffset.UtcNow, CancellationToken.None);

        var authorizationId = principal.GetAuthorizationId()!;
        var tokens = services.GetRequiredService<IOpenIddictTokenManager>();
        var token = await tokens.CreateAsync(new OpenIddictTokenDescriptor
        {
            ApplicationId = applicationId,
            AuthorizationId = authorizationId,
            Subject = user.Id.ToString("D"),
            Status = Statuses.Valid,
            Type = TokenTypeIdentifiers.RefreshToken,
            CreationDate = DateTimeOffset.UtcNow,
            ExpirationDate = DateTimeOffset.UtcNow + (lifetime ?? TimeSpan.FromHours(12)),
        });
        return (authorizationId, (await tokens.GetIdAsync(token))!);
    }
}
