namespace WoD.Sdk.Beta.Be.Identity.Core.Endpoints;

/// <summary>Proves it is the account's owner who changes the second factor: a current authenticator code, or a recovery code.</summary>
public sealed record TwoFactorProofApiRequest
{
    /// <summary>A current authenticator code.</summary>
    public string? Code { get; init; }

    /// <summary>One unused recovery code, used when no <see cref="Code"/> is given.</summary>
    public string? RecoveryCode { get; init; }
}
