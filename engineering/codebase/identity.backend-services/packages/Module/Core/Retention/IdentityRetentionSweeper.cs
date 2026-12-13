using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using WoD.Sdk.Beta.Be.Identity.Core.OneTimeCodes;
using WoD.Sdk.Beta.Be.Identity.Otp;

namespace WoD.Sdk.Beta.Be.Identity.Core.Retention;

/// <summary>
/// Deletes the rows of the tables that only grow once they are past their window (<see cref="IdentityRetentionOptions"/>), in
/// batches of ids: <see cref="IdentityRetentionOptions.BatchSize"/> rows a statement, at most
/// <see cref="IdentityRetentionOptions.MaxBatchesPerPass"/> statements a call. Every delete is idempotent, so replicas may run it at once.
/// </summary>
/// <param name="context">The identity context.</param>
/// <param name="options">The windows and the batch limits.</param>
/// <param name="time">The clock the windows are judged against.</param>
/// <param name="logger">Receives one line per call that deleted rows.</param>
/// <param name="otp">The OTP options whose failure window the code horizon keeps; null keeps the hour.</param>
internal sealed partial class IdentityRetentionSweeper(
    IdentityDbContext context,
    IdentityRetentionOptions options,
    TimeProvider time,
    ILogger<IdentityRetentionSweeper> logger,
    OtpOptions? otp = null)
{
    /// <summary>Deletes refresh tokens expired more than <see cref="IdentityRetentionOptions.RefreshTokenGrace"/> ago.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task<int> DeleteRefreshTokensAsync(CancellationToken cancellationToken)
    {
        var horizon = time.GetUtcNow() - options.RefreshTokenGrace;
        return DeleteInBatchesAsync(context.RefreshTokens.Where(t => t.ExpiresAt < horizon), t => t.Id, cancellationToken);
    }

    /// <summary>Deletes one-time codes past the horizon <see cref="EfOtpRepository.RetentionOf"/> names.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task<int> DeleteOtpCodesAsync(CancellationToken cancellationToken)
    {
        var horizon = time.GetUtcNow() - EfOtpRepository.RetentionOf(otp);
        return DeleteInBatchesAsync(context.Set<IdentityOtpCodeEntity>().Where(c => c.ExpiresAt < horizon), c => c.Id, cancellationToken);
    }

    /// <summary>Deletes sessions revoked or expired more than <see cref="IdentityRetentionOptions.EndedSessionRetention"/> ago.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task<int> DeleteSessionsAsync(CancellationToken cancellationToken)
    {
        var horizon = time.GetUtcNow() - options.EndedSessionRetention;
        return DeleteInBatchesAsync(
            context.Sessions.Where(s => s.ExpiresAt < horizon || (s.RevokedAt != null && s.RevokedAt < horizon)),
            s => s.Id,
            cancellationToken);
    }

    /// <summary>Deletes device confirmations expired more than <see cref="IdentityRetentionOptions.DeviceConfirmationRetention"/> ago.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task<int> DeleteDeviceConfirmationsAsync(CancellationToken cancellationToken)
    {
        var horizon = time.GetUtcNow() - options.DeviceConfirmationRetention;
        return DeleteInBatchesAsync(context.DeviceConfirmations.Where(c => c.ExpiresAt < horizon), c => c.Id, cancellationToken);
    }

    /// <summary>Deletes sign-up requests expired more than <see cref="IdentityRetentionOptions.SignUpRequestRetention"/> ago.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task<int> DeleteSignUpRequestsAsync(CancellationToken cancellationToken)
    {
        var horizon = time.GetUtcNow() - options.SignUpRequestRetention;
        return DeleteInBatchesAsync(context.SignUpRequests.Where(r => r.ExpiresAt < horizon), r => r.Id, cancellationToken);
    }

    /// <summary>Deletes Telegram start links expired more than <see cref="IdentityRetentionOptions.TelegramLinkRequestRetention"/> ago.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task<int> DeleteTelegramLinkRequestsAsync(CancellationToken cancellationToken)
    {
        var horizon = time.GetUtcNow() - options.TelegramLinkRequestRetention;
        return DeleteInBatchesAsync(context.TelegramLinkRequests.Where(r => r.ExpiresAt < horizon), r => r.Id, cancellationToken);
    }

    /// <summary>Deletes the ids of Telegram updates handled more than <see cref="IdentityRetentionOptions.TelegramUpdateRetention"/> ago.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<int> DeleteTelegramUpdatesAsync(CancellationToken cancellationToken)
    {
        // The key is (bot, update id), which no single-column batch can name, so each batch ends at the BatchSize-th oldest handled_at.
        var horizon = time.GetUtcNow() - options.TelegramUpdateRetention;
        var total = 0;
        for (var round = 0; round < options.MaxBatchesPerPass; round++)
        {
            var due = context.TelegramUpdates.Where(u => u.HandledAt < horizon);
            var edge = await due.OrderBy(u => u.HandledAt).Skip(options.BatchSize - 1).Select(u => (DateTimeOffset?)u.HandledAt).FirstOrDefaultAsync(cancellationToken);
            total += await (edge is { } at ? due.Where(u => u.HandledAt <= at) : due).ExecuteDeleteAsync(cancellationToken);
            if (edge is null)
                break;
        }

        if (total > 0)
            LogDeleted(logger, "identity_telegram_updates", total);

        return total;
    }

    private async Task<int> DeleteInBatchesAsync<TEntity, TKey>(IQueryable<TEntity> due, Expression<Func<TEntity, TKey>> id, CancellationToken cancellationToken)
        where TEntity : class
    {
        var deleted = await RetentionBatches.DeleteAsync(context, due, id, options.BatchSize, options.MaxBatchesPerPass, cancellationToken);
        if (deleted > 0)
            LogDeleted(logger, context.Model.FindEntityType(typeof(TEntity))?.GetTableName() ?? typeof(TEntity).Name, deleted);

        return deleted;
    }

    [LoggerMessage(EventId = 7305, Level = LogLevel.Information, Message = "Retention deleted {Count} row(s) of {Table}")]
    private static partial void LogDeleted(ILogger logger, string table, int count);
}
