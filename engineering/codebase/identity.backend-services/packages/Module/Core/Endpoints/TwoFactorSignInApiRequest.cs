namespace WoD.Sdk.Beta.Be.Identity.Core.Endpoints;

/// <summary>Completes a sign-in whose first factor answered with a two-factor ticket, such as an emailed link.</summary>
public sealed record TwoFactorSignInApiRequest
{
    /// <summary>The <c>userId</c> from the 401 challenge.</summary>
    public required string UserId { get; init; }

    /// <summary>The <c>twoFactorTicket</c> from the 401 challenge.</summary>
    public required string Ticket { get; init; }

    /// <summary>The second-factor code; without it and a recovery code, the challenge repeats and sends a delivered code.</summary>
    public string? TwoFactorCode { get; init; }

    /// <summary>The method, such as <c>sms</c>; null takes the preferred method.</summary>
    public string? TwoFactorMethod { get; init; }

    /// <summary>A recovery code, instead of a second-factor code.</summary>
    public string? RecoveryCode { get; init; }

    /// <summary>
    /// Whether the person asked to stay signed in ("Keep me signed in"): a fixed session then takes
    /// <c>Identity:Sessions:ExtendedLifetime</c> and a cookie that outlives the browser; ignored while sessions slide or no
    /// extended lifetime is set (<c>sign-in-options</c>' <c>isPersistenceOffered</c>).
    /// </summary>
    public bool IsPersistent { get; init; }
}
