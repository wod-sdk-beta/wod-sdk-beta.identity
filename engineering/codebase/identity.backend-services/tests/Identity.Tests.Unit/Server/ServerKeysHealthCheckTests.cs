using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using AwesomeAssertions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using WoD.Sdk.Beta.Be.Identity.DataProtection;
using WoD.Sdk.Beta.Be.Identity.Keys;
using WoD.Sdk.Beta.Be.Identity.OidcServer;

namespace WoD.Sdk.Beta.Be.Identity.Tests.Server;

/// <summary>The keys check turns a certificate's end date into a warning before it becomes a refused boot.</summary>
public sealed class ServerKeysHealthCheckTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Check_ShouldBeHealthy_WhenEveryRoleHasMoreThanThirtyDaysLeft()
        => (await CheckAsync(Certificate(daysLeft: 90), Certificate(daysLeft: 90))).Status.Should().Be(HealthStatus.Healthy);

    [Fact]
    public async Task Check_ShouldBeDegraded_WhenTheLastCertificateOfARoleEndsWithinThirtyDays()
    {
        var result = await CheckAsync(Certificate(daysLeft: 20), Certificate(daysLeft: 90));

        result.Status.Should().Be(HealthStatus.Degraded);
        result.Description.Should().Contain("Signing");
    }

    [Fact]
    public async Task Check_ShouldStayHealthy_WhileALongerLivedSuccessorIsListed()
        => (await CheckAsync([Certificate(daysLeft: 5), Certificate(daysLeft: 200)], [Certificate(daysLeft: 90)])).Status.Should().Be(HealthStatus.Healthy);

    [Fact]
    public async Task Check_ShouldBeUnhealthy_WhenARoleHasNoValidCertificate()
        => (await CheckAsync(Certificate(daysLeft: -1), Certificate(daysLeft: 90))).Status.Should().Be(HealthStatus.Unhealthy);

    [Fact]
    public async Task Check_ShouldBeDegraded_WhenTheRingCertificateEndsWithinThirtyDays()
    {
        var result = await CheckAsync([Certificate(daysLeft: 90)], [Certificate(daysLeft: 90)], Ring(daysLeft: 10));

        result.Status.Should().Be(HealthStatus.Degraded);
        result.Description.Should().Contain("Data Protection ring");
    }

    [Fact]
    public async Task Check_ShouldBeUnhealthy_WhenTheRingHasNoValidCertificate()
        => (await CheckAsync([Certificate(daysLeft: 90)], [Certificate(daysLeft: 90)], Ring(daysLeft: -2))).Status.Should().Be(HealthStatus.Unhealthy);

    [Fact]
    public async Task Check_ShouldBeHealthy_WhenTheRingHasMoreThanThirtyDaysLeft_OrListsNone()
    {
        (await CheckAsync([Certificate(daysLeft: 90)], [Certificate(daysLeft: 90)], Ring(daysLeft: 120))).Status.Should().Be(HealthStatus.Healthy);
        (await CheckAsync([Certificate(daysLeft: 90)], [Certificate(daysLeft: 90)], new DataProtectionRingCertificates(new DataProtectionRingOptions(), new FakeTimeProvider(Now)))).Status.Should().Be(HealthStatus.Healthy);
    }

    [Fact]
    public async Task Check_ShouldReadTheCertificatesOnce_WithinTheCacheWindow_AndAgainAfterIt()
    {
        var time = new FakeTimeProvider(Now);
        var source = new Source(new SigningKeySet([Certificate(daysLeft: 90)], [Certificate(daysLeft: 90)]));
        var check = new ServerKeysHealthCheck(source, Options.Create(new OidcServerOptions()), time, NullLogger<ServerKeysHealthCheck>.Instance);

        await check.CheckHealthAsync(new HealthCheckContext());
        time.Advance(ServerKeysHealthCheck.CacheFor / 2);
        await check.CheckHealthAsync(new HealthCheckContext());
        time.Advance(ServerKeysHealthCheck.CacheFor);
        await check.CheckHealthAsync(new HealthCheckContext());

        source.Loads.Should().Be(2);
    }

    [Fact]
    public async Task Warn_ShouldLogAWarning_OnlyWhileACertificateIsNearItsEnd()
    {
        var near = new CapturedLogger();
        var far = new CapturedLogger();

        await CheckerFor(new SigningKeySet([Certificate(daysLeft: 12)], [Certificate(daysLeft: 90)]), near).WarnAsync(CancellationToken.None);
        await CheckerFor(new SigningKeySet([Certificate(daysLeft: 90)], [Certificate(daysLeft: 90)]), far).WarnAsync(CancellationToken.None);

        near.Entries.Should().ContainSingle(entry => entry.Level == LogLevel.Warning && entry.Message.Contains("Signing", StringComparison.Ordinal));
        far.Entries.Should().BeEmpty();
    }

    [Fact]
    public async Task Check_ShouldDisposeTheCertificatesItLoaded_AndLeaveTheRingsAlone()
    {
        var source = new Source(new SigningKeySet([Certificate(daysLeft: 90)], [Certificate(daysLeft: 90)]));
        var ring = Ring(daysLeft: 120);
        var check = new ServerKeysHealthCheck(source, Options.Create(new OidcServerOptions()), new FakeTimeProvider(Now), NullLogger<ServerKeysHealthCheck>.Instance, ring);

        (await check.CheckHealthAsync(new HealthCheckContext())).Status.Should().Be(HealthStatus.Healthy);

        source.Handed.Should().HaveCount(2);
        foreach (var certificate in source.Handed)
        {
            var read = () => certificate.NotAfter;
            read.Should().Throw<Exception>("the check disposes what it loaded");
        }

        ring.All.Should().OnlyContain(certificate => certificate.NotAfter > Now.UtcDateTime, "the ring owns its certificates");
    }

    private static Task<HealthCheckResult> CheckAsync(X509Certificate2 signing, X509Certificate2 encryption) => CheckAsync([signing], [encryption]);

    private static Task<HealthCheckResult> CheckAsync(X509Certificate2[] signing, X509Certificate2[] encryption, DataProtectionRingCertificates? ring = null)
        => new ServerKeysHealthCheck(new Source(new SigningKeySet(signing, encryption)), Options.Create(new OidcServerOptions()), new FakeTimeProvider(Now), NullLogger<ServerKeysHealthCheck>.Instance, ring)
            .CheckHealthAsync(new HealthCheckContext());

    private static ServerKeysHealthCheck CheckerFor(SigningKeySet set, ILogger<ServerKeysHealthCheck> logger)
        => new(new Source(set), Options.Create(new OidcServerOptions()), new FakeTimeProvider(Now), logger);

    private static DataProtectionRingCertificates Ring(int daysLeft)
    {
        using var certificate = SigningCertificateGenerator.CreateDataProtection(Now.AddDays(daysLeft - 365), TimeSpan.FromDays(365));
        return new DataProtectionRingCertificates(new DataProtectionRingOptions { Certificates = [SigningCertificateGenerator.ExportPem(certificate)] }, new FakeTimeProvider(Now));
    }

    private static X509Certificate2 Certificate(int daysLeft)
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return request.CreateSelfSigned(Now.AddDays(daysLeft - 365), Now.AddDays(daysLeft));
    }

    /// <summary>Hands out a copy of the certificates on each load, as a real source reads them anew, and remembers what it handed out.</summary>
    private sealed class Source(SigningKeySet set) : ISigningKeySource
    {
        public int Loads { get; private set; }

        public List<X509Certificate2> Handed { get; } = [];

        public SigningKeySet Load()
        {
            Loads++;
            return new SigningKeySet(Copies(set.Signing), Copies(set.Encryption));
        }

        private X509Certificate2[] Copies(IReadOnlyList<X509Certificate2> certificates)
            => [.. certificates.Select(certificate =>
            {
                var copy = new X509Certificate2(certificate);
                Handed.Add(copy);
                return copy;
            })];
    }

    private sealed class CapturedLogger : ILogger<ServerKeysHealthCheck>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Entries.Add((logLevel, formatter(state, exception)));
    }
}
