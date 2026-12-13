using System.Security.Claims;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using WoD.Sdk.Beta.Be.Caching.Core;
using WoD.Sdk.Beta.Be.Caching.Hybrid;
using WoD.Sdk.Beta.Be.Caching.Invalidation;
using WoD.Sdk.Beta.Be.Data.Notifications;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Core.AccessChanges;
using WoD.Sdk.Beta.Be.Identity.Core.Roles;
using WoD.Sdk.Beta.Be.Identity.Core.UserClaims;

namespace WoD.Sdk.Beta.Be.Identity.Tests.Accounts;

/// <summary>
/// Two nodes on one database: a write on one node reaches the cache of the other through the database's notification, with no
/// shared cache between them. The listening node holds entries under the tags of two people; the write of one person evicts
/// that person's entry there and no other.
/// </summary>
public sealed class PrincipalCacheCrossNodeTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(15);

    [Theory]
    [InlineData("UserRoleService.AddToRoleAsync")]
    [InlineData("UserClaimService.AddClaimsAsync")]
    public async Task AWriteOnOneNode_ShouldEvictTheEntriesOfTheOtherNode(string writer)
    {
        await using var writing = AccountsHost.Create(slices => slices.AddRoles().AddUserClaims(), services: services => services.AddHybridCaching());
        var subject = await writing.CreateUserAsync("subject");
        var bystander = await writing.CreateUserAsync("bystander");
        await using (var scope = writing.Scope())
            (await scope.ServiceProvider.GetRequiredService<RoleService>().CreateAsync(new IdentityRoleEntity { Name = "editor" })).IsSuccess.Should().BeTrue();

        // The second node has only the cache and the listener, as a replica that serves requests and writes nothing.
        var builder = Host.CreateApplicationBuilder();
        builder.Services.AddHybridCaching();
        builder.Services.AddPostgresNotifications(options => options.ConnectionString = writing.ConnectionString);
        builder.Services.AddPostgresCacheInvalidation();
        using var reading = builder.Build();
        var cache = reading.Services.GetRequiredService<ICacheRepository>();
        await cache.SetAsync("probe", "seed", Entry("probe"));
        await reading.StartAsync();
        try
        {
            // Subscribing evicts every local entry, so the probe going says the listener is on.
            (await WaitUntilAsync(async () => await Read(cache, "probe") == "rebuilt")).Should().BeTrue("the listener subscribes");
            await Task.Delay(100);
            await cache.SetAsync("sentinel:subject", "seed", Entry(PrincipalCache.UserTag(subject.Id)));
            await cache.SetAsync("sentinel:bystander", "seed", Entry(PrincipalCache.UserTag(bystander.Id)));

            await using (var scope = writing.Scope())
            {
                var result = writer == "UserRoleService.AddToRoleAsync"
                    ? await scope.ServiceProvider.GetRequiredService<UserRoleService>().AddToRoleAsync(subject, "editor")
                    : await scope.ServiceProvider.GetRequiredService<UserClaimService>().AddClaimsAsync(subject, [new Claim("tier", "gold")]);
                result.IsSuccess.Should().BeTrue();
            }

            (await WaitUntilAsync(async () => await Read(cache, "sentinel:subject") == "rebuilt")).Should().BeTrue($"{writer} on one node evicts the person's entry on the other");
            (await Read(cache, "sentinel:bystander")).Should().Be("seed", "the write names one person's tag");
        }
        finally
        {
            await reading.StopAsync();
        }
    }

    private static CacheEntryOptions Entry(string tag) => new() { Expiration = TimeSpan.FromMinutes(10), Tags = [tag] };

    private static async Task<string> Read(ICacheRepository cache, string key) => await cache.GetOrCreateAsync(key, _ => ValueTask.FromResult("rebuilt"));

    private static async Task<bool> WaitUntilAsync(Func<Task<bool>> condition)
    {
        var until = DateTime.UtcNow + Patience;
        while (DateTime.UtcNow < until)
        {
            if (await condition())
                return true;

            await Task.Delay(50);
        }

        return false;
    }
}
