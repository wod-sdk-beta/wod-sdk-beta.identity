using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using WoD.Sdk.Beta.Be.Identity.DataProtection;
using WoD.Sdk.Beta.Be.Identity.OidcServer;

namespace WoD.Sdk.Beta.Be.Identity.Keys;

/// <summary>
/// Reports the instance's certificates (the OIDC server's signing and encryption ones, and the Data Protection ring's when it
/// lists any): Unhealthy when a role has none valid now, Degraded when the one that lasts longest ends within
/// <see cref="WarningPeriod"/>. A certificate past its end keeps working until the next restart, which then refuses to boot, so
/// the date is an outage that this check turns into a warning; <see cref="WarnAsync"/> repeats it in the log once a day.
/// </summary>
/// <remarks>The answer is kept for <see cref="CacheFor"/>, so a probe that polls does not read the certificate files each time.</remarks>
/// <param name="source">The certificate source the boot check reads.</param>
/// <param name="options">The server options; ephemeral keys (a local run) have no end.</param>
/// <param name="time">The clock.</param>
/// <param name="logger">Receives the daily warning.</param>
/// <param name="ring">The Data Protection ring's certificates; null when the host registers no ring.</param>
internal sealed partial class ServerKeysHealthCheck(
    ISigningKeySource source,
    IOptions<OidcServerOptions> options,
    TimeProvider time,
    ILogger<ServerKeysHealthCheck> logger,
    DataProtectionRingCertificates? ring = null) : IHealthCheck
{
    /// <summary>The health check's name.</summary>
    public const string Name = "identity-keys";

    /// <summary>The daily warning job's name.</summary>
    public const string WarningJobName = "identity-keys-warning";

    /// <summary>How long before its end a role's last certificate is reported Degraded.</summary>
    public static readonly TimeSpan WarningPeriod = TimeSpan.FromDays(30);

    /// <summary>How long an answer is kept before the certificates are read again.</summary>
    public static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(5);

    private (DateTimeOffset At, HealthCheckResult Result)? _cached;

    /// <inheritdoc />
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var now = time.GetUtcNow();
        if (_cached is { } cached && now - cached.At < CacheFor)
            return Task.FromResult(cached.Result);

        var result = Evaluate(now);
        _cached = (now, result);
        return Task.FromResult(result);
    }

    /// <summary>Logs a warning when a certificate role is past its end or near it; the periodic job calls it once a day.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the check is done.</returns>
    public async Task WarnAsync(CancellationToken cancellationToken)
    {
        var result = await CheckHealthAsync(new HealthCheckContext(), cancellationToken);
        if (result.Status != HealthStatus.Healthy)
            LogExpiring(logger, result.Status, result.Description ?? string.Empty);
    }

    private HealthCheckResult Evaluate(DateTimeOffset now)
    {
        if (options.Value.Keys.IsEphemeral && ring is not { All.Count: > 0 })
            return HealthCheckResult.Healthy("Ephemeral keys (a local run).");

        var worst = HealthStatus.Healthy;
        var notes = new List<string>();
        if (!options.Value.Keys.IsEphemeral)
        {
            var set = source.Load();
            try
            {
                foreach (var role in Enum.GetValues<SigningKeyRole>())
                    worst = Judge($"{role}", set.Of(role), now, worst, notes);
            }
            finally
            {
                // The source hands over new certificates on each call, and only their dates are read here.
                foreach (var certificate in set.Signing.Concat(set.Encryption))
                    certificate.Dispose();
            }
        }

        if (ring is { All.Count: > 0 })
            worst = Judge("Data Protection ring", ring.All, now, worst, notes);

        return new HealthCheckResult(worst, notes.Count == 0 ? "Every certificate role has more than 30 days left." : string.Join(' ', notes));
    }

    private static HealthStatus Judge(string role, IEnumerable<X509Certificate2> certificates, DateTimeOffset now, HealthStatus worst, List<string> notes)
    {
        var valid = certificates.Where(certificate => SigningKeySet.IsValidAt(certificate, now)).ToList();
        if (valid.Count == 0)
        {
            notes.Add($"No {role} certificate is valid now; the next restart refuses to boot.");
            return HealthStatus.Unhealthy;
        }

        var lastEnd = valid.Max(certificate => new DateTimeOffset(certificate.NotAfter.ToUniversalTime()));
        if (lastEnd - now > WarningPeriod)
            return worst;

        notes.Add($"The last {role} certificate ends {lastEnd:u}; add its successor before then.");
        return worst == HealthStatus.Unhealthy ? worst : HealthStatus.Degraded;
    }

    [LoggerMessage(EventId = 7102, Level = LogLevel.Warning, Message = "Certificates are {Status}: {Description}")]
    private static partial void LogExpiring(ILogger logger, HealthStatus status, string description);
}
