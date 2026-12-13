using System.Collections.Concurrent;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.OidcServer;

namespace Identity.Tests.E2E.Oidc;

/// <summary>
/// A client secret rotation across the real service: <c>PreviousClientSecret</c> is accepted at the token endpoint beside the new
/// secret while it is configured, kept as a hash only, and refused once the setting is removed; and replicas that boot together
/// seed one client, not two.
/// </summary>
public sealed class OidcClientSeedingTests
{
    private const string Password = "e2e-correct-horse-battery";
    private const string RotatedSecret = "e2e-test-only-rotated-client-secret";
    private const string Stranger = "e2e-test-only-never-configured-secret";
    private const string PreviousProperty = "wod:previous_secret";
    private const string SecretSetting = "Identity:Server:Clients:0:ClientSecret";
    private const string PreviousSetting = "Identity:Server:Clients:0:PreviousClientSecret";

    /// <summary>How many times the concurrent seeding is repeated within one test run.</summary>
    private const int Rounds = 5;

    [Fact]
    public async Task TokenEndpoint_ShouldAcceptThePreviousSecret_WhileItIsConfigured()
    {
        await using var server = new OidcHost(Rotation(RotatedSecret, OidcHost.ClientSecret));
        using var client = server.CreateClient();
        await client.SignUpAndSignInAsync($"overlap-{Guid.NewGuid():N}@example.test", Password);

        (await ExchangeAsync(client, OidcHost.ClientSecret)).Should().BeNull("the previous secret is configured, so apps on it keep working");
        (await ExchangeAsync(client, RotatedSecret)).Should().BeNull("the new secret works from the first boot");
        (await ExchangeAsync(client, Stranger)).Should().Be("invalid_client", "only the two configured secrets pass");
    }

    [Fact]
    public async Task TokenEndpoint_ShouldRefuseThePreviousSecret_OnceItIsRemoved()
    {
        await using var overlap = new OidcHost(Rotation(RotatedSecret, OidcHost.ClientSecret));
        using (var during = overlap.CreateClient())
        {
            await during.SignUpAndSignInAsync($"before-{Guid.NewGuid():N}@example.test", Password);
            (await ExchangeAsync(during, OidcHost.ClientSecret)).Should().BeNull("the overlap is on");
        }

        // The next boot, over the same registry, has the setting removed.
        await using var removed = new OidcHost(new Dictionary<string, string?> { [SecretSetting] = RotatedSecret }, connectionString: overlap.ConnectionString);
        using var after = removed.CreateClient();
        await after.SignUpAndSignInAsync($"after-{Guid.NewGuid():N}@example.test", Password);

        (await ExchangeAsync(after, OidcHost.ClientSecret)).Should().Be("invalid_client", "the overlap ended with the setting");
        (await ExchangeAsync(after, RotatedSecret)).Should().BeNull();
        (await ExchangeAsync(after, Stranger)).Should().Be("invalid_client", "a client with no previous secret takes the current one only");
    }

    [Fact]
    public async Task Seed_ShouldStoreThePreviousSecretAsAHash_AndDropItWhenItIsRemoved()
    {
        await using var overlap = new OidcHost(Rotation(RotatedSecret, OidcHost.ClientSecret));
        using (overlap.CreateClient())
        {
        }

        var stored = await PropertiesOfAsync(overlap);
        stored.Should().NotContain(OidcHost.ClientSecret, "a secret is kept as a hash only").And.NotContain(RotatedSecret);
        using (var properties = JsonDocument.Parse(stored))
        {
            properties.RootElement.GetProperty(PreviousProperty).GetString().Should().NotBeNullOrEmpty().And.NotBe(OidcHost.ClientSecret);
        }

        await using var removed = new OidcHost(new Dictionary<string, string?> { [SecretSetting] = RotatedSecret }, connectionString: overlap.ConnectionString);
        using (removed.CreateClient())
        {
        }

        (await PropertiesOfAsync(removed)).Should().NotContain(PreviousProperty, "the seeder drops the hash with the setting");
    }

