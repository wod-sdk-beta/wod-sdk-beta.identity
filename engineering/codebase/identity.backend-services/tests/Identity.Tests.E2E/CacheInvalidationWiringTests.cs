using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using WoD.Sdk.Beta.Be.Caching.Core;
using WoD.Sdk.Beta.Be.Caching.Invalidation;
using WoD.Sdk.Beta.Be.Data.Notifications;

namespace Identity.Tests.E2E;

/// <summary>The service listens for cache invalidations on its database and evicts its own cache by tag, so a write on a replica reaches it.</summary>
[Collection(IdentityApiCollection.Name)]
public sealed class CacheInvalidationWiringTests(IdentityApiFixture fixture)
{
    [Fact]
    public async Task Host_ShouldListenForCacheInvalidations_AndEvictItsCacheByTag()
    {
        var services = fixture.Host.Services;

        services.GetServices<IHostedService>().Should().Contain(service => service.GetType().Name == "PostgresNotificationListenerBackgroundService", "the notification connection is on");
        var handler = services.GetServices<IPostgresNotificationHandler>().Should()
            .ContainSingle(each => each.Channel == CacheInvalidationConstants.DefaultChannel, "the cache invalidation channel has one listener").Which;
        var cache = services.GetRequiredService<ICacheRepository>();
        var tag = $"e2e:wiring:{Guid.NewGuid():N}";
        await cache.SetAsync("e2e:wiring:entry", "seed", new CacheEntryOptions { Expiration = TimeSpan.FromMinutes(10), Tags = [tag] });

        await handler.HandleAsync($"{CacheInvalidationConstants.TagPrefix}{tag}", CancellationToken.None);

        (await cache.GetOrCreateAsync("e2e:wiring:entry", _ => ValueTask.FromResult("rebuilt"))).Should().Be("rebuilt", "a notification of the tag evicts the host's entry");
    }
}
