namespace Identity.Tests.E2E;

/// <summary>
/// Telegram update ids for the updates the E2E tests post to the webhook. The webhook handles an update id once (ID1-13), so every
/// update a test posts takes the next id, as Telegram's ids only grow.
/// </summary>
internal static class TelegramUpdateIds
{
    private static int _last;

    /// <summary>The next unused update id.</summary>
    public static int Next() => Interlocked.Increment(ref _last);
}
