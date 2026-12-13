using Microsoft.AspNetCore.Http;
using WoD.Sdk.Beta.Be.Identity.Core.SignInLog;

namespace WoD.Sdk.Beta.Be.Identity.Core.Sessions;

/// <summary>
/// Provides sign-in sessions (I16): one row per signed-in browser or device, its id the <c>sid</c> claim. A person lists
/// their live sessions and revokes one or all; a revoked, expired or stamp-stale session fails validation, and every
/// <see cref="ISessionRevocationHandler"/> ends what it issued.
/// </summary>
/// <remarks>
///   - a session lives while unrevoked, unexpired and its stamp equals the person's: a stamp rotation ends every
///     session at once, marked <see cref="SessionRevokeReasonConstants.SecurityStamp"/>; one still found stale ends when next seen
///   - <c>last_seen_at</c> moves at most once per <see cref="SessionOptions.ActivityInterval"/>; a sliding session's end moves with it
/// </remarks>
/// <param name="sessions">The session store.</param>
/// <param name="users">The core user store, for the current stamp.</param>
/// <param name="options">The expiration, lifetimes and activity interval.</param>
/// <param name="time">The clock sessions take their instants from.</param>
/// <param name="handlers">What else ends with a session.</param>
/// <param name="http">The current request, for the address and user agent; null outside a request.</param>
/// <param name="signInLog">The sign-in log, to tie a logged attempt to its session; null without the slice.</param>
public sealed class UserSessionService(
    IUserSessionRepository sessions,
    IUserRepository users,
    SessionOptions options,
    TimeProvider time,
    IEnumerable<ISessionRevocationHandler> handlers,
    IHttpContextAccessor? http = null,
    SignInLogService? signInLog = null)
{
    /// <summary>Start a session for a completed sign-in.</summary>
    /// <param name="user">The signed-in person.</param>
    /// <param name="methods">How they signed in, as <c>amr</c> values.</param>
    /// <param name="signInLogEntryId">The logged attempt that signed them in, which then names the session; null when none.</param>
    /// <param name="isPersistent">Whether the person asked to stay signed in: a fixed session then takes <see cref="SessionOptions.ExtendedLifetime"/>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task<IdentitySessionEntity> StartAsync(
        IdentityUserEntity user,
        IEnumerable<string> methods,
        long? signInLogEntryId = null,
        bool isPersistent = false,
        CancellationToken cancellationToken = default)
        => StartAsync(user, methods, signInLogEntryId, isPersistent, trustedContactUserId: null, cancellationToken);

    /// <summary>Start a session for a completed sign-in that may have gone through a trusted contact.</summary>
    /// <param name="user">The signed-in person.</param>
    /// <param name="methods">How they signed in, as <c>amr</c> values.</param>
    /// <param name="signInLogEntryId">The logged attempt that signed them in, which then names the session; null when none.</param>
    /// <param name="isPersistent">Whether the person asked to stay signed in.</param>
    /// <param name="trustedContactUserId">The trusted contact whose code signed them in; null for their own means. Revoking it ends the session.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<IdentitySessionEntity> StartAsync(
        IdentityUserEntity user,
        IEnumerable<string> methods,
        long? signInLogEntryId,
        bool isPersistent,
        Guid? trustedContactUserId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(methods);
        var now = time.GetUtcNow();
        var (ipMasked, userAgent) = PersonalDataMasks.Describe(http?.HttpContext);
        var session = new IdentitySessionEntity
        {
            Id = Guid.CreateVersion7(now),
            UserId = user.Id,
            AuthenticationMethods = [.. methods.Distinct(StringComparer.Ordinal)],
            SecurityStamp = user.SecurityStamp,
            CreatedAt = now,
            LastSeenAt = now,
            ExpiresAt = now + options.LifetimeOf(isPersistent),
            IpMasked = ipMasked,
            UserAgent = userAgent,
            TrustedContactUserId = trustedContactUserId,
        };
        await sessions.AddAsync(session, cancellationToken);
        if (signInLogEntryId is { } entry && signInLog is not null)
            await signInLog.AttachSessionAsync(entry, session.Id, cancellationToken);

        return session;
    }

    /// <summary>Whether a session's cookie outlives the browser (<see cref="SessionOptions.IsCookiePersistent"/>).</summary>
    /// <param name="isPersistent">Whether the sign-in asked to stay signed in.</param>
    public bool IsCookiePersistent(bool isPersistent) => options.IsCookiePersistent(isPersistent);

    /// <summary>
    /// Keep a live session through a stamp rotation the person caused themselves (a password change): the session takes the
    /// person's current stamp, so it stays valid while every other session ends. The cookie must be reissued with the new stamp.
    /// </summary>
    /// <param name="user">The person, with the rotated stamp.</param>
    /// <param name="sessionId">The session to keep.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task RebindAsync(IdentityUserEntity user, Guid sessionId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        var session = await sessions.FindAsync(sessionId, cancellationToken);
        if (session is not null && session.UserId == user.Id)
            await sessions.SetSecurityStampAsync(sessionId, user.SecurityStamp, cancellationToken);
    }

    /// <summary>End every session the person's current stamp voided, marked <see cref="SessionRevokeReasonConstants.SecurityStamp"/>; returns how many ended.</summary>
    /// <param name="user">The person, with the rotated stamp.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<int> EndStaleAsync(IdentityUserEntity user, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        var stale = (await sessions.ListUnrevokedAsync(user.Id, time.GetUtcNow(), cancellationToken))
            .Where(session => !IsCurrent(session, user))
            .Select(session => session.Id)
            .ToList();
        return stale.Count == 0 ? 0 : (await EndAsync(stale, SessionRevokeReasonConstants.SecurityStamp, cancellationToken)).Count;
    }

    /// <summary>Whether <paramref name="sessionId"/> is a live session of <paramref name="userId"/>, recording the use; a stamp-stale one ends on the way.</summary>
    /// <param name="sessionId">The <c>sid</c> presented.</param>
    /// <param name="userId">The person the cookie or token names.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<bool> ValidateAsync(Guid sessionId, Guid userId, CancellationToken cancellationToken = default)
        => await FindLiveAsync(sessionId, userId, cancellationToken) is not null;

    /// <summary>
    /// The live session <paramref name="sessionId"/> of <paramref name="userId"/>, its use recorded; null when it is not
    /// live, a stamp-stale one ending on the way. A recorded use of a sliding session moves its end
    /// <see cref="SessionOptions.SlidingLifetime"/> ahead, and the session returned carries the new end.
    /// </summary>
    /// <param name="sessionId">The <c>sid</c> presented.</param>
    /// <param name="userId">The person the cookie or token names.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<IdentitySessionEntity?> FindLiveAsync(Guid sessionId, Guid userId, CancellationToken cancellationToken = default)
        => (await FindLiveWithUserAsync(sessionId, userId, cancellationToken))?.Session;

    /// <summary>
    /// What <see cref="FindLiveAsync"/> finds, with the user the check loaded, so a caller that needs the person (the cookie's
    /// claims transformation) does not read the row again; null when the session is not live.
    /// </summary>
    /// <param name="sessionId">The <c>sid</c> presented.</param>
    /// <param name="userId">The person the cookie or token names.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<LiveSession?> FindLiveWithUserAsync(Guid sessionId, Guid userId, CancellationToken cancellationToken = default)
    {
        var now = time.GetUtcNow();
        var session = await sessions.FindAsync(sessionId, cancellationToken);
        if (session is null || session.UserId != userId || session.RevokedAt is not null || session.ExpiresAt <= now)
            return null;

        if (await users.FindByIdAsync(userId, cancellationToken) is not { } user)
            return null;

        if (!IsCurrent(session, user))
        {
            await EndAsync([session.Id], SessionRevokeReasonConstants.SecurityStamp, cancellationToken);
            return null;
        }

        if (now - session.LastSeenAt < options.ActivityInterval)
            return new LiveSession(session, user);

        DateTimeOffset? expiresAt = options.Expiration == SessionExpiration.Sliding ? now + options.SlidingLifetime : null;
        await sessions.TouchAsync(session.Id, now, expiresAt, cancellationToken);
        session.LastSeenAt = now;
        if (expiresAt is { } moved && moved > session.ExpiresAt)
            session.ExpiresAt = moved;

        return new LiveSession(session, user);
    }

    /// <summary>The person's live sessions, newest first; sessions a stamp rotation ended are marked so on the way.</summary>
    /// <param name="user">The person.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<IReadOnlyList<SessionModel>> ListAsync(IdentityUserEntity user, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        var unrevoked = await sessions.ListUnrevokedAsync(user.Id, time.GetUtcNow(), cancellationToken);
        var stale = unrevoked.Where(session => !IsCurrent(session, user)).Select(session => session.Id).ToList();
        if (stale.Count > 0)
            await EndAsync(stale, SessionRevokeReasonConstants.SecurityStamp, cancellationToken);

        return [.. unrevoked.Where(session => IsCurrent(session, user)).Select(SessionModel.From)];
    }

    /// <summary>Revoke one of the person's sessions; false when it is not theirs or already ended.</summary>
    /// <param name="userId">The person.</param>
    /// <param name="sessionId">The session.</param>
    /// <param name="reason">Why, one of <see cref="SessionRevokeReasonConstants"/>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<bool> RevokeAsync(Guid userId, Guid sessionId, string reason = SessionRevokeReasonConstants.Revoked, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        var session = await sessions.FindAsync(sessionId, cancellationToken);
        return session is not null && session.UserId == userId && (await EndAsync([sessionId], reason, cancellationToken)).Count == 1;
    }

    /// <summary>Revoke every unrevoked session of the person, but <paramref name="keep"/>, marked <see cref="SessionRevokeReasonConstants.RevokedAll"/>; returns how many ended.</summary>
    /// <param name="user">The person.</param>
    /// <param name="keep">A session to leave live, such as the caller's own; null ends all.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task<int> RevokeAllAsync(IdentityUserEntity user, Guid? keep = null, CancellationToken cancellationToken = default)
        => RevokeAllAsync(user, keep, SessionRevokeReasonConstants.RevokedAll, cancellationToken);

    /// <summary>Revoke every unrevoked session of the person, but <paramref name="keep"/>, marked <paramref name="reason"/>; returns how many ended.</summary>
    /// <param name="user">The person.</param>
    /// <param name="keep">A session to leave live, such as the caller's own; null ends all.</param>
    /// <param name="reason">Why, one of <see cref="SessionRevokeReasonConstants"/>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<int> RevokeAllAsync(IdentityUserEntity user, Guid? keep, string reason, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        var ids = (await sessions.ListUnrevokedAsync(user.Id, time.GetUtcNow(), cancellationToken))
            .Select(session => session.Id)
            .Where(id => id != keep)
            .ToList();
        return (await EndAsync(ids, reason, cancellationToken)).Count;
    }

    /// <summary>
    /// Revoke every unrevoked session of <paramref name="userId"/> whose sign-in went through
    /// <paramref name="trustedContactUserId"/>, marked <see cref="SessionRevokeReasonConstants.TrustedContactRevoked"/>;
    /// returns how many ended.
    /// </summary>
    /// <param name="userId">The account.</param>
    /// <param name="trustedContactUserId">The revoked trusted contact.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<int> RevokeThroughContactAsync(Guid userId, Guid trustedContactUserId, CancellationToken cancellationToken = default)
    {
        var ids = (await sessions.ListUnrevokedAsync(userId, time.GetUtcNow(), cancellationToken))
            .Where(session => session.TrustedContactUserId == trustedContactUserId)
            .Select(session => session.Id)
            .ToList();
        return (await EndAsync(ids, SessionRevokeReasonConstants.TrustedContactRevoked, cancellationToken)).Count;
    }

    /// <summary>The session <paramref name="sessionId"/> of <paramref name="userId"/> while it is live, without recording a use; null otherwise.</summary>
    /// <param name="sessionId">The <c>sid</c> presented.</param>
    /// <param name="userId">The person the cookie names.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<IdentitySessionEntity?> FindAsync(Guid sessionId, Guid userId, CancellationToken cancellationToken = default)
    {
        var session = await sessions.FindAsync(sessionId, cancellationToken);
        return session is not null && session.UserId == userId && session.RevokedAt is null && session.ExpiresAt > time.GetUtcNow()
            ? session
            : null;
    }

    private static bool IsCurrent(IdentitySessionEntity session, IdentityUserEntity user)
        => string.Equals(session.SecurityStamp, user.SecurityStamp, StringComparison.Ordinal);

    private async Task<IReadOnlyList<IdentitySessionEntity>> EndAsync(IReadOnlyCollection<Guid> ids, string reason, CancellationToken cancellationToken)
    {
        var revoked = await sessions.RevokeAsync(ids, time.GetUtcNow(), reason, cancellationToken);
        if (revoked.Count > 0)
        {
            foreach (var handler in handlers)
                await handler.HandleAsync(revoked, cancellationToken);
        }

        return revoked;
    }
}

/// <summary>A live session with the person it belongs to, as the check that found it loaded them.</summary>
/// <param name="Session">The session, its use recorded.</param>
/// <param name="User">The session's person.</param>
public sealed record LiveSession(IdentitySessionEntity Session, IdentityUserEntity User);
