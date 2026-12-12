namespace WoD.Sdk.Beta.Be.Identity.Core.SignIn.Completion;

/// <summary>How the client keeps the session: a bearer token pair, or the cookie.</summary>
public enum SessionMode
{
    /// <summary>A signed access token, with a refresh token when the host registers them.</summary>
    Bearer = 0,

    /// <summary>The auth cookie, carrying a new session's <c>sid</c> when sessions are registered.</summary>
    Cookie = 1,
}
