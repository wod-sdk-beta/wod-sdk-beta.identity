using WoD.Sdk.Beta.Be.Foundation.Errors;

namespace WoD.Sdk.Beta.Be.Identity.Core.SignIn.Completion;

/// <summary>A judged sign-in to finish.</summary>
public sealed record SignInCompletionRequest
{
    /// <summary>Gets the result the entry's first or second factor produced.</summary>
    public required SignInResult Result { get; init; }

    /// <summary>Gets how the client keeps the session.</summary>
    public required SessionMode Mode { get; init; }

    /// <summary>Gets whether the person asked to stay signed in.</summary>
    public bool IsPersistent { get; init; }

    /// <summary>Gets who the sign-in serves and through whom.</summary>
    public SignInContext Context { get; init; } = SignInContext.None;

    /// <summary>Gets the person when the entry holds them; null loads the result's <c>UserId</c>.</summary>
    public IdentityUserEntity? User { get; init; }

    /// <summary>Gets the second-factor method the client named; it also asks for that method's code to be sent.</summary>
    public string? ChosenTwoFactorMethod { get; init; }

    /// <summary>Gets the refusal of a failed result; null answers <c>401 SignInFailed</c>.</summary>
    public AppError? FailedError { get; init; }
}
