namespace WoD.Sdk.Beta.Be.Identity.Core.AccessChanges;

/// <summary>
/// The user the session check of this request already loaded, so the claims transformation does not read the same row
/// again; empty on a request that has no live session or no session slice.
/// </summary>
internal sealed class RequestUser
{
    /// <summary>The person the session check loaded, or null.</summary>
    public IdentityUserEntity? User { get; set; }
}
