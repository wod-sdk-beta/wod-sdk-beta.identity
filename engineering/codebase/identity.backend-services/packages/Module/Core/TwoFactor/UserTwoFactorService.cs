using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using OtpNet;
using WoD.Sdk.Beta.Be.Identity.Core.Sessions;
using WoD.Sdk.Beta.Be.Identity.Core.Tokens;
using WoD.Sdk.Beta.Be.Identity.Mfa.Totp;

namespace WoD.Sdk.Beta.Be.Identity.Core.TwoFactor;

/// <summary>
/// Provides the two-factor slice: an authenticator (TOTP) key per user, enable/disable with a verified code, and
/// single-use recovery codes stored as SHA-256 digests. Key and codes live in the stored-token table under the
/// ASP.NET Identity provider name, so migrated keys keep working. A new key waits as a pending key until a code from it
/// verifies, so a reset never cuts off the live authenticator; an accepted code's time step is stored and never accepted
/// again, and a recovery code is spent by one atomic write, so neither can be used twice.
/// </summary>
/// <param name="repository">The core user store.</param>
/// <param name="tokens">The stored-token repository.</param>
/// <param name="totp">Computes and verifies authenticator codes.</param>
/// <param name="options">Authenticator label and recovery-code count.</param>
/// <param name="sessions">The sessions slice, which a rotated stamp ends at once; null without it.</param>
/// <param name="time">The clock a pending key's expiry is read against; null takes the system clock.</param>
public sealed class UserTwoFactorService(
    IUserRepository repository,
    IUserTokenRepository tokens,
    ITotpService totp,
    TwoFactorOptions options,
    UserSessionService? sessions = null,
    TimeProvider? time = null)
{
    /// <summary>How long a pending authenticator key waits for its first code before <see cref="EnableAsync"/> refuses it.</summary>
    public static readonly TimeSpan PendingKeyLifetime = TimeSpan.FromMinutes(15);

    /// <summary>The provider name ASP.NET Identity stores its own tokens under.</summary>
    public const string TokenProvider = "[AspNetUserStore]";

    private const string AuthenticatorKeyName = "AuthenticatorKey";
    private const string PendingAuthenticatorKeyName = "PendingAuthenticatorKey";
    private const string LastStepName = "AuthenticatorLastStep";
    private const string RecoveryCodesName = "RecoveryCodes";
    private const int SpendAttempts = 3;

    /// <summary>The stored-token name of the user's preferred two-factor method.</summary>
    internal const string PreferredMethodName = "TwoFactorMethod";

    /// <summary>Generate a new authenticator key and keep it pending for <see cref="PendingKeyLifetime"/>; the live key, if any, keeps working until <see cref="EnableAsync"/> verifies a code from the new one.</summary>
    /// <param name="user">The user.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The base32 key to show or encode as a QR code.</returns>
    public async Task<string> ResetAuthenticatorKeyAsync(IdentityUserEntity user, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        var key = totp.ToBase32(totp.GenerateSecret());
        var expiresAt = (time ?? TimeProvider.System).GetUtcNow().Add(PendingKeyLifetime).ToUnixTimeSeconds();
        await tokens.SetAsync(user.Id, TokenProvider, PendingAuthenticatorKeyName, $"{key}|{expiresAt.ToString(CultureInfo.InvariantCulture)}", cancellationToken);
        return key;
    }

    /// <summary>The stored base32 authenticator key, or null before the first reset.</summary>
    /// <param name="user">The user.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task<string?> GetAuthenticatorKeyAsync(IdentityUserEntity user, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        return tokens.GetAsync(user.Id, TokenProvider, AuthenticatorKeyName, cancellationToken);
    }

    /// <summary>The <c>otpauth://</c> URI for <paramref name="key"/>, or for the stored key when null; null when neither exists.</summary>
    /// <param name="user">The user.</param>
    /// <param name="key">The base32 key to encode, such as the one <see cref="ResetAuthenticatorKeyAsync"/> returned; null takes the live key.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<Uri?> GetAuthenticatorUriAsync(IdentityUserEntity user, string? key = null, CancellationToken cancellationToken = default)
    {
        key ??= await GetAuthenticatorKeyAsync(user, cancellationToken);
        return key is null
            ? null
            : totp.BuildOtpAuthUri(options.Issuer, user.Email ?? user.UserName ?? string.Empty, Base32Encoding.ToBytes(key));
    }

    /// <summary>Whether <paramref name="code"/> verifies against the live authenticator key; an accepted code's time step, and any step before it, never verifies again.</summary>
    /// <param name="user">The user.</param>
    /// <param name="code">The code from the authenticator app.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<bool> VerifyAuthenticatorCodeAsync(IdentityUserEntity user, string code, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        var key = await GetAuthenticatorKeyAsync(user, cancellationToken);
        if (key is null || string.IsNullOrWhiteSpace(code) || !TryMatch(key, code, out var step))
            return false;

        return await AcceptStepAsync(user, step, cancellationToken);
    }

    /// <summary>
    /// Enable two-factor once <paramref name="code"/> proves the authenticator holds the pending key (or, with none pending,
    /// the live one); the pending key becomes the live key, and the stamp rotates. A pending key older than
    /// <see cref="PendingKeyLifetime"/> is gone: it is dropped and no code from it is accepted.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <param name="code">A current authenticator code.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<IdentityResult> EnableAsync(IdentityUserEntity user, string code, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        var pending = await ReadPendingKeyAsync(user, cancellationToken);
        if (pending is null && await GetAuthenticatorKeyAsync(user, cancellationToken) is null)
            return IdentityUserExtensions.Failure(IdentityErrorCodeConstants.AuthenticatorNotConfigured, "Set up an authenticator before enabling two-factor.");

        if (pending is null)
        {
            if (!await VerifyAuthenticatorCodeAsync(user, code, cancellationToken))
                return IdentityUserExtensions.Failure(IdentityErrorCodeConstants.InvalidAuthenticatorCode, "The authenticator code is invalid.");
        }
        else
        {
            if (string.IsNullOrWhiteSpace(code) || !TryMatch(pending, code, out var step))
                return IdentityUserExtensions.Failure(IdentityErrorCodeConstants.InvalidAuthenticatorCode, "The authenticator code is invalid.");

            // The code that proved the new key must not sign in again: its step counts as spent for the key that goes live.
            await tokens.SetAsync(user.Id, TokenProvider, AuthenticatorKeyName, pending, cancellationToken);
            await tokens.RemoveAsync(user.Id, TokenProvider, PendingAuthenticatorKeyName, cancellationToken);
            await tokens.SetAsync(user.Id, TokenProvider, LastStepName, Math.Max(step, await LastStepAsync(user, cancellationToken) ?? 0).ToString(CultureInfo.InvariantCulture), cancellationToken);
        }

        user.IsTwoFactorEnabled = true;
        await repository.RotateSecurityStampAsync(user, sessions, cancellationToken);
        return IdentityResult.Success;
    }

    /// <summary>Disable two-factor and forget the keys, the recovery codes and the preferred method; rotates the stamp.</summary>
    /// <param name="user">The user.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<IdentityResult> DisableAsync(IdentityUserEntity user, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        await tokens.RemoveAsync(user.Id, TokenProvider, AuthenticatorKeyName, cancellationToken);
        await tokens.RemoveAsync(user.Id, TokenProvider, PendingAuthenticatorKeyName, cancellationToken);
        await tokens.RemoveAsync(user.Id, TokenProvider, LastStepName, cancellationToken);
        await tokens.RemoveAsync(user.Id, TokenProvider, RecoveryCodesName, cancellationToken);
        await tokens.RemoveAsync(user.Id, TokenProvider, PreferredMethodName, cancellationToken);
        user.IsTwoFactorEnabled = false;
        await repository.RotateSecurityStampAsync(user, sessions, cancellationToken);
        return IdentityResult.Success;
    }

    /// <summary>Replace the recovery codes; the plain codes are returned once and only their digests are stored.</summary>
    /// <param name="user">The user.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<IReadOnlyList<string>> GenerateRecoveryCodesAsync(IdentityUserEntity user, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        var codes = Enumerable.Range(0, options.RecoveryCodeCount).Select(_ => NewRecoveryCode()).ToList();
        await tokens.SetAsync(user.Id, TokenProvider, RecoveryCodesName, string.Join(';', codes.Select(Digest)), cancellationToken);
        return codes;
    }

    /// <summary>Consume one recovery code; of two concurrent requests with the same code, one wins.</summary>
    /// <param name="user">The user.</param>
    /// <param name="code">The code, with or without its dash, in any case.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<IdentityResult> RedeemRecoveryCodeAsync(IdentityUserEntity user, string code, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        var digest = string.IsNullOrWhiteSpace(code) ? null : Digest(code);
        for (var attempt = 0; digest is not null && attempt < SpendAttempts; attempt++)
        {
            var stored = await tokens.GetAsync(user.Id, TokenProvider, RecoveryCodesName, cancellationToken);
            var digests = Split(stored);
            if (stored is null || !digests.Remove(digest))
                break;

            // The write holds only while the stored set is the one just read; a concurrent spend makes it lose, and the read runs again.
            if (await tokens.TryReplaceAsync(user.Id, TokenProvider, RecoveryCodesName, stored, string.Join(';', digests), cancellationToken))
                return IdentityResult.Success;
        }

        return IdentityUserExtensions.Failure(IdentityErrorCodeConstants.InvalidRecoveryCode, "The recovery code is invalid or already used.");
    }

    /// <summary>How many recovery codes remain unused.</summary>
    /// <param name="user">The user.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<int> CountRecoveryCodesAsync(IdentityUserEntity user, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        return (await ReadDigestsAsync(user, cancellationToken)).Count;
    }

    /// <summary>The pending key, or null when none waits; a key past its expiry (or stored without one) is removed and read as none.</summary>
    private async Task<string?> ReadPendingKeyAsync(IdentityUserEntity user, CancellationToken cancellationToken)
    {
        var stored = await tokens.GetAsync(user.Id, TokenProvider, PendingAuthenticatorKeyName, cancellationToken);
        if (stored is null)
            return null;

        var parts = stored.Split('|');
        if (parts.Length == 2 && long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var expiresAt) && (time ?? TimeProvider.System).GetUtcNow().ToUnixTimeSeconds() < expiresAt)
            return parts[0];

        await tokens.RemoveAsync(user.Id, TokenProvider, PendingAuthenticatorKeyName, cancellationToken);
        return null;
    }

    private async Task<List<string>> ReadDigestsAsync(IdentityUserEntity user, CancellationToken cancellationToken)
    {
        return Split(await tokens.GetAsync(user.Id, TokenProvider, RecoveryCodesName, cancellationToken));
    }

    private static List<string> Split(string? stored)
        => string.IsNullOrEmpty(stored) ? [] : [.. stored.Split(';', StringSplitOptions.RemoveEmptyEntries)];

    private bool TryMatch(string key, string code, out long step)
        => totp.TryVerifyCode(Base32Encoding.ToBytes(key), code.Replace(" ", string.Empty, StringComparison.Ordinal), out step);

    private async Task<long?> LastStepAsync(IdentityUserEntity user, CancellationToken cancellationToken)
        => long.TryParse(await tokens.GetAsync(user.Id, TokenProvider, LastStepName, cancellationToken), NumberStyles.None, CultureInfo.InvariantCulture, out var last) ? last : null;

    // RFC 6238 section 5.2: a step at or before the last accepted one is a replay; the conditional write settles two requests racing for the same step.
    private async Task<bool> AcceptStepAsync(IdentityUserEntity user, long step, CancellationToken cancellationToken)
    {
        var stored = await tokens.GetAsync(user.Id, TokenProvider, LastStepName, cancellationToken);
        if (long.TryParse(stored, NumberStyles.None, CultureInfo.InvariantCulture, out var last) && step <= last)
            return false;

        return await tokens.TryReplaceAsync(user.Id, TokenProvider, LastStepName, stored, step.ToString(CultureInfo.InvariantCulture), cancellationToken);
    }

    private static string NewRecoveryCode()
    {
        var code = RandomNumberGenerator.GetString("ABCDEFGHJKLMNPQRSTUVWXYZ23456789", 10);
        return $"{code[..5]}-{code[5..]}";
    }

    private static string Digest(string code)
    {
        var canonical = code.Replace("-", string.Empty, StringComparison.Ordinal).Trim().ToUpperInvariant();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }
}
