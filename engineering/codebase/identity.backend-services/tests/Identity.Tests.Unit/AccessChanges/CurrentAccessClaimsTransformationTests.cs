using System.Security.Claims;
using AwesomeAssertions;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using WoD.Sdk.Beta.Be.Caching.Core;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Core.AccessChanges;

namespace WoD.Sdk.Beta.Be.Identity.Tests.AccessChanges;

/// <summary>
/// The cookie's claims transformation: a request that transforms twice reads the person once, takes the user the session
/// check already loaded, passes the request's abort token to the store and the cache, and serves a cached principal while
/// the person's stamps stand.
/// </summary>
public sealed class CurrentAccessClaimsTransformationTests
{
    private static readonly Guid PersonId = Guid.Parse("0197d2f0-0000-7000-8000-000000000001");

    [Fact]
    public async Task TransformAsync_ShouldQueryOnce_WhenCalledTwiceInOneRequest()
    {
        var users = new CountingUsers(Person());
        var transformation = Create(users, out _);
        var cookie = CookiePrincipal();

        var first = await transformation.TransformAsync(cookie);
        var second = await transformation.TransformAsync(cookie);
        var third = await transformation.TransformAsync(first);

        users.Reads.Should().Be(1, "the second and third calls of one request return the first answer");
        second.Should().BeSameAs(first);
        third.Should().BeSameAs(first, "the transformed principal fed back in is its own answer");
    }

    [Fact]
    public async Task TransformAsync_ShouldPassRequestAborted()
    {
        using var abort = new CancellationTokenSource();
        var users = new CountingUsers(Person());
        var cache = new RecordingCache();
        var transformation = Create(users, out _, cache, new DefaultHttpContext { RequestAborted = abort.Token });

        await transformation.TransformAsync(CookiePrincipal());

        users.Tokens.Should().ContainSingle().Which.Should().Be(abort.Token, "the store read carries the request's abort token");
        cache.Tokens.Should().OnlyContain(token => token == abort.Token, "so does every cache call");
        cache.Tokens.Should().NotBeEmpty();
    }

    [Fact]
    public async Task TransformAsync_ShouldReuseTheSessionValidatedUser()
    {
        var person = Person();
        var users = new CountingUsers(person);
        var transformation = Create(users, out var held);
        held.User = person;

        var principal = await transformation.TransformAsync(CookiePrincipal());

        users.Reads.Should().Be(0, "the session check already loaded this person");
        principal.FindFirst("name")!.Value.Should().Be("ann");

        var other = Create(users, out var otherHeld);
        otherHeld.User = new IdentityUserEntity { Id = Guid.NewGuid(), UserName = "somebody else" };
        await other.TransformAsync(CookiePrincipal());
        users.Reads.Should().Be(1, "a held user of another person is not reused");
    }

    [Fact]
    public async Task TransformAsync_ShouldServeTheCachedClaims_WhileTheStampsStand_AndRebuildWhenTheyMove()
    {
        var person = Person();
        var users = new CountingUsers(person);
        var cache = new RecordingCache();
        var transformation = Create(users, out _, cache);

        await transformation.TransformAsync(CookiePrincipal());
        person.UserName = "ann-renamed";
        var again = await Create(users, out _, cache).TransformAsync(CookiePrincipal());
        again.FindFirst("name")!.Value.Should().Be("ann", "the same stamps hit the entry stored first");

        person.ConcurrencyStamp = "moved";
        var moved = await Create(users, out _, cache).TransformAsync(CookiePrincipal());
        moved.FindFirst("name")!.Value.Should().Be("ann-renamed", "a user row update moves the concurrency stamp and misses");

        person.SecurityStamp = "rotated";
        var rotated = await Create(users, out _, cache).TransformAsync(CookiePrincipal());
        rotated.FindFirst("stamp")!.Value.Should().Be("rotated", "a rotated security stamp misses");
    }

    [Fact]
    public async Task TransformAsync_ShouldKeepTheSecurityStampOutOfTheCache_AndStillCarryItInThePrincipal()
    {
        var cache = new RecordingCache();
        var users = new CountingUsers(Person());

        var built = await Create(users, out _, cache).TransformAsync(CookiePrincipal());
        var served = await Create(users, out _, cache).TransformAsync(CookiePrincipal());

        users.Reads.Should().Be(2, "each request reads the person once; the second one is served from the cache");
        var stored = cache.Values.OfType<CachedClaim[]>().Should().ContainSingle().Which;
        stored.Should().NotContain(claim => claim.Type == "stamp" || claim.Value == "stamp-1", "a cached value never holds the raw security stamp");
        built.FindFirst("stamp")!.Value.Should().Be("stamp-1");
        served.FindFirst("stamp")!.Value.Should().Be("stamp-1", "a principal read from the cache gets the stamp back from the held user");
    }

    [Fact]
    public async Task TransformAsync_ShouldRebuild_ForAnotherPrincipalInTheSameScope()
    {
        var bob = new IdentityUserEntity { Id = Guid.Parse("0197d2f0-0000-7000-8000-000000000002"), UserName = "bob", Email = "bob@example.test", SecurityStamp = "stamp-2", ConcurrencyStamp = "row-2" };
        var transformation = Create(new CountingUsers(Person(), bob), out _, new RecordingCache());

        var first = await transformation.TransformAsync(CookiePrincipal());
        var second = await transformation.TransformAsync(CookiePrincipal(userId: bob.Id));

        first.FindFirst("name")!.Value.Should().Be("ann");
        second.FindFirst("name")!.Value.Should().Be("bob", "the answer kept for the request belongs to the principal it was made for");
        second.Should().NotBeSameAs(first);
    }

    [Fact]
    public async Task TransformAsync_ShouldKeepTheSessionAndMethodClaimsOfTheCookie()
    {
        var transformation = Create(new CountingUsers(Person()), out _, new RecordingCache());

        var principal = await transformation.TransformAsync(CookiePrincipal("sid-1", "pwd"));

        principal.FindFirst("sid")!.Value.Should().Be("sid-1");
        principal.FindAll(AuthenticationMethodConstants.ClaimType).Select(claim => claim.Value).Should().Equal("pwd");
        principal.Identity!.AuthenticationType.Should().Be(CookieAuthenticationDefaults.AuthenticationScheme);
    }

    private static IdentityUserEntity Person() => new() { Id = PersonId, UserName = "ann", Email = "ann@example.test", SecurityStamp = "stamp-1", ConcurrencyStamp = "row-1" };

    private static CurrentAccessClaimsTransformation Create(CountingUsers users, out RequestUser held, ICacheRepository? cache = null, HttpContext? http = null)
    {
        var options = Options();
        held = new RequestUser();
        return new CurrentAccessClaimsTransformation(
            options,
            new UserAccountService(users, options, TimeProvider.System),
            new UserClaimsPrincipalFactory(options),
            held,
            new PrincipalCache(cache),
            new HttpContextAccessor { HttpContext = http });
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

    private static ClaimsPrincipal CookiePrincipal(string? sessionId = null, string? method = null, Guid? userId = null)
    {
        var identity = new ClaimsIdentity(CookieAuthenticationDefaults.AuthenticationScheme, "name", "role");
        identity.AddClaim(new Claim("sub", (userId ?? PersonId).ToString()));
        if (sessionId is not null)
            identity.AddClaim(new Claim("sid", sessionId));
        if (method is not null)
            identity.AddClaim(new Claim(AuthenticationMethodConstants.ClaimType, method));

        return new ClaimsPrincipal(identity);
    }
}
