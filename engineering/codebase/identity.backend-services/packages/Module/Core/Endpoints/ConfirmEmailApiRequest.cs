namespace WoD.Sdk.Beta.Be.Identity.Core.Endpoints;

/// <summary>Confirms an email with the emailed token, which rides the body so no service or proxy log records it.</summary>
public sealed record ConfirmEmailApiRequest
{
    /// <summary>The account's id, from the link.</summary>
    public required string UserId { get; init; }

    /// <summary>The token from the confirmation email.</summary>
    public required string Token { get; init; }
}
