using AwesomeAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using WoD.Sdk.Beta.Be.Caching.Postgres;
using WoD.Sdk.Beta.Be.Data.Migrations.Bespoke;
using WoD.Sdk.Beta.Be.Identity.Bff;
using WoD.Sdk.Beta.Be.Identity.Bff.Sessions;
using WoD.Sdk.Beta.Be.Identity.Tests.Server;
using WoD.Sdk.Beta.Be.Web.DataProtection.Postgres;

namespace WoD.Sdk.Beta.Be.Identity.Tests.Bff;

/// <summary>A boot that is not a local run refuses while the BFF keeps its sessions or its key ring where a restart loses them, unless the host says it runs one replica.</summary>
public sealed class BffStorageCheckTests
{
    /// <summary>A connection string that is never opened: the store registers without a connection.</summary>
    private const string StoreConnection = "Host=db.example.test;Database=app";

    [Fact]
    public async Task DeployedBoot_ShouldRefuse_WithTheInMemoryCacheAndTheUnpersistedKeyRing()
    {
        var logger = new CapturingLogger();
        await using var provider = Provider(isDeployed: true);

        var start = () => CheckOf(provider, logger).StartAsync(CancellationToken.None);

        var failure = await start.Should().ThrowAsync<InvalidOperationException>();
        failure.Which.Message.Should().Contain("in-memory distributed cache").And.Contain("key ring is not persisted")
            .And.Contain("AddIdentityBffStore").And.Contain("AllowSingleInstanceBffStore");
    }

    [Fact]
    public async Task ProductionHostWithoutDeployEnvironment_ShouldRefuse_WithTheDefaults()
    {
        var logger = new CapturingLogger();
        await using var provider = Provider(isDeployed: false, environment: Environments.Production);

        var start = () => CheckOf(provider, logger).StartAsync(CancellationToken.None);

        var failure = await start.Should().ThrowAsync<InvalidOperationException>("a host outside Development is not a local run, with or without DEPLOY_ENVIRONMENT");
        failure.Which.Message.Should().Contain("in-memory distributed cache").And.Contain("key ring is not persisted");
    }

    [Fact]
    public async Task DeployedBoot_ShouldRefuse_WhenOnlyTheKeyRingIsUnpersisted()
    {
        var logger = new CapturingLogger();
        await using var provider = Provider(isDeployed: true, services => services.AddSingleton<IDistributedCache, SharedCache>());

        var start = () => CheckOf(provider, logger).StartAsync(CancellationToken.None);

        var failure = await start.Should().ThrowAsync<InvalidOperationException>();
        failure.Which.Message.Should().Contain("key ring is not persisted").And.NotContain("in-memory distributed cache");
    }

