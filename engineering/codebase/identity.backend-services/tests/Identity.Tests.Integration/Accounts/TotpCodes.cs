using OtpNet;

namespace WoD.Sdk.Beta.Be.Identity.Tests.Accounts;

/// <summary>
/// Authenticator codes for a chosen time step. The server verifies a window of one step each way and refuses a step at or
/// before the last one it accepted, so a test that enables and then signs in needs two codes on two steps: <c>At(key, 0)</c>,
/// then <c>At(key, 1)</c>. Both stay verifiable when a step ends before the server reads the code; a code for a step
/// before the current one does not, which is why <see cref="At(byte[], int)"/> never makes one.
/// </summary>
internal static class TotpCodes
{
    private const int StepSeconds = 30;

    /// <summary>The code for the current step (<paramref name="steps"/> 0) or the next one (1).</summary>
    /// <param name="key">The raw key.</param>
    /// <param name="steps">0 or 1; a past step leaves the window at a step boundary, a later one is not in it yet.</param>
    public static string At(byte[] key, int steps) => At(key, steps, DateTime.UtcNow);

    /// <summary>The code for the step <paramref name="steps"/> after the one holding <paramref name="now"/>.</summary>
    /// <param name="key">The raw key.</param>
    /// <param name="steps">0 or 1.</param>
    /// <param name="now">The moment the code is made.</param>
    public static string At(byte[] key, int steps, DateTime now)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(steps);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(steps, 1);
        return new Totp(key).ComputeTotp(now.AddSeconds(StepSeconds * steps));
    }

    /// <summary>The code of the step before the current one, for a test that expects it to be refused: it may fall out of the window, so it never proves a success.</summary>
    /// <param name="key">The raw key.</param>
    public static string Earlier(byte[] key) => new Totp(key).ComputeTotp(DateTime.UtcNow.AddSeconds(-StepSeconds));
}
