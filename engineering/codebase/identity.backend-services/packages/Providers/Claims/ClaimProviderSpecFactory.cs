using System.Security.Claims;

namespace WoD.Sdk.Beta.Be.Identity.Claims;

/// <summary>Creates built-in <see cref="ClaimProviderSpec"/> values keyed by authentication scheme.</summary>
/// <remarks><see cref="ClaimTypes.Name"/> is a handle for GitHub but a display name for Google, Microsoft and Apple, so it feeds a different canonical field per provider.</remarks>
public static class ClaimProviderSpecFactory
{
    // Prefer mapped claim URIs and retain short OIDC names as fallbacks.
    private const string OidcSub = "sub";
    private const string OidcEmail = "email";
    private const string OidcName = "name";
    private const string OidcPreferredUsername = "preferred_username";
    private const string OidcPicture = "picture";

    // Provider URN claim types emitted by the AspNet.Security.OAuth.* libraries.
    private const string GitHubName = "urn:github:name";
    private const string GooglePicture = "urn:google:picture";
    private const string MicrosoftObjectId = "http://schemas.microsoft.com/identity/claims/objectidentifier";
    private const string MicrosoftMail = "mail";

    /// <summary>Fresh, mutable scheme → spec map (case-insensitive keys) seeded with every built-in spec.</summary>
    public static Dictionary<string, ClaimProviderSpec> CreateDefault()
    {
        var map = new Dictionary<string, ClaimProviderSpec>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in BuiltIn())
        {
            map[p.Scheme] = p;
        }

        return map;
    }

    /// <summary>Enumerates every built-in provider spec, one per supported scheme.</summary>
    public static IEnumerable<ClaimProviderSpec> BuiltIn()
    {
        // GitHub — ClaimTypes.Name is the login handle; display lives in urn:github:name; avatar is synthesized from the id.
        yield return new ClaimProviderSpec
        {
            Scheme = "GitHub",
            UserIdClaims = [ClaimTypes.NameIdentifier, OidcSub],
            EmailClaims = [ClaimTypes.Email, OidcEmail],
            DisplayNameClaims = [GitHubName],
            UsernameClaims = [ClaimTypes.Name],
            AvatarClaims = [],
            AvatarSynthesizer = static ctx =>
                ctx.UserId is { Length: > 0 } id ? $"https://avatars.githubusercontent.com/u/{id}" : null,
        };

        // Google — OIDC; ClaimTypes.Name is the display name; no username; picture optional.
        yield return new ClaimProviderSpec
        {
            Scheme = "Google",
            UserIdClaims = [ClaimTypes.NameIdentifier, OidcSub],
            EmailClaims = [ClaimTypes.Email, OidcEmail],
            DisplayNameClaims = [ClaimTypes.Name, OidcName],
            UsernameClaims = [],
            AvatarClaims = [GooglePicture, OidcPicture],
        };

        // Microsoft — id prefers the AAD object id (oid) when present; preferred_username doubles as username + email fallback.
        yield return new ClaimProviderSpec
        {
            Scheme = "Microsoft",
            UserIdClaims = [MicrosoftObjectId, ClaimTypes.NameIdentifier, OidcSub],
            EmailClaims = [ClaimTypes.Email, MicrosoftMail, OidcEmail, OidcPreferredUsername],
            DisplayNameClaims = [ClaimTypes.Name, OidcName],
            UsernameClaims = [OidcPreferredUsername],
            AvatarClaims = [],
        };

        // Apple — OIDC; name only on first-consent, so display is best-effort; no username/avatar.
        yield return new ClaimProviderSpec
        {
            Scheme = "Apple",
            UserIdClaims = [ClaimTypes.NameIdentifier, OidcSub],
            EmailClaims = [ClaimTypes.Email, OidcEmail],
            DisplayNameClaims = [ClaimTypes.Name, OidcName],
            UsernameClaims = [],
            AvatarClaims = [],
        };
    }
}
