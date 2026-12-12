using WoD.Sdk.Beta.Be.Identity.Core.Lockout;
using WoD.Sdk.Beta.Be.Identity.Core.Passwords;
using WoD.Sdk.Beta.Be.Identity.Core.Sessions;
using WoD.Sdk.Beta.Be.Identity.Core.SignInLog;
using WoD.Sdk.Beta.Be.Identity.Core.TwoFactor;

namespace WoD.Sdk.Beta.Be.Identity.Core.SignIn;

/// <summary>The outcome of a re-authentication.</summary>
public enum ReauthenticationStatus
{
    /// <summary>The proof verified.</summary>
    Succeeded,

    /// <summary>The proof was missing or wrong; the attempt counted against the lockout.</summary>
    Failed,

    /// <summary>The account is locked out, or this attempt started the lockout.</summary>
    LockedOut,
}

/// <summary>
/// Asks a signed-in person to prove who they are again before a sensitive action, down one path: a password or a
/// second-factor code, judged against the same lockout as a sign-in and recorded in the sign-in log. A session signed in
/// moments ago stands in for a proof (<see cref="IsFreshSessionAsync"/>).
/// </summary>
/// <remarks>
/// - a wrong proof counts as a failed attempt, so a stolen session cannot guess the password or a code without limit
/// - a locked-out account is refused before the proof is read, and a right proof resets the failed attempts
/// - the second factor is the authenticator code or a recovery code, which this spends
/// </remarks>
/// <param name="passwords">The password slice; null leaves password proofs failing.</param>
/// <param name="twoFactor">The two-factor slice; null leaves code proofs failing.</param>
/// <param name="lockout">The lockout slice; null counts nothing.</param>
/// <param name="signInLog">The sign-in log; null records nothing.</param>
/// <param name="sessions">The sessions slice; null leaves no session fresh.</param>
/// <param name="time">The clock a session's age is read against.</param>
/// <param name="methods">The delivered-code methods; null leaves enabling one failing.</param>
public sealed class ReauthenticationService(
    UserPasswordService? passwords = null,
    UserTwoFactorService? twoFactor = null,
    UserLockoutService? lockout = null,
    SignInLogService? signInLog = null,
    UserSessionService? sessions = null,
    TimeProvider? time = null,
    UserTwoFactorMethodService? methods = null)
{
    /// <summary>How long after its start a session counts as freshly signed in.</summary>
    public static readonly TimeSpan FreshSessionWindow = TimeSpan.FromMinutes(10);

    /// <summary>Check the account's current password.</summary>
    /// <param name="user">The person.</param>
    /// <param name="password">The password they typed.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task<ReauthenticationStatus> CheckPasswordAsync(IdentityUserEntity user, string? password, CancellationToken cancellationToken = default)
        => JudgeAsync(
            user,
            SignInMethodConstants.Password,
            async () => !string.IsNullOrEmpty(password) && passwords is not null && user.PasswordHash is not null && await passwords.CheckPasswordAsync(user, password, cancellationToken),
            SignInReasonConstants.WrongPassword,
            cancellationToken);

    /// <summary>Check a current authenticator code, or else a recovery code, which is spent.</summary>
    /// <param name="user">The person.</param>
    /// <param name="code">An authenticator code.</param>
    /// <param name="recoveryCode">A recovery code, used when no authenticator code is given.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task<ReauthenticationStatus> CheckSecondFactorAsync(IdentityUserEntity user, string? code, string? recoveryCode, CancellationToken cancellationToken = default)
    {
        var isRecovery = string.IsNullOrWhiteSpace(code) && !string.IsNullOrWhiteSpace(recoveryCode);
        return JudgeAsync(
            user,
            isRecovery ? SignInMethodConstants.RecoveryCode : SignInMethodConstants.SecondFactor(TwoFactorMethodNameConstants.Authenticator),
            async () => twoFactor is not null && (isRecovery
                ? (await twoFactor.RedeemRecoveryCodeAsync(user, recoveryCode!, cancellationToken)).IsSuccess
                : !string.IsNullOrWhiteSpace(code) && await twoFactor.VerifyAuthenticatorCodeAsync(user, code, cancellationToken)),
            SignInReasonConstants.WrongCode,
            cancellationToken);
    }

    /// <summary>
    /// Check the proof that turns two-factor on while it is off, so a session alone cannot enrol an authenticator: the
    /// current password, which a wrong try counts against the lockout, or, for an account without one, a session signed in
    /// within <see cref="FreshSessionWindow"/>.
    /// </summary>
    /// <param name="user">The person.</param>
    /// <param name="password">The password they typed; ignored for an account without one.</param>
    /// <param name="sessionId">The session; null for a request that has none, such as a bearer token.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<ReauthenticationStatus> CheckEnrollmentAsync(IdentityUserEntity user, string? password, Guid? sessionId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (user.PasswordHash is not null)
            return await CheckPasswordAsync(user, password, cancellationToken);

        return lockout?.IsLockedOut(user) == true ? ReauthenticationStatus.LockedOut
            : await IsFreshSessionAsync(user.Id, sessionId, cancellationToken) ? ReauthenticationStatus.Succeeded
            : ReauthenticationStatus.Failed;
    }

    /// <summary>
    /// Enable two-factor, for an account that already has it on, with a code from the pending authenticator key
    /// (<see cref="UserTwoFactorService.EnableAsync"/>) or, for a named <paramref name="method"/>, the code that method
    /// delivered (<see cref="UserTwoFactorMethodService.EnableAsync"/>), judged like any second-factor proof: a wrong code counts against the lockout.
    /// </summary>
    /// <param name="user">The person.</param>
    /// <param name="code">The code.</param>
    /// <param name="method">A method name, <see cref="TwoFactorMethodNameConstants.Authenticator"/> included; null enables the authenticator through its pending key alone.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The judgement, and the enable result when the code was checked.</returns>
    public async Task<(ReauthenticationStatus Status, IdentityResult Result)> EnableTwoFactorAsync(IdentityUserEntity user, string? code, string? method = null, CancellationToken cancellationToken = default)
    {
        var result = IdentityUserExtensions.Failure(IdentityErrorCodeConstants.InvalidAuthenticatorCode, "The authenticator code is invalid.");
        var status = await JudgeAsync(
            user,
            SignInMethodConstants.SecondFactor(method ?? TwoFactorMethodNameConstants.Authenticator),
            async () =>
            {
                if (method is null ? twoFactor is null : methods is null)
                    return false;

                result = method is null
                    ? await twoFactor!.EnableAsync(user, code ?? string.Empty, cancellationToken)
                    : await methods!.EnableAsync(user, method, code ?? string.Empty, cancellationToken);
                return result.IsSuccess;
            },
            SignInReasonConstants.WrongCode,
            cancellationToken);
        return (status, result);
    }

    /// <summary>Whether the session started within <see cref="FreshSessionWindow"/>.</summary>
    /// <param name="userId">The person.</param>
    /// <param name="sessionId">The session; null for a request that has none, such as a bearer token.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<bool> IsFreshSessionAsync(Guid userId, Guid? sessionId, CancellationToken cancellationToken = default)
        => sessions is not null
            && sessionId is { } id
            && await sessions.FindLiveAsync(id, userId, cancellationToken) is { } session
            && (time ?? TimeProvider.System).GetUtcNow() - session.CreatedAt <= FreshSessionWindow;

    private async Task<ReauthenticationStatus> JudgeAsync(IdentityUserEntity user, string method, Func<Task<bool>> verify, string wrongReason, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (lockout?.IsLockedOut(user) == true)
            return await RecordAsync(ReauthenticationStatus.LockedOut, method, user, SignInReasonConstants.LockedOut, cancellationToken);

        if (await verify())
        {
            if (lockout is not null)
                await lockout.ResetFailedAttemptsAsync(user, cancellationToken);

            return await RecordAsync(ReauthenticationStatus.Succeeded, method, user, null, cancellationToken);
        }

        return lockout is not null && await lockout.RecordFailedAttemptAsync(user, cancellationToken)
            ? await RecordAsync(ReauthenticationStatus.LockedOut, method, user, SignInReasonConstants.LockoutStarted, cancellationToken)
            : await RecordAsync(ReauthenticationStatus.Failed, method, user, wrongReason, cancellationToken);
    }

    private async Task<ReauthenticationStatus> RecordAsync(ReauthenticationStatus status, string method, IdentityUserEntity user, string? reason, CancellationToken cancellationToken)
    {
        if (signInLog is not null)
        {
            await signInLog.RecordAsync(
                new SignInAttempt
                {
                    Method = method,
                    Result = status switch
                    {
                        ReauthenticationStatus.Succeeded => SignInResultConstants.Succeeded,
                        ReauthenticationStatus.LockedOut => SignInResultConstants.LockedOut,
                        _ => SignInResultConstants.Failed,
                    },
                    Reason = reason,
                    UserId = user.Id,
                },
                cancellationToken);
        }

        return status;
    }
}
