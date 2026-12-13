using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace WoD.Sdk.Beta.Be.Identity.Core.SignInLog;

/// <summary>
/// Records every sign-in attempt in <c>identity_sign_in_log</c>: when, the account when known, the masked identifier, the step,
/// the client, how it ended and why, the masked address, the user agent, the session and the trace. <c>SignInService</c>
/// records each attempt it judges; a host records the ones it refuses before (an invalid email link).
/// </summary>
/// <remarks>A failed write is logged and swallowed: the log never blocks a sign-in.</remarks>
/// <param name="repository">The log store.</param>
/// <param name="options">The retention.</param>
/// <param name="time">The clock entries take their instant from.</param>
/// <param name="logger">Receives a failed write.</param>
/// <param name="http">The current request, for the address and user agent; null outside a request.</param>
public sealed partial class SignInLogService(
    ISignInLogRepository repository,
    SignInLogOptions options,
    TimeProvider time,
    ILogger<SignInLogService> logger,
    IHttpContextAccessor? http = null)
{
    /// <summary>The longest client id kept.</summary>
    private const int MaxClientIdLength = 100;

    /// <summary>Record one attempt.</summary>
    /// <param name="attempt">The attempt.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The entry's id, or null when the write failed.</returns>
    public async Task<long?> RecordAsync(SignInAttempt attempt, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(attempt);
        var (ipMasked, userAgent) = attempt.Origin ?? PersonalDataMasks.Describe(http?.HttpContext);
        var entry = new IdentitySignInLogEntryEntity
        {
            OccurredAt = time.GetUtcNow(),
            UserId = attempt.UserId,
            SubjectMasked = PersonalDataMasks.MaskSubject(attempt.Subject),
            Method = attempt.Method,
            ClientId = string.IsNullOrWhiteSpace(attempt.ClientId) ? null : attempt.ClientId.Length <= MaxClientIdLength ? attempt.ClientId : attempt.ClientId[..MaxClientIdLength],
            Result = attempt.Result,
            Reason = attempt.Reason,
            IpMasked = ipMasked,
            UserAgent = userAgent,
            TraceId = PersonalDataMasks.TraceId(),
            TrustedContactUserId = attempt.TrustedContactUserId,
        };

        try
        {
            return await repository.AddAsync(entry, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogWriteFailed(logger, exception, attempt.Method, attempt.Result);
            return null;
        }
    }

    /// <summary>Record the session a logged successful attempt started.</summary>
    /// <param name="entryId">The entry <see cref="RecordAsync"/> returned.</param>
    /// <param name="sessionId">The session id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task AttachSessionAsync(long entryId, Guid sessionId, CancellationToken cancellationToken = default)
        => repository.SetSessionAsync(entryId, sessionId, cancellationToken);

    /// <summary>The person's latest attempts, newest first.</summary>
    /// <param name="userId">The person.</param>
    /// <param name="take">How many at most; default 50.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task<IReadOnlyList<IdentitySignInLogEntryEntity>> ListForUserAsync(Guid userId, int take = 50, CancellationToken cancellationToken = default)
        => repository.ListForUserAsync(userId, take, cancellationToken);

    /// <summary>Delete the entries older than <see cref="SignInLogOptions.RetentionDays"/> in batches; safe to run on several replicas at once.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>How many entries were deleted.</returns>
    public Task<int> DeleteExpiredAsync(CancellationToken cancellationToken = default)
        => repository.DeleteBeforeAsync(time.GetUtcNow() - TimeSpan.FromDays(options.RetentionDays), cancellationToken);

    /// <summary>One pass of the cleanup job: <see cref="DeleteExpiredAsync"/>, logging the count, or the failure before it goes on to the job's backoff.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    internal async Task<int> CleanupPassAsync(CancellationToken cancellationToken)
    {
        try
        {
            var deleted = await DeleteExpiredAsync(cancellationToken);
            if (deleted > 0)
                LogDeleted(logger, deleted, options.RetentionDays);

            return deleted;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogCleanupFailed(logger, exception);
            throw;
        }
    }

    [LoggerMessage(EventId = 7302, Level = LogLevel.Information, Message = "Sign-in log cleanup deleted {Count} row(s) older than {RetentionDays} days")]
    private static partial void LogDeleted(ILogger logger, int count, int retentionDays);

    [LoggerMessage(EventId = 7303, Level = LogLevel.Warning, Message = "Sign-in log cleanup failed; the next run retries")]
    private static partial void LogCleanupFailed(ILogger logger, Exception exception);

    [LoggerMessage(EventId = 7301, Level = LogLevel.Error, Message = "The sign-in log could not record a {Method} attempt ({Result})")]
    private static partial void LogWriteFailed(ILogger logger, Exception exception, string method, string result);
}
