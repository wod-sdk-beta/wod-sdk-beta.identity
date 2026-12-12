namespace WoD.Sdk.Beta.Be.Identity.Core.Endpoints;

/// <summary>Confirms deleting the signed-in account.</summary>
public sealed record DeleteAccountApiRequest
{
    /// <summary>The account's password; required when the account has one.</summary>
    public string? Password { get; init; }

    /// <summary>A current authenticator code; with no password and an old session, proves it is the owner.</summary>
    public string? Code { get; init; }

    /// <summary>One unused recovery code, used when no <see cref="Code"/> is given.</summary>
    public string? RecoveryCode { get; init; }
}
