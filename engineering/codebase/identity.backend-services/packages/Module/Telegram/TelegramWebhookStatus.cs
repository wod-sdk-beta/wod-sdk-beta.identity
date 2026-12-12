namespace WoD.Sdk.Beta.Be.Identity.Telegram;

/// <summary>Holds what the last webhook registration found, for <see cref="TelegramWebhookHealthCheck"/>: a reason, or null when it found nothing wrong or has not run.</summary>
internal sealed class TelegramWebhookStatus
{
    private volatile string? _problem;

    /// <summary>Gets why Telegram may not reach the instance, or null.</summary>
    public string? Problem => _problem;

    /// <summary>Records that registration was refused or impossible.</summary>
    /// <param name="problem">The reason.</param>
    public void Fail(string problem) => _problem = problem;

    /// <summary>Records that Telegram delivers to the instance's address.</summary>
    public void Clear() => _problem = null;
}
