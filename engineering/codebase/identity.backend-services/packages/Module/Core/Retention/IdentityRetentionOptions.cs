namespace WoD.Sdk.Beta.Be.Identity.Core.Retention;

/// <summary>How long identity keeps rows that only grow, and how its retention passes run; section <c>Identity:Retention</c>.</summary>
/// <remarks>Set in code with <c>.AddIdentityRetention(o => …)</c> or in the host section, which is applied last; it reloads live.</remarks>
public sealed record IdentityRetentionOptions
{
    /// <summary>The host configuration section.</summary>
    public const string SectionName = "Identity:Retention";

    /// <summary>The time between passes of each job; zero or less turns every retention job off. Default 1 hour.</summary>
    public TimeSpan Interval { get; set; } = TimeSpan.FromHours(1);

    /// <summary>The rows one delete statement removes. Default 1000.</summary>
    public int BatchSize { get; set; } = 1000;

    /// <summary>The statements one pass runs at most; the next pass takes the rest. Default 50.</summary>
    public int MaxBatchesPerPass { get; set; } = 50;

    /// <summary>How long a refresh token is kept past its expiry. Default 1 day.</summary>
    public TimeSpan RefreshTokenGrace { get; set; } = TimeSpan.FromDays(1);

    /// <summary>How long a session is kept past its end, by revocation or by expiry. Default 30 days.</summary>
    public TimeSpan EndedSessionRetention { get; set; } = TimeSpan.FromDays(30);

    /// <summary>How long a device confirmation is kept past its expiry. Default 1 day.</summary>
    public TimeSpan DeviceConfirmationRetention { get; set; } = TimeSpan.FromDays(1);

    /// <summary>How long an invitation sign-up request is kept past its expiry. Default 7 days.</summary>
    public TimeSpan SignUpRequestRetention { get; set; } = TimeSpan.FromDays(7);

    /// <summary>How long a Telegram start link is kept past its expiry. Default 1 day.</summary>
    public TimeSpan TelegramLinkRequestRetention { get; set; } = TimeSpan.FromDays(1);

    /// <summary>How long the id of a handled Telegram update is kept, which bounds how late a repeated delivery is still skipped. Default 2 days.</summary>
    public TimeSpan TelegramUpdateRetention { get; set; } = TimeSpan.FromDays(2);
}