    [Fact]
    public async Task DeployedBoot_ShouldWarnAndBoot_WhenTheHostSaysItRunsOneReplica()
    {
        var logger = new CapturingLogger();
        await using var provider = Provider(isDeployed: true, services => services.Configure<IdentityBffOptions>(options => options.AllowSingleInstanceBffStore = true));

        await CheckOf(provider, logger).StartAsync(CancellationToken.None);

        logger.Warnings.Should().HaveCount(2);
        logger.Warnings.Should().Contain(message => message.Contains("in-memory distributed cache", StringComparison.Ordinal));
        logger.Warnings.Should().Contain(message => message.Contains("key ring is not persisted", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DeployedBoot_ShouldStayQuiet_WithTheStoreHelper()
    {
        var logger = new CapturingLogger();
        await using var provider = Provider(isDeployed: true, services => services.AddIdentityBffStore(StoreConnection, "ocharo"));

        await CheckOf(provider, logger).StartAsync(CancellationToken.None);

        logger.Warnings.Should().BeEmpty("one call gave the BFF a shared cache and a persisted ring");
    }

    [Fact]
    public async Task AddIdentityBffStore_ShouldPersistTheRingInPostgres()
    {
        await using var provider = Provider(isDeployed: true, services => services.AddIdentityBffStore(StoreConnection, "ocharo"));

        var ring = provider.GetRequiredService<IOptions<KeyManagementOptions>>().Value.XmlRepository;

        ring.Should().NotBeNull();
        ring!.GetType().FullName.Should().Be("WoD.Sdk.Beta.Be.Web.DataProtection.Postgres.PostgresXmlRepository", "the ring sits in the same database as the sessions, not in a directory");
        provider.GetRequiredService<IDistributedCache>().GetType().FullName.Should().Contain("Postgres", "the sessions sit in the PostgreSQL distributed cache");
    }

    [Fact]
    public async Task AddIdentityBffStore_ShouldKeepTheApplicationName_ForEveryReplica()
    {
        await using var provider = Provider(isDeployed: true, services => services.AddIdentityBffStore(StoreConnection, "ocharo"));

        provider.GetRequiredService<IOptions<DataProtectionOptions>>().Value.ApplicationDiscriminator.Should().Be("ocharo");
    }

    [Fact]
    public async Task AddIdentityBffStore_ShouldRegisterBothMigrationSets_OnOneConnectionString()
    {
        await using var provider = Provider(isDeployed: true, services => services.AddIdentityBffStore(StoreConnection, "ocharo"));

        var sets = provider.GetRequiredService<IMigrationSetRegistry>();

        sets.Contains("distributed_cache").Should().BeTrue("the host's migrate step creates the cache table from the be sdk set");
        sets.Contains("data_protection_keys").Should().BeTrue("the host's migrate step creates the key table from the be sdk set");
        provider.GetRequiredService<PostgresDistributedCacheOptions>().ConnectionString.Should().Be(StoreConnection);
        provider.GetRequiredService<PostgresDataProtectionKeysOptions>().ConnectionString.Should().Be(StoreConnection, "the key table and the cache table sit in one database");
    }

    [Fact]
    public async Task DeployedBoot_ShouldStayQuiet_WithASharedCacheAndAPersistedRing()
    {
        var logger = new CapturingLogger();
        var keys = Directory.CreateTempSubdirectory("bff-keys-");
        try
        {
            await using var provider = Provider(isDeployed: true, services =>
            {
                services.AddDataProtection().PersistKeysToFileSystem(keys);
                services.AddSingleton<IDistributedCache, SharedCache>();
            });

            await CheckOf(provider, logger).StartAsync(CancellationToken.None);

            logger.Warnings.Should().BeEmpty();
        }
        finally
        {
            keys.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task LocalRun_ShouldStayQuiet_OnTheDefaults()
    {
        if (Environment.GetEnvironmentVariable("DEPLOY_ENVIRONMENT") is { Length: > 0 })
            return;

        var logger = new CapturingLogger();
        await using var provider = Provider(isDeployed: false);

        await CheckOf(provider, logger).StartAsync(CancellationToken.None);

        logger.Warnings.Should().BeEmpty();
    }

    private static BffStorageCheck CheckOf(ServiceProvider provider, ILogger<BffStorageCheck> logger)
        => new(provider, provider.GetRequiredService<IHostEnvironment>(), provider.GetRequiredService<IConfiguration>(), provider.GetRequiredService<IOptions<IdentityBffOptions>>(), logger);

    private static ServiceProvider Provider(bool isDeployed, Action<IServiceCollection>? configure = null, string environment = "Development")
    {
        var settings = new Dictionary<string, string?>
        {
            ["Identity:Client:Authority"] = "https://id.example.test",
            ["Identity:Client:ClientId"] = "desk",
        };
        if (isDeployed)
            settings["DEPLOY_ENVIRONMENT"] = "dev";

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
        services.AddSingleton<IHostEnvironment>(new TestHostEnvironment { EnvironmentName = environment });
        services.AddLogging();
        configure?.Invoke(services);
        services.AddIdentityBff();
        return services.BuildServiceProvider();
    }

    private sealed class CapturingLogger : ILogger<BffStorageCheck>
    {
        public List<string> Warnings { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
                Warnings.Add(formatter(state, exception));
        }
    }

    /// <summary>A stand-in for a shared cache such as Redis.</summary>
    private sealed class SharedCache : IDistributedCache
    {
        public byte[]? Get(string key) => null;

        public Task<byte[]?> GetAsync(string key, CancellationToken token = default) => Task.FromResult<byte[]?>(null);

        public void Refresh(string key)
        {
        }

        public Task RefreshAsync(string key, CancellationToken token = default) => Task.CompletedTask;

        public void Remove(string key)
        {
        }

        public Task RemoveAsync(string key, CancellationToken token = default) => Task.CompletedTask;

        public void Set(string key, byte[] value, DistributedCacheEntryOptions options)
        {
        }

        public Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken token = default) => Task.CompletedTask;
    }
}
