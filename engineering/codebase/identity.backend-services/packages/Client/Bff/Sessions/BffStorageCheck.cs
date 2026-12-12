using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using WoD.Sdk.Beta.Be.Foundation.Configuration;

namespace WoD.Sdk.Beta.Be.Identity.Bff.Sessions;

/// <summary>
/// Refuses to boot a host that is not a local run (not <c>Development</c>, or <c>DEPLOY_ENVIRONMENT</c> set) whose BFF sessions would not outlive or span its processes:
/// the sessions sit in the in-memory distributed cache, or the Data Protection key ring that encrypts them and the cookie
/// is not persisted. Either signs every person out on each restart or deploy, and a second replica cannot read the first's
/// sessions. <see cref="IdentityBffOptions.AllowSingleInstanceBffStore"/> says the host runs one replica; the host then boots and warns.
/// </summary>
/// <param name="services">The application's services.</param>
/// <param name="environment">The host environment.</param>
/// <param name="configuration">The host configuration, read with the environment for <c>DEPLOY_ENVIRONMENT</c>.</param>
/// <param name="options">The BFF options, read for the single-replica declaration.</param>
/// <param name="logger">Receives the warnings.</param>
internal sealed partial class BffStorageCheck(IServiceProvider services, IHostEnvironment environment, IConfiguration configuration, IOptions<IdentityBffOptions> options, ILogger<BffStorageCheck> logger) : IHostedService
{
    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">A host that is not a local run keeps its BFF store where a restart or a second replica loses it, and does not declare one replica.</exception>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (environment.IsLocalRun(configuration))
            return Task.CompletedTask;

        var isInMemory = IsSessionStoreInMemory(services);
        var isUnpersisted = !IsKeyRingPersisted(services);
        if (!isInMemory && !isUnpersisted)
            return Task.CompletedTask;

        if (!options.Value.AllowSingleInstanceBffStore)
        {
            throw new InvalidOperationException(
                "A deployed BFF host keeps its sessions where a restart or a second replica loses them: " +
                string.Join(" and ", new[]
                {
                    isInMemory ? "the sessions are in the in-memory distributed cache" : null,
                    isUnpersisted ? "the Data Protection key ring is not persisted" : null,
                }.OfType<string>()) +
                ". Call AddIdentityBffStore before AddIdentityBff to share both, or set Identity:Client:AllowSingleInstanceBffStore " +
                "(IdentityBffOptions.AllowSingleInstanceBffStore) to true to say this host runs one replica.");
        }

        if (isInMemory)
            LogInMemorySessions(logger);
        if (isUnpersisted)
            LogUnpersistedKeyRing(logger);

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Whether the sessions sit in process memory: the default store over the in-memory distributed cache.</summary>
    /// <param name="services">The application's services.</param>
    internal static bool IsSessionStoreInMemory(IServiceProvider services)
        => services.GetService<IBffSessionRepository>() is DistributedCacheBffSessionRepository
            && services.GetService<IDistributedCache>() is MemoryDistributedCache;

    /// <summary>Whether the Data Protection key ring names a store of its own (<c>PersistKeysTo…</c>), not the default folder of the process.</summary>
    /// <param name="services">The application's services.</param>
    internal static bool IsKeyRingPersisted(IServiceProvider services)
        => services.GetService<IOptions<KeyManagementOptions>>()?.Value.XmlRepository is not null;

    [LoggerMessage(EventId = 7431, Level = LogLevel.Warning,
        Message = "BFF sessions are kept in the in-memory distributed cache, so every restart or deploy signs every person out; register a shared IDistributedCache (Redis, PostgreSQL, SQL Server) before AddIdentityBff")]
    private static partial void LogInMemorySessions(ILogger logger);

    [LoggerMessage(EventId = 7432, Level = LogLevel.Warning,
        Message = "The Data Protection key ring is not persisted, so the BFF's cookies and stored sessions stop decrypting after a restart or deploy; persist it with AddDataProtection().PersistKeysTo… and share it across instances")]
    private static partial void LogUnpersistedKeyRing(ILogger logger);
}
