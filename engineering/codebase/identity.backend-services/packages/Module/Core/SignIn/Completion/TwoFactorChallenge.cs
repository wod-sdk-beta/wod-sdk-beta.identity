namespace WoD.Sdk.Beta.Be.Identity.Core.SignIn.Completion;

/// <summary>The second factor a sign-in waits for.</summary>
public sealed record TwoFactorChallenge
{
    /// <summary>Gets the person's id, which the second-factor route takes with the ticket.</summary>
    public required string UserId { get; init; }

    /// <summary>Gets the ticket the second-factor route takes with the code.</summary>
    public required string Ticket { get; init; }

    /// <summary>Gets the method the client is asked for first.</summary>
    public required string Method { get; init; }

    /// <summary>Gets the account's methods; null without the methods slice.</summary>
    public IReadOnlyList<string>? Methods { get; init; }

    /// <summary>Gets whether a code went out; null when none was asked for.</summary>
    public bool? IsCodeSent { get; init; }

    /// <summary>Gets when the sent code stops verifying; null when none went out.</summary>
    public DateTimeOffset? CodeExpiresAt { get; init; }
}
