namespace WoD.Sdk.Beta.Be.Identity.Core.Endpoints;

/// <summary>Turns two-factor on, through <c>manage/2fa/enable</c> or <c>manage/2fa/methods/{method}/enable</c>: the method's code, and, while it is off, proof that it is the owner who turns it on.</summary>
public sealed record EnableTwoFactorApiRequest
{
    /// <summary>A current code from the authenticator that holds the pending key, or the code the delivered method sent.</summary>
    public required string Code { get; init; }

    /// <summary>The account's current password; asked while two-factor is off. A passwordless account sends none and needs a session signed in moments ago.</summary>
    public string? Password { get; init; }
}
