using Microsoft.AspNetCore.Http;

namespace WoD.Sdk.Beta.Be.Identity.Core.SignIn.Completion;

/// <summary>The succeeded sign-in a handler sees.</summary>
public sealed record SignInCompletedContext
{
    /// <summary>Gets the request that signs in.</summary>
    public required HttpContext Http { get; init; }

    /// <summary>Gets the person who signed in.</summary>
    public required IdentityUserEntity User { get; init; }

    /// <summary>Gets how the client keeps the session.</summary>
    public required SessionMode Mode { get; init; }

    /// <summary>Gets who the sign-in serves and through whom.</summary>
    public required SignInContext SignIn { get; init; }
}
