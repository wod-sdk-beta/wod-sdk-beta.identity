using System.Security.Claims;
using AwesomeAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Core.AccessChanges;
using WoD.Sdk.Beta.Be.Identity.Core.Sessions;

namespace WoD.Sdk.Beta.Be.Identity.Tests.AccessChanges;

/// <summary>
/// The session hook of the cookie scheme hands the person its check loaded to the claims transformation of the same request.
/// The store here counts loads, so the proof does not lean on EF returning an entity it already tracks.
/// </summary>
public sealed class SessionHookRequestUserTests
{
    private static readonly Guid PersonId = Guid.Parse("0197d2f0-0000-7000-8000-000000000001");
    private static readonly Guid SessionId = Guid.Parse("0197d2f0-0000-7000-8000-0000000000a1");

    [Fact]
    public async Task OnValidatePrincipal_ShouldHandTheCheckedUserToTheTransformation_WithoutAnotherLoad()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var person = new IdentityUserEntity { Id = PersonId, UserName = "ann", SecurityStamp = "stamp-1", ConcurrencyStamp = "row-1" };
        var users = new CountingUsers(person);
        using var host = Host(clock, users, LiveSession(clock));
        var principal = CookiePrincipal();

        await host.ValidateAsync(principal);

        var held = host.Scope.ServiceProvider.GetRequiredService<RequestUser>();
        held.User.Should().BeSameAs(person, "the hook hands the transformation the very instance the session check loaded");
        users.Reads.Should().Be(1, "the session check is the one load of the person");

        var transformation = new CurrentAccessClaimsTransformation(
            Options(),
            new UserAccountService(users, Options(), clock),
            new UserClaimsPrincipalFactory(Options()),
            held,
            new PrincipalCache(null));
        var current = await transformation.TransformAsync(principal);

        users.Reads.Should().Be(1, "the transformation takes the person from the hook instead of loading again");
        current.FindFirst("name")!.Value.Should().Be("ann");
    }

    [Fact]
    public async Task OnValidatePrincipal_ShouldHandNobodyOver_WhenTheSessionIsRevoked()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var person = new IdentityUserEntity { Id = PersonId, UserName = "ann", SecurityStamp = "stamp-1", ConcurrencyStamp = "row-1" };
        var session = LiveSession(clock);
        session.RevokedAt = clock.GetUtcNow();
        using var host = Host(clock, new CountingUsers(person), session);

        await host.ValidateAsync(CookiePrincipal());

        host.Scope.ServiceProvider.GetRequiredService<RequestUser>().User.Should().BeNull("a session that is not live hands no person to the transformation");
    }

    private static IdentitySessionEntity LiveSession(TimeProvider clock) => new()
    {
        Id = SessionId,
        UserId = PersonId,
        SecurityStamp = "stamp-1",
        CreatedAt = clock.GetUtcNow(),
        LastSeenAt = clock.GetUtcNow(),
        ExpiresAt = clock.GetUtcNow().AddHours(1),
    };

    private static TestHost Host(TimeProvider clock, CountingUsers users, IdentitySessionEntity session)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddSingleton(clock);
        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie();
        services.AddSingleton(Options());
        services.AddScoped<IUserRepository>(_ => users);
        services.AddScoped<IUserSessionRepository>(_ => new Sessions(session));
        services.AddScoped<RequestUser>();
        new IdentityBuilder(services).AddSessions();
        return new TestHost(services.BuildServiceProvider());
    }

    private static IdentityCoreOptions Options()
    {
        var options = new IdentityCoreOptions();
        options.Claims.UserIdClaimType = "sub";
        options.Claims.UserNameClaimType = "name";
        options.Claims.EmailClaimType = "email";
        options.Claims.SecurityStampClaimType = "stamp";
        options.Claims.SessionIdClaimType = "sid";
        return options;
    }

    private static ClaimsPrincipal CookiePrincipal()
    {
        var identity = new ClaimsIdentity(CookieAuthenticationDefaults.AuthenticationScheme, "name", "role");
        identity.AddClaim(new Claim("sub", PersonId.ToString()));
        identity.AddClaim(new Claim("sid", SessionId.ToString()));
        return new ClaimsPrincipal(identity);
    }

    /// <summary>A host with the sessions slice and one request scope; <see cref="ValidateAsync"/> runs the cookie scheme's validation hook in that scope.</summary>
    private sealed class TestHost(ServiceProvider provider) : IDisposable
    {
        public IServiceScope Scope { get; } = provider.CreateScope();

        public async Task ValidateAsync(ClaimsPrincipal principal)
        {
            var cookie = provider.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(CookieAuthenticationDefaults.AuthenticationScheme);
            var scheme = new AuthenticationScheme(CookieAuthenticationDefaults.AuthenticationScheme, null, typeof(CookieAuthenticationHandler));
            var http = new DefaultHttpContext { RequestServices = Scope.ServiceProvider };
            var ticket = new AuthenticationTicket(principal, new AuthenticationProperties(), scheme.Name);

            await cookie.Events.OnValidatePrincipal(new CookieValidatePrincipalContext(http, scheme, cookie, ticket));
        }

        public void Dispose()
        {
            Scope.Dispose();
            provider.Dispose();
        }
    }

    private sealed class Sessions(IdentitySessionEntity session) : IUserSessionRepository
    {
        public Task<IdentitySessionEntity?> FindAsync(Guid id, CancellationToken cancellationToken = default)
            => Task.FromResult<IdentitySessionEntity?>(id == session.Id ? session : null);

        public Task TouchAsync(Guid id, DateTimeOffset at, DateTimeOffset? expiresAt = null, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task AddAsync(IdentitySessionEntity added, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<IdentitySessionEntity>> ListUnrevokedAsync(Guid userId, DateTimeOffset at, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task SetSecurityStampAsync(Guid id, string? securityStamp, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<IdentitySessionEntity>> RevokeAsync(IReadOnlyCollection<Guid> ids, DateTimeOffset at, string reason, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
