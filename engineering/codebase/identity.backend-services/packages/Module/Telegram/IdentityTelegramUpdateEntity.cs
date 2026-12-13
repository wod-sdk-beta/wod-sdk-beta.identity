namespace WoD.Sdk.Beta.Be.Identity.Telegram;

/// <summary>
/// One Telegram update the instance's bot handled (<c>identity_telegram_updates</c>): <see cref="TelegramUpdateDispatcher"/> inserts it
/// as the first statement of the unit that handles the update, so a repeat of the same update id is skipped. The job
/// <c>identity-retention-telegram-updates</c> deletes rows past <c>Identity:Retention:TelegramUpdateRetention</c>.
/// </summary>
public sealed class IdentityTelegramUpdateEntity
{
    /// <summary>The bot's user name, lower case, without <c>@</c>; part of the key, so bots sharing a database never collide.</summary>
    public string BotUserName { get; set; } = string.Empty;

    /// <summary>Telegram's id of the update; part of the key.</summary>
    public long UpdateId { get; set; }

    /// <summary>When the update was recorded as handled (UTC).</summary>
    public DateTimeOffset HandledAt { get; set; }
}