    [Fact]
    public async Task TokenEndpoint_ShouldFollowTheConfiguredPair_WhenARotationIsRolledBack()
    {
        await using var rotated = new OidcHost(Rotation(RotatedSecret, OidcHost.ClientSecret));
        using (rotated.CreateClient())
        {
        }

        // The roll-back: the old secret is current again and the rotated one is the overlap.
        await using var rolledBack = new OidcHost(Rotation(OidcHost.ClientSecret, RotatedSecret), connectionString: rotated.ConnectionString);
        using var client = rolledBack.CreateClient();
        await client.SignUpAndSignInAsync($"rollback-{Guid.NewGuid():N}@example.test", Password);

        (await ExchangeAsync(client, OidcHost.ClientSecret)).Should().BeNull();
        (await ExchangeAsync(client, RotatedSecret)).Should().BeNull();
        (await ExchangeAsync(client, Stranger)).Should().Be("invalid_client");
    }

    [Fact]
    public async Task Seed_ShouldLeaveTheRowUntouched_WhenTheSameRotationIsSeededTwice()
    {
        await using var server = new OidcHost(Rotation(RotatedSecret, OidcHost.ClientSecret));
        using (server.CreateClient())
        {
        }

        var seeded = await RowOfAsync(server);
        seeded.Properties.Should().Contain(PreviousProperty, "the first boot stored the hash");

        // The same pair again, as a second pass and as a restart over the same registry: a stored hash that still matches is kept.
        await SeedAsync(server);
        await using var restarted = new OidcHost(Rotation(RotatedSecret, OidcHost.ClientSecret), connectionString: server.ConnectionString);
        using (restarted.CreateClient())
        {
        }

        (await RowOfAsync(restarted)).Should().Be(seeded, "an unchanged pair rewrites nothing: not the hashes, not the concurrency stamp");
    }

    [Fact]
    public async Task TokenEndpoint_ShouldNotLogTheSecrets_DuringAnOverlap()
    {
        var log = new CapturedLog();
        var settings = Rotation(RotatedSecret, OidcHost.ClientSecret);
        settings["Logging:LogLevel:Default"] = "Trace";
        await using var server = new OidcHost(settings, services => log.TeeInto(services));
        using var client = server.CreateClient();
        await client.SignUpAndSignInAsync($"nolog-{Guid.NewGuid():N}@example.test", Password);

        (await ExchangeAsync(client, OidcHost.ClientSecret)).Should().BeNull("the previous secret is accepted");
        (await ExchangeAsync(client, RotatedSecret)).Should().BeNull();
        (await ExchangeAsync(client, Stranger)).Should().Be("invalid_client");
        await SeedAsync(server);

        var row = await RowOfAsync(server);
        using var properties = JsonDocument.Parse(row.Properties);
        var previousHash = properties.RootElement.GetProperty(PreviousProperty).GetString();
        var entries = log.Entries.ToList();
        entries.Should().Contain(entry => entry.Contains("ID6161") || entry.Contains(OidcHost.ClientId), "the capture heard the seeding and the exchanges");
        foreach (var secret in new[] { OidcHost.ClientSecret, RotatedSecret, Stranger, previousHash, row.ClientSecret })
        {
            secret.Should().NotBeNullOrEmpty();
            entries.Should().NotContain(entry => entry.Contains(secret!, StringComparison.Ordinal), "no log line carries a secret or its hash");
        }
    }

    [Fact]
    public async Task SeedAsync_ShouldCreateOneClient_WhenTwoHostsSeedTogether()
    {
        await using var first = new OidcHost();
        using var firstStarted = first.CreateClient();
        await using var second = new OidcHost(connectionString: first.ConnectionString);
        using var secondStarted = second.CreateClient();

        for (var round = 0; round < Rounds; round++)
        {
            await using (var scope = first.Host.Services.CreateAsyncScope())
            {
                await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().OidcApplications
                    .Where(application => application.ClientId == OidcHost.ClientId)
                    .ExecuteDeleteAsync();
            }

            // Both replicas find no client before either creates it: the gate lets them leave together.
            var gate = new TaskCompletionSource();
            var seeding = new[] { first, second }.Select(host => Task.Run(async () =>
            {
                await gate.Task;
                await SeedAsync(host);
            })).ToArray();
            gate.SetResult();

            var seed = () => Task.WhenAll(seeding);
            await seed.Should().NotThrowAsync($"round {round}: two replicas seeding at once must not race the create");
            (await CountClientsAsync(first)).Should().Be(1, $"round {round}");
        }
    }

    private static Dictionary<string, string?> Rotation(string current, string previous)
        => new() { [SecretSetting] = current, [PreviousSetting] = previous };

