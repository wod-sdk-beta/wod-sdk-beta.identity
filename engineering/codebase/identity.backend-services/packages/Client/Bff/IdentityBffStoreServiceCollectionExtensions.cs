using Microsoft.Extensions.DependencyInjection;
using WoD.Sdk.Beta.Be.Caching.Postgres;
using WoD.Sdk.Beta.Be.Web.DataProtection;
using WoD.Sdk.Beta.Be.Web.DataProtection.Postgres;

namespace WoD.Sdk.Beta.Be.Identity.Bff;

/// <summary>Registers the shared session store and the persisted key ring a deployed BFF needs.</summary>
public static class IdentityBffStoreServiceCollectionExtensions
{
    /// <summary>
    /// Keep the BFF's sessions in the PostgreSQL distributed cache of the be sdk and the Data Protection key ring that encrypts them
    /// and the cookie in a PostgreSQL table of the same database, shared by every replica and by a restart.
    /// </summary>
    /// <remarks>
    ///   - call it before <c>AddIdentityBff</c>; the deployed-boot check of <c>BffStorageCheck</c> then stays quiet
    ///   - both tables come from be sdk migration sets, <c>distributed_cache</c> and <c>data_protection_keys</c>: the host's migrate step creates them on deploy
    ///   - no volume holds a key; the ring is stored unencrypted, so restrict access to the table
    ///   - key files of an earlier deploy are not imported: the first deploy on this store signs every BFF session out once
    ///   - <paramref name="applicationName"/> must be the same on every replica of one product and differ between products that share a database; for another store, register
    ///     <c>AddDataProtection().PersistKeysTo…</c> and a shared <c>IDistributedCache</c> yourself instead
    /// </remarks>
    /// <param name="services">The service collection.</param>
    /// <param name="connectionString">The PostgreSQL connection string of the database that holds the cache table and the key table.</param>
    /// <param name="applicationName">The Data Protection application name: one value for all replicas of a product, a different one for each product on the same database.</param>
    /// <returns>The same <see cref="IServiceCollection"/> for chaining.</returns>
    public static IServiceCollection AddIdentityBffStore(this IServiceCollection services, string connectionString, string applicationName)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationName);

        services.AddPostgresDistributedCache(options => options.ConnectionString = connectionString);
        services.AddPersistentDataProtection(options => options.ApplicationName = applicationName);
        services.AddPostgresDataProtectionKeys(options => options.ConnectionString = connectionString);
        return services;
    }
}
