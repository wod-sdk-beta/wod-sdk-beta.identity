using WoD.Sdk.Beta.Be.Foundation.Errors;

namespace WoD.Sdk.Beta.Be.Identity.Core.SignIn;

/// <summary>The proofs the account routes ask before a sensitive change, judged by <see cref="ReauthenticationService"/>; each refusal throws.</summary>
internal static class ReauthenticationProofs
{
    /// <summary>With two-factor on, asks for a current authenticator code or a recovery code, judged against the lockout; with it off, asks for nothing.</summary>
    /// <param name="reauthentication">The re-authentication service.</param>
    /// <param name="user">The person proving who they are.</param>
    /// <param name="code">The authenticator code.</param>
    /// <param name="recoveryCode">A recovery code, which this spends.</param>
    /// <param name="cancellationToken">The request's cancellation token.</param>
    public static async Task RequireSecondFactorAsync(ReauthenticationService reauthentication, IdentityUserEntity user, string? code, string? recoveryCode, CancellationToken cancellationToken)
    {
        if (!user.IsTwoFactorEnabled)
            return;

        if (string.IsNullOrWhiteSpace(code) && string.IsNullOrWhiteSpace(recoveryCode))
            throw ReauthenticationRequired().ToException();

        switch (await reauthentication.CheckSecondFactorAsync(user, code, recoveryCode, cancellationToken))
        {
            case ReauthenticationStatus.Succeeded:
                return;
            case ReauthenticationStatus.LockedOut:
                throw LockedOut().ToException();
            default:
                throw IdentityErrors.Of(AppErrorType.Forbidden, "The code is invalid or already used.", string.IsNullOrWhiteSpace(code) ? IdentityErrorCodeConstants.InvalidRecoveryCode : IdentityErrorCodeConstants.InvalidAuthenticatorCode).ToException();
        }
    }

    /// <summary>Turning two-factor on asks for the current password, or for a passwordless account a session signed in moments ago, judged against the lockout.</summary>
    /// <param name="reauthentication">The re-authentication service.</param>
    /// <param name="user">The person turning two-factor on.</param>
    /// <param name="password">The current password.</param>
    /// <param name="sessionId">The cookie session making the request, if any.</param>
    /// <param name="cancellationToken">The request's cancellation token.</param>
    public static async Task RequireEnrollmentAsync(ReauthenticationService reauthentication, IdentityUserEntity user, string? password, Guid? sessionId, CancellationToken cancellationToken)
    {
        switch (await reauthentication.CheckEnrollmentAsync(user, password, sessionId, cancellationToken))
        {
            case ReauthenticationStatus.Succeeded:
                return;
            case ReauthenticationStatus.LockedOut:
                throw LockedOut().ToException();
            default:
                throw user.PasswordHash is null
                    ? ReauthenticationRequired().ToException()
                    : IdentityErrors.Of(AppErrorType.Forbidden, "Confirm with the account's password to turn two-factor on.", IdentityErrorCodeConstants.PasswordMismatch).ToException();
        }
    }

    /// <summary>The refusal of a locked-out account (<c>429</c>).</summary>
    public static AppError LockedOut()
        => IdentityErrors.Of(AppErrorType.TooManyRequests, "The account is temporarily locked out.", IdentityErrorCodeConstants.LockedOut);

    /// <summary>The refusal of a sensitive change with no fresh proof behind it (<c>403</c>).</summary>
    public static AppError ReauthenticationRequired()
        => IdentityErrors.Of(AppErrorType.Forbidden, "Confirm it is you, with a two-factor code or by signing in again, to continue.", IdentityErrorCodeConstants.ReauthenticationRequired);
}