    /// <summary>One code-flow exchange with <paramref name="secret"/>; null when the token endpoint answers, else its error.</summary>
    private static async Task<string?> ExchangeAsync(OidcTestClient client, string secret)
    {
        var (verifier, challenge) = OidcTestClient.CreatePkce();
        using var authorized = await client.AuthorizeAsync(challenge);
        var code = OidcTestClient.QueryOf(authorized)["code"].ToString();
        using var response = await client.Http.PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = OidcHost.RedirectUri,
            ["code_verifier"] = verifier,
            ["client_id"] = OidcHost.ClientId,
            ["client_secret"] = secret,
        }));
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.TryGetProperty("error", out var error) ? error.GetString() : null;
    }

    private static async Task SeedAsync(OidcHost host)
    {
        await using var scope = host.Host.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<OidcClientSeeder>().SeedAsync(CancellationToken.None);
    }

    private static async Task<int> CountClientsAsync(OidcHost host)
    {
        await using var scope = host.Host.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().OidcApplications.CountAsync(application => application.ClientId == OidcHost.ClientId);
    }

    private static async Task<StoredClient> RowOfAsync(OidcHost host)
    {
        await using var scope = host.Host.Services.CreateAsyncScope();
        var row = await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().OidcApplications.AsNoTracking().SingleAsync(application => application.ClientId == OidcHost.ClientId);
        return new StoredClient(row.ClientSecret, row.Properties ?? "{}", row.ConcurrencyToken);
    }

    /// <summary>What a rewrite of the registry row would change.</summary>
    private sealed record StoredClient(string? ClientSecret, string Properties, string? ConcurrencyToken);

    /// <summary>
    /// Every line the host logs at Information and above, but EF's own, as text: the category, the event, the message, its structured values and the
    /// exception. It wraps the host's logger factory, whatever logging the host runs, so each logger the container makes also tells it.
    /// </summary>
    private sealed class CapturedLog
    {
        private readonly ConcurrentQueue<string> _entries = new();

        public IEnumerable<string> Entries => _entries;

        public void TeeInto(IServiceCollection services)
        {
            var original = services.Last(descriptor => descriptor.ServiceType == typeof(ILoggerFactory) && !descriptor.IsKeyedService);
            services.Remove(original);
            services.AddSingleton<ILoggerFactory>(provider => new TeeFactory(
                (ILoggerFactory)(original.ImplementationInstance ?? original.ImplementationFactory?.Invoke(provider) ?? ActivatorUtilities.CreateInstance(provider, original.ImplementationType!)),
                this));
        }

        private sealed class TeeFactory(ILoggerFactory inner, CapturedLog log) : ILoggerFactory
        {
            public void AddProvider(ILoggerProvider provider) => inner.AddProvider(provider);

            public ILogger CreateLogger(string categoryName) => new Tee(inner.CreateLogger(categoryName), new Capture(categoryName, log._entries));

            public void Dispose() => inner.Dispose();
        }

        private sealed class Tee(ILogger inner, ILogger capture) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => inner.BeginScope(state);

            public bool IsEnabled(LogLevel logLevel) => inner.IsEnabled(logLevel) || capture.IsEnabled(logLevel);

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                if (inner.IsEnabled(logLevel))
                    inner.Log(logLevel, eventId, state, exception, formatter);
                if (capture.IsEnabled(logLevel))
                    capture.Log(logLevel, eventId, state, exception, formatter);
            }
        }

        private sealed class Capture(string category, ConcurrentQueue<string> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            // EF's command log on a Development host echoes every parameter (sensitive-data logging), the registry's hashes among them;
            // that is EF's setting, not a line this service writes, so the capture leaves it out.
            public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information && !category.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal);

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                var values = state is IEnumerable<KeyValuePair<string, object?>> pairs ? string.Join(' ', pairs.Select(pair => $"{pair.Key}={pair.Value}")) : string.Empty;
                entries.Enqueue($"{category} {eventId.Id} {formatter(state, exception)} {values} {exception}");
            }
        }
    }

    private static async Task<string> PropertiesOfAsync(OidcHost host)
    {
        await using var scope = host.Host.Services.CreateAsyncScope();
        var row = await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().OidcApplications.AsNoTracking().SingleAsync(application => application.ClientId == OidcHost.ClientId);
        return row.Properties ?? "{}";
    }
}
