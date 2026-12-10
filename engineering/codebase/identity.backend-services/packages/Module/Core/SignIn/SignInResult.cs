using System.Security.Claims;

namespace WoD.Sdk.Beta.Be.Identity.Core.SignIn;

/// <summary>Carries a sign-in attempt's status, and the principal or two-factor ticket it produced.</summary>
public sealed record SignInResult
{
    /// <summary>The outcome.</summary>
    public required SignInStatus Status { get; init; }

    /// <summary>The principal to issue as a cookie or token; set only when <see cref="Status"/> is <see cref="SignInStatus.Succeeded"/>.</summary>
    public ClaimsPrincipal? Principal { get; init; }

    /// <summary>The user id; set from <see cref="SignInStatus.NotAllowed"/> onwards, never for a failed or locked attempt.</summary>
    public string? UserId { get; init; }

    /// <summary>A short-lived ticket to present with the second factor; set for <see cref="SignInStatus.RequiresTwoFactor"/> when purpose tokens are registered.</summary>
    public string? TwoFactorTicket { get; init; }

    /// <summary>The method the second factor asks for first — <c>authenticator</c> or a delivered method such as <c>sms</c>; set for <see cref="SignInStatus.RequiresTwoFactor"/>.</summary>
    public string? TwoFactorMethod { get; init; }

    /// <summary>The ticket that opens the password-change routes and nothing else; set for <see cref="SignInStatus.PasswordChangeRequired"/>.</summary>
    public string? PasswordChangeTicket { get; init; }

    /// <summary>Whether the typed password matched its hash but breaks the current rules; set on a <see cref="SignInStatus.RequiresTwoFactor"/> result, so the sign-in finishes as <see cref="SignInStatus.PasswordChangeRequired"/> after the second factor.</summary>
    public bool IsPasswordChangeRequired { get; init; }

    /// <summary>
    /// The precondition a <see cref="SignInStatus.NotAllowed"/> result missed, as a sign-in log reason:
    /// <see cref="SignInLog.SignInReasonConstants.UnconfirmedEmail"/> or <see cref="SignInLog.SignInReasonConstants.UnconfirmedPhone"/>;
    /// null for every other status.
    /// </summary>
    public string? UnmetPrecondition { get; init; }

    /// <summary>The sign-in log row this attempt wrote; null without the sign-in log slice, or when the write failed.</summary>
    /// <remarks>A cookie sign-in passes it to <c>UserSessionService.StartAsync</c>, so the row names the session it started.</remarks>
    public long? SignInLogEntryId { get; init; }

    /// <summary>Whether the user is signed in.</summary>
    public bool IsSuccess => Status == SignInStatus.Succeeded;
}
