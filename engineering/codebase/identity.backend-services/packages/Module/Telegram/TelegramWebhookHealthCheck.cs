using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace WoD.Sdk.Beta.Be.Identity.Telegram;

/// <summary>
/// Reports Degraded while a deployed bot in webhook mode could not register its webhook (no public address, or Telegram refused
/// it), never Unhealthy: the instance serves, only the bot does not hear. It reads what the start's registration found; it makes no call.
/// </summary>
/// <param name="status">What the registration found.</param>
/// <param name="options">The bot's options; an off bot has nothing to report.</param>
internal sealed class TelegramWebhookHealthCheck(TelegramWebhookStatus status, IOptionsMonitor<TelegramBotOptions> options) : IHealthCheck
{
    /// <summary>The health check's name.</summary>
    public const string Name = "identity-telegram";

    /// <inheritdoc />
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var current = options.CurrentValue;
        if (!current.IsEnabled || current.UpdateMode != TelegramUpdateMode.Webhook || status.Problem is not { } problem)
            return Task.FromResult(HealthCheckResult.Healthy("The Telegram webhook reports no problem."));

        return Task.FromResult(HealthCheckResult.Degraded(problem));
    }
}
