namespace WoD.Sdk.Beta.Be.Identity.Core;

/// <summary>The one rule for the audience a service route names.</summary>
public static class ServiceAudienceRule
{
    /// <summary>Tells whether <paramref name="audience"/> is an absolute HTTPS resource URI: no user info, query or fragment.</summary>
    /// <param name="audience">The configured audience.</param>
    public static bool IsResourceUri(Uri? audience)
        => audience is { IsAbsoluteUri: true } && audience.Scheme == Uri.UriSchemeHttps && string.IsNullOrEmpty(audience.UserInfo)
            && string.IsNullOrEmpty(audience.Fragment) && string.IsNullOrEmpty(audience.Query);
}
