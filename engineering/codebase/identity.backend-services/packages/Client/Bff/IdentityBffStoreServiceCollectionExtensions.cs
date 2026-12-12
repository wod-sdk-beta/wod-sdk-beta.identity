using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using WoD.Sdk.Beta.Be.Caching.Postgres;

namespace WoD.Sdk.Beta.Be.Identity.Bff;

/// <summary>Registers the shared session store and the persisted key ring a deployed BFF needs.</summary>
public static class IdentityBffStoreServiceCollectionExtensions
{
    /// <summary>
    /// Keep the BFF's sessions in the PostgreSQL distributed cache of the be sdk (shared by every replica, and by a restart) and
    /// persist the Data Protection key ring that encrypts them and the cookie in <paramref name="keyRing"/>.
    /// </summary>
    /// <remarks>
    ///   - call it before <c>AddIdentityBff</c>; the deployed-boot warnings of <c>BffStorageCheck</c> then stay quiet
    ///   - the cache table belongs to the be sdk migration set <c>cache</c>: run the host's migrate step on deploy
    ///   - <paramref name="keyRing"/> must outlive a deploy and be shared by every replica (a mounted volume); for another store, register
    ///     <c>AddDataProtection().PersistKeysTo…</c> and a shared <c>IDistributedCache</c> yourself instead
    ///   - <paramref name="applicationName"/> must be the same on every replica of the product
    /// </remarks>
    /// <param name="services">The service collection.</param>
    /// <param name="connectionString">The PostgreSQL connection string of the cache table.</param>
    /// <param name="keyRing">The directory holding the key ring.</param>
    /// <param name="applicationName">The Data Protection application name, shared by the replicas.</param>
    /// <returns>The same <see cref="IServiceCollection"/> for chaining.</returns>
    public static IServiceCollection AddIdentityBffStore(this IServiceCollection services, string connectionString, DirectoryInfo keyRing, string applicationName)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        ArgumentNullException.ThrowIfNull(keyRing);
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationName);

        services.AddPostgresDistributedCache(options => options.ConnectionString = connectionString);
        services.AddDataProtection().SetApplicationName(applicationName).PersistKeysToFileSystem(keyRing);
        return services;
    }
}
