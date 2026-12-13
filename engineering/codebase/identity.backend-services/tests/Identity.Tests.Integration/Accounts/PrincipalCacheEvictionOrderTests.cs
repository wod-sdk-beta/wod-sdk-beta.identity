using System.Security.Claims;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using WoD.Sdk.Beta.Be.Caching.Core;
using WoD.Sdk.Beta.Be.Data.EntityFrameworkCore.Transactions;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Core.Roles;
using WoD.Sdk.Beta.Be.Identity.Core.UserClaims;

namespace WoD.Sdk.Beta.Be.Identity.Tests.Accounts;

/// <summary>
/// A writer evicts only after its change is committed. Evicting first would let a request on another node rebuild the old
/// answer between the eviction and the commit and keep it. The cache here reads the tables over a connection of its own at
/// the moment of each eviction, so only committed rows count.
/// </summary>
public sealed class PrincipalCacheEvictionOrderTests
{
    [Theory]
    [InlineData("UserRoleService.AddToRoleAsync")]
    [InlineData("UserRoleService.RemoveFromRoleAsync")]
    [InlineData("UserClaimService.AddClaimsAsync")]
    [InlineData("RoleService.RenameAsync")]
    public async Task Writer_ShouldEvictOnlyAfterItsChangeIsCommitted(string writer)
    {
        string? connection = null;
        var cache = new CommitObservingCache(() => connection!);
        await using var host = AccountsHost.Create(slices => slices.AddRoles().AddUserClaims(), services: services => services.AddSingleton<ICacheRepository>(cache));
        connection = host.ConnectionString;
        var subject = await host.CreateUserAsync("subject");
        await using (var scope = host.Scope())
        {
            var roles = scope.ServiceProvider.GetRequiredService<RoleService>();
            (await roles.CreateAsync(new IdentityRoleEntity { Name = "editor" })).IsSuccess.Should().BeTrue();
            (await roles.CreateAsync(new IdentityRoleEntity { Name = "auditor" })).IsSuccess.Should().BeTrue();
            (await scope.ServiceProvider.GetRequiredService<UserRoleService>().AddToRoleAsync(subject, "editor")).IsSuccess.Should().BeTrue();
            await scope.ServiceProvider.GetRequiredService<UserClaimService>().AddClaimsAsync(subject, [new Claim("tier", "gold")]);
        }

        cache.Observed.Clear();
        var before = await cache.SnapshotAsync();
        await using (var scope = host.Scope())
        {
            var services = scope.ServiceProvider;
            var result = writer switch
            {
                "UserRoleService.AddToRoleAsync" => await services.GetRequiredService<UserRoleService>().AddToRoleAsync(subject, "auditor"),
                "UserRoleService.RemoveFromRoleAsync" => await services.GetRequiredService<UserRoleService>().RemoveFromRoleAsync(subject, "editor"),
                "UserClaimService.AddClaimsAsync" => await services.GetRequiredService<UserClaimService>().AddClaimsAsync(subject, [new Claim("team", "red")]),
                "RoleService.RenameAsync" => await services.GetRequiredService<RoleService>().RenameAsync((await services.GetRequiredService<RoleService>().FindByNameAsync("editor"))!, "publisher"),
                _ => throw new ArgumentOutOfRangeException(nameof(writer), writer, "Unknown writer."),
            };
            result.IsSuccess.Should().BeTrue();
        }

        var after = await cache.SnapshotAsync();
        after.Should().NotBe(before, $"{writer} changed what the tables hold");
        cache.Observed.Should().NotBeEmpty($"{writer} evicts");
        cache.Observed.Should().OnlyContain(seen => seen == after, $"{writer} evicts after its change is committed, never before");
    }

    [Fact]
    public async Task Writer_ShouldEvictOnlyWhenItsUnitCommits_AndNothingWhenItRollsBack()
    {
        string? connection = null;
        var cache = new CommitObservingCache(() => connection!);
        await using var host = AccountsHost.Create(slices => slices.AddRoles(), services: services => services.AddSingleton<ICacheRepository>(cache));
        connection = host.ConnectionString;
        var subject = await host.CreateUserAsync("subject");
        await using (var scope = host.Scope())
            (await scope.ServiceProvider.GetRequiredService<RoleService>().CreateAsync(new IdentityRoleEntity { Name = "editor" })).IsSuccess.Should().BeTrue();
        cache.Observed.Clear();

        // A unit that rolls back evicts nothing: the write never happened.
        await using (var scope = host.Scope())
        {
            var context = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            var roles = scope.ServiceProvider.GetRequiredService<UserRoleService>();
            var failing = () => context.InTransactionAsync(async token =>
            {
                (await roles.AddToRoleAsync(subject, "editor", token)).IsSuccess.Should().BeTrue();
                throw new InvalidOperationException("the step after the write failed");
            });
            await failing.Should().ThrowAsync<InvalidOperationException>();
        }

        cache.Observed.Should().BeEmpty("a rolled-back write evicts nothing");

        // A unit that commits evicts after the commit, never inside it.
        var evictedInside = -1;
        await using (var scope = host.Scope())
        {
            var context = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            var roles = scope.ServiceProvider.GetRequiredService<UserRoleService>();
            await context.InTransactionAsync(async token =>
            {
                (await roles.AddToRoleAsync(subject, "editor", token)).IsSuccess.Should().BeTrue();
                evictedInside = cache.Observed.Count;
            });
        }

        var after = await cache.SnapshotAsync();
        evictedInside.Should().Be(0, "the eviction waits for the unit's commit");
        cache.Observed.Should().NotBeEmpty().And.OnlyContain(seen => seen == after, "the eviction saw the committed rows");
    }

    /// <summary>A cache that stores nothing and, at each eviction by tag, notes what the tables hold as another connection sees them.</summary>
    private sealed class CommitObservingCache(Func<string> connectionString) : ICacheRepository
    {
        public List<string> Observed { get; } = [];

        public async Task<string> SnapshotAsync()
        {
            await using var connection = new NpgsqlConnection(connectionString());
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand(
                """
                SELECT (SELECT count(*) FROM identity.identity_user_roles)::text || '/'
                    || (SELECT count(*) FROM identity.identity_user_claims)::text || '/'
                    || coalesce((SELECT string_agg(name, ',' ORDER BY name) FROM identity.identity_roles), '')
                """,
                connection);
            return (string)(await command.ExecuteScalarAsync())!;
        }

        public async ValueTask RemoveByTagAsync(string tag, CancellationToken cancellationToken = default)
            => Observed.Add(await SnapshotAsync());

        public ValueTask<T> GetOrCreateAsync<T>(string key, Func<CancellationToken, ValueTask<T>> factory, CacheEntryOptions? options = null, CancellationToken cancellationToken = default)
            => factory(cancellationToken);

        public ValueTask SetAsync<T>(string key, T value, CacheEntryOptions? options = null, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask RemoveAsync(string key, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }
}
