using WoW.Two.Sdk.Beta.Be.Data.Abstractions;

namespace WoW.Two.Sdk.Beta.Be.Identity.Core;

/// <summary>
/// A user account with ASP.NET-Identity-shaped columns in <c>identity_users</c>, persisted through the Data layer (audit
/// stamps auto-applied). Products keep their own per-person data in side tables keyed by <see cref="Id"/>, never in
/// added columns. Optional slices (password, email, lockout, …) read/write the matching properties; core owns identity +
/// lookup keys only.
/// </summary>
/// <remarks>
/// A deleted account keeps its row (<see cref="DeletedAt"/> set), so a product's key into <c>identity_users</c> never
/// dangles; the context hides such rows from every query, and erasure also scrubs the personal columns in place.
/// </remarks>
public sealed class IdentityUserEntity : IKeyedEntity<Guid>, ICreatedTimeAuditable, IUpdatedTimeAuditable, IDeletedTimeAuditable
{
    /// <summary>Primary key and the person's <c>sub</c>: a uuid v7 the account service assigns from <see cref="TimeProvider"/> at creation.</summary>
    public Guid Id { get; set; }

    /// <summary>User name: a sign-in identifier, unique among live accounts.</summary>
    public string? UserName { get; set; }

    /// <summary>The name the person goes by, at most 120 characters; the <c>name</c> claim takes it first. Null when none was given.</summary>
    public string? DisplayName { get; set; }

    /// <summary>Upper-invariant <see cref="UserName"/> for case-insensitive unique lookup.</summary>
    public string? NormalizedUserName { get; set; }

    /// <summary>Email address.</summary>
    public string? Email { get; set; }

    /// <summary>Upper-invariant <see cref="Email"/> for case-insensitive lookup.</summary>
    public string? NormalizedEmail { get; set; }

    /// <summary>Whether the email address has been confirmed.</summary>
    public bool IsEmailConfirmed { get; set; }

    /// <summary>Salted + hashed password; null until a password slice sets it.</summary>
    public string? PasswordHash { get; set; }

    /// <summary>Value that changes on every credential change — invalidates issued tokens/cookies (set by the security-stamp slice).</summary>
    public string? SecurityStamp { get; set; }

    /// <summary>Value that changes on every persist — optimistic-concurrency guard (ASP.NET-Identity compatible).</summary>
    public string? ConcurrencyStamp { get; set; } = Guid.NewGuid().ToString();

    /// <summary>Phone number.</summary>
    public string? PhoneNumber { get; set; }

    /// <summary>Whether the phone number has been confirmed.</summary>
    public bool IsPhoneNumberConfirmed { get; set; }

    /// <summary>Whether two-factor authentication is enabled.</summary>
    public bool IsTwoFactorEnabled { get; set; }

    /// <summary>UTC time the lockout ends; null or past = not locked out.</summary>
    public DateTimeOffset? LockoutEnd { get; set; }

    /// <summary>Whether lockout is enabled for this user.</summary>
    public bool IsLockoutEnabled { get; set; }

    /// <summary>Consecutive failed access attempts (drives lockout).</summary>
    public int AccessFailedCount { get; set; }

    /// <summary>When the row was created (UTC) — stamped by the audit interceptor.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>When the row was last modified (UTC) — stamped by the audit interceptor.</summary>
    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>When the account was deleted (UTC), or null while it is live; a deleted account no longer signs in or resolves.</summary>
    public DateTimeOffset? DeletedAt { get; set; }
}
