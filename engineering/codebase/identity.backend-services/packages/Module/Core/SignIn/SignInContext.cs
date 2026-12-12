namespace WoD.Sdk.Beta.Be.Identity.Core.SignIn;

/// <summary>Who a sign-in serves and through whom: recorded with each attempt and named in notices.</summary>
public sealed record SignInContext
{
    /// <summary>Gets the context naming no client and no contact.</summary>
    public static SignInContext None { get; } = new();

    /// <summary>Gets the OIDC client the sign-in serves, as the hosted pages name it (<c>?clientId=</c>); the log keeps 100 characters.</summary>
    public string? ClientId { get; init; }

    /// <summary>Gets the trusted contact whose code signs the person in; null for the person's own factor.</summary>
    public Guid? TrustedContactUserId { get; init; }
}
