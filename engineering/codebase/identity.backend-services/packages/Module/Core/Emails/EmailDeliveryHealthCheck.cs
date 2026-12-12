using Microsoft.Extensions.Diagnostics.HealthChecks;
using WoD.Sdk.Beta.Be.Comms.Email;

namespace WoD.Sdk.Beta.Be.Identity.Core.Emails;

/// <summary>
/// Reports Degraded while no SMTP relay is configured, since every account email, code and invitation is then skipped; never
/// Unhealthy, so a deploy that lacks a relay still serves. It reads the configuration, it does not reach the relay.
/// </summary>
/// <param name="broker">The registered email broker.</param>
internal sealed class EmailDeliveryHealthCheck(IEmailBroker broker) : IHealthCheck
{
    /// <summary>The health check's name.</summary>
    public const string Name = "identity-email";

    /// <inheritdoc />
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
        => Task.FromResult(broker is UnconfiguredEmailBroker
            ? HealthCheckResult.Degraded("No SMTP relay is configured (Identity:Email:Smtp:Host); every email is skipped.")
            : HealthCheckResult.Healthy("An email broker is configured."));
}
