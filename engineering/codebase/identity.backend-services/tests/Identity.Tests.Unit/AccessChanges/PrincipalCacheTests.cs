using AwesomeAssertions;
using WoD.Sdk.Beta.Be.Caching.Core;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Core.AccessChanges;

namespace WoD.Sdk.Beta.Be.Identity.Tests.AccessChanges;

/// <summary>The cache's key, tags and lifetimes, and that it is inert without an <see cref="ICacheRepository"/>.</summary>
public sealed class PrincipalCacheTests
{
    private static readonly Guid PersonId = Guid.Parse("0197d2f0-0000-7000-8000-000000000001");

    [Fact]
    public void KeyOf_ShouldHoldTheUserAndAHashOfBothStamps()
    {
        var key = PrincipalCache.KeyOf(User("sec", "row"));

        key.Should().StartWith($"identity:principal:{PersonId:N}:");
        key[(key.LastIndexOf(':') + 1)..].Should().MatchRegex("^[0-9a-f]{32}$");
        key.Should().NotContain("sec").And.NotContain("row", "a stamp never reaches a shared cache in the clear");
        PrincipalCache.KeyOf(User("sec", "row")).Should().Be(key, "the same stamps make the same key");
    }

    [Fact]
    public void KeyOf_ShouldChange_WhenTheSecurityStampChanges()
        => PrincipalCache.KeyOf(User("sec-2", "row")).Should().NotBe(PrincipalCache.KeyOf(User("sec", "row")));

    [Fact]
    public void KeyOf_ShouldChange_WhenTheConcurrencyStampChanges()
        => PrincipalCache.KeyOf(User("sec", "row-2")).Should().NotBe(PrincipalCache.KeyOf(User("sec", "row")));

    [Fact]
    public void KeyOf_ShouldChange_ForAnotherUser()
    {
        var other = User("sec", "row");
        other.Id = Guid.NewGuid();

        PrincipalCache.KeyOf(other).Should().NotBe(PrincipalCache.KeyOf(User("sec", "row")));
    }

    [Fact]
    public void Tags_ShouldBeTheUserAndTheCanonicalRole()
    {
        PrincipalCache.UserTag(PersonId).Should().Be($"identity:access:user:{PersonId:N}");
        PrincipalCache.RoleTag("EDITOR").Should().Be("identity:access:role:EDITOR");
        PrincipalCache.RoleTag("editor").Should().Be("identity:access:role:EDITOR", "a name in any case lands on one tag");
    }

    [Fact]
    public async Task GetOrBuildAsync_ShouldBuildOnce_AndStoreWithTheUserAndRoleTagsAndTheLifetimes()
    {
        var cache = new RecordingCache();
        var principals = new PrincipalCache(cache);
        var builds = 0;
        ValueTask<(IReadOnlyList<CachedClaim>, IReadOnlyList<string>)> Build(CancellationToken _)
        {
            builds++;
            return ValueTask.FromResult<(IReadOnlyList<CachedClaim>, IReadOnlyList<string>)>(([new CachedClaim("role", "Editor", "string")], ["EDITOR", "AUDITOR"]));
        }

        var first = await principals.GetOrBuildAsync(User("sec", "row"), Build, CancellationToken.None);
        var second = await principals.GetOrBuildAsync(User("sec", "row"), Build, CancellationToken.None);

        builds.Should().Be(1);
        second.Should().Equal(first);
        var stored = cache.Stored.Should().ContainSingle().Which;
        stored.Key.Should().Be(PrincipalCache.KeyOf(User("sec", "row")));
        stored.Options!.Expiration.Should().Be(TimeSpan.FromMinutes(10));
        stored.Options.LocalCacheExpiration.Should().Be(TimeSpan.FromMinutes(1));
        stored.Options.Tags.Should().BeEquivalentTo(PrincipalCache.UserTag(PersonId), PrincipalCache.RoleTag("EDITOR"), PrincipalCache.RoleTag("AUDITOR"));
    }

    [Fact]
    public async Task GetOrBuildAsync_ShouldBuildEveryTime_WithoutACacheRepository()
    {
        var principals = new PrincipalCache(null);
        var builds = 0;
        ValueTask<(IReadOnlyList<CachedClaim>, IReadOnlyList<string>)> Build(CancellationToken _)
        {
            builds++;
            return ValueTask.FromResult<(IReadOnlyList<CachedClaim>, IReadOnlyList<string>)>(([], []));
        }

        await principals.GetOrBuildAsync(User("sec", "row"), Build, CancellationToken.None);
        await principals.GetOrBuildAsync(User("sec", "row"), Build, CancellationToken.None);

        builds.Should().Be(2, "a library imposes no cache on a host that registered none");
    }

    [Fact]
    public async Task GetOrBuildAsync_ShouldMiss_AfterATagIsRemoved()
    {
        var cache = new RecordingCache();
        var principals = new PrincipalCache(cache);
        var builds = 0;
        ValueTask<(IReadOnlyList<CachedClaim>, IReadOnlyList<string>)> Build(CancellationToken _)
        {
            builds++;
            return ValueTask.FromResult<(IReadOnlyList<CachedClaim>, IReadOnlyList<string>)>(([], ["EDITOR"]));
        }

        await principals.GetOrBuildAsync(User("sec", "row"), Build, CancellationToken.None);
        await cache.RemoveByTagAsync(PrincipalCache.RoleTag("EDITOR"));
        await principals.GetOrBuildAsync(User("sec", "row"), Build, CancellationToken.None);

        builds.Should().Be(2, "a role tag evicts the entries of its holders");
    }

    private static IdentityUserEntity User(string securityStamp, string concurrencyStamp)
        => new() { Id = PersonId, UserName = "ann", SecurityStamp = securityStamp, ConcurrencyStamp = concurrencyStamp };
}
