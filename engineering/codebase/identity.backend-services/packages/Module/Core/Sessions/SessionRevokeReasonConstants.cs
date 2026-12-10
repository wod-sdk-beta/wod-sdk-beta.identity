namespace WoD.Sdk.Beta.Be.Identity.Core.Sessions;

/// <summary>Names why a session ended early, in <c>revoke_reason</c>.</summary>
public static class SessionRevokeReasonConstants
{
    /// <summary>The person signed out of it, through the account API or the OIDC end-session endpoint.</summary>
    public const string SignOut = "sign_out";

    /// <summary>The person revoked it from the session list.</summary>
    public const string Revoked = "revoked";

    /// <summary>The person revoked all their sessions at once.</summary>
    public const string RevokedAll = "revoked_all";

    /// <summary>The person's security stamp rotated (a credential change or an explicit sign-out everywhere).</summary>
    public const string SecurityStamp = "security_stamp";

    /// <summary>The person's roles changed, on rows from before a role change stopped ending sessions; nothing new writes it.</summary>
    public const string RolesChanged = "roles_changed";

    /// <summary>The person's account was deleted.</summary>
    public const string AccountDeleted = "account_deleted";

    /// <summary>The trusted contact the session's sign-in went through was revoked, or left.</summary>
    public const string TrustedContactRevoked = "trusted_contact_revoked";
}
