using WoD.Sdk.Beta.Be.Foundation.Errors;
using WoD.Sdk.Beta.Be.Identity.Core.Endpoints;

namespace WoD.Sdk.Beta.Be.Identity.Core.SignIn.Completion;

/// <summary>A completed sign-in: the session, the challenge, the required change or the refusal.</summary>
public sealed record SignInCompletionOutcome
{
    /// <summary>Gets what the completion ended in.</summary>
    public required SignInCompletionStatus Status { get; init; }

    /// <summary>Gets the session a cookie sign-in started; null for bearer, or without the sessions slice.</summary>
    public Guid? SessionId { get; init; }

    /// <summary>Gets the bearer pair a bearer sign-in issued.</summary>
    public AccessTokenDto? BearerTokens { get; init; }

    /// <summary>Gets the challenge of <see cref="SignInCompletionStatus.TwoFactorRequired"/>.</summary>
    public TwoFactorChallenge? Challenge { get; init; }

    /// <summary>Gets the required change of <see cref="SignInCompletionStatus.PasswordChangeRequired"/>.</summary>
    public PasswordChangeRequiredDto? PasswordChange { get; init; }

    /// <summary>Gets the refusal of <see cref="SignInCompletionStatus.Refused"/>.</summary>
    public AppError? Error { get; init; }

    /// <summary>Gets whether the person is signed in.</summary>
    public bool IsSessionStarted => Status == SignInCompletionStatus.SessionStarted;
}
