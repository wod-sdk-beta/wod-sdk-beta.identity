using Microsoft.AspNetCore.Http;

namespace WoD.Sdk.Beta.Be.Identity.ApiKeys;

/// <summary>Holds which paths the API key gate guards and who passes it without a key.</summary>
public sealed class ApiKeyAccessGateOptions
{
    /// <summary>Gets the path prefixes the gate guards; default <c>/api</c>.</summary>
    public IList<PathString> GuardedPaths { get; } = [new PathString("/api")];

    /// <summary>Gets the guarded path prefixes that stay open to everyone, such as a liveness probe.</summary>
    public IList<PathString> OpenPaths { get; } = [];

    /// <summary>Gets the guarded path prefixes a key may never reach, such as key management — this machine only.</summary>
    public IList<PathString> LocalOnlyPaths { get; } = [];

    /// <summary>Gets or sets whether a loopback caller passes without a key; default false.</summary>
    /// <remarks>
    /// An opt-in for a tool that runs next to the app. A request counts as local only with a loopback remote address (the one
    /// <c>UseForwardedHeaders</c> left) and no proxy header at all (<c>Forwarded</c>, any <c>X-Forwarded-*</c>, <c>X-Original-For</c>
    /// or the configured <c>OriginalForHeaderName</c>, <c>X-Real-IP</c>, <c>X-Client-IP</c>, <c>CF-Connecting-IP</c>, <c>True-Client-IP</c>,
    /// <c>Fastly-Client-IP</c>, <c>X-Cluster-Client-IP</c>); an unknown address does not count. Outside a local run it also needs
    /// <see cref="NoReverseProxy"/>, or the host refuses to start.
    /// </remarks>
    public bool IsLocalAllowedWithoutKey { get; set; }

    /// <summary>Gets or sets whether the host declares that no reverse proxy stands in front of it; default false.</summary>
    /// <remarks>
    /// A proxy on the same machine forwards remote callers from loopback, and the be sdk always trusts loopback, so a trusted proxy
    /// or network does not make loopback trustworthy. Outside a local run, <see cref="IsLocalAllowedWithoutKey"/> needs this and
    /// nothing else; a host behind any proxy must send a key instead.
    /// </remarks>
    public bool NoReverseProxy { get; set; }
}
