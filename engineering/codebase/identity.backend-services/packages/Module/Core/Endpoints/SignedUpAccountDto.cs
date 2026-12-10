namespace WoD.Sdk.Beta.Be.Identity.Core.Endpoints;

/// <summary>The account a sign-up created.</summary>
public sealed record SignedUpAccountDto
{
    /// <summary>The new user id.</summary>
    public required string UserId { get; init; }

    /// <summary>Whether a confirmation email was sent.</summary>
    public bool IsConfirmationSent { get; init; }
}
