namespace WoD.Sdk.Beta.Be.Identity.Core.SignIn.Completion;

/// <summary>What a completion ended in.</summary>
public enum SignInCompletionStatus
{
    /// <summary>The person is signed in: a session started, or a bearer pair was issued.</summary>
    SessionStarted = 0,

    /// <summary>A second factor must finish the sign-in; the outcome carries the challenge.</summary>
    TwoFactorRequired = 1,

    /// <summary>The password breaks the current rules; the outcome carries the way to change it, and no session started.</summary>
    PasswordChangeRequired = 2,

    /// <summary>The sign-in is refused; the outcome carries the coded error.</summary>
    Refused = 3,
}
