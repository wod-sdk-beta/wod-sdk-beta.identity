namespace WoD.Sdk.Beta.Be.Identity.Core.SignInLog;

/// <summary>Carries one sign-in attempt to the log; the service masks the subject and adds the request's address, user agent and trace.</summary>
public sealed record SignInAttempt
{
    /// <summary>The step attempted, one of <see cref="SignInMethodConstants"/>.</summary>
    public required string Method { get; init; }

    /// <summary>How it ended, one of <see cref="SignInResultConstants"/>.</summary>
    public required string Result { get; init; }

    /// <summary>Why it did not succeed, one of <see cref="SignInReasonConstants"/>; null on success.</summary>
    public string? Reason { get; init; }

    /// <summary>The account the attempt named, when one exists.</summary>
    public Guid? UserId { get; init; }

    /// <summary>The identifier as typed (user name, email or phone); stored masked, never in full.</summary>
    public string? Subject { get; init; }

    /// <summary>
    /// The masked network and user agent of the request the attempt came from, when that isn't the current one: a contact's denial
    /// reaches the instance through Telegram. Null takes the current request's.
    /// </summary>
    public (string? IpMasked, string? UserAgent)? Origin { get; init; }

    /// <summary>The OIDC client the attempt served; null when none named.</summary>
    public string? ClientId { get; init; }

    /// <summary>The trusted contact the attempt went through; null when the attempt went through no contact.</summary>
    public Guid? TrustedContactUserId { get; init; }
}
