using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using WoD.Sdk.Beta.Be.Data.EntityFrameworkCore.Transactions;
using WoD.Sdk.Beta.Be.Identity.Core;

namespace WoD.Sdk.Beta.Be.Identity.Telegram;

/// <summary>Handles one Telegram update from the webhook or polling alike: once per update id, in one unit, never failing its transport.</summary>
/// <remarks>
///   - the unit's first statement records <c>(bot, update id)</c> in <c>identity_telegram_updates</c> with <c>ON CONFLICT DO NOTHING</c>;
///     no row means the update was handled before and is skipped
///   - the handler runs in the same unit (<c>InTransactionAsync</c>), so everything it writes commits together, and every reply, code and
///     answer it sends waits for the commit
///   - a fault rolls the unit back, the update id with it, so the person's next try is handled; it is logged and a private-message
///     update is answered with <see cref="TelegramBotMessageKeyConstants.UpdateFailed"/> outside the unit
///   - a slice composed without the database (no <see cref="IdentityDbContext"/>) has no unit: the handler runs as it is, every time
/// </remarks>
/// <param name="scopes">Opens one scope per update.</param>
/// <param name="options">The bot; <c>Identity:Telegram</c> reloads live.</param>
/// <param name="time">The clock the update is stamped with.</param>
/// <param name="logger">Logs duplicates and rolled-back updates.</param>
public sealed partial class TelegramUpdateDispatcher(IServiceScopeFactory scopes, IOptionsMonitor<TelegramBotOptions> options, TimeProvider time, ILogger<TelegramUpdateDispatcher> logger)
{
    /// <summary>Records the update id and runs the handler in one unit; a duplicate is skipped, a fault rolled back, logged and answered with a try-again reply.</summary>
    /// <param name="update">The update Telegram delivered.</param>
    /// <param name="cancellationToken">Token to cancel the operation; its cancellation is the only thing that is thrown.</param>
    /// <returns>Whether the update was handled now (false for a duplicate or a fault).</returns>
    public async Task<bool> DispatchAsync(Update update, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var provider = scope.ServiceProvider;
            if (provider.GetService<IdentityDbContext>() is not { } context)
            {
                await RunHandlerAsync(provider, update, cancellationToken);
                return true;
            }

            var isHandled = await context.InTransactionAsync<bool>(
                async token =>
                {
                    if (!await TryRecordAsync(context, update.Id, token))
                        return false;

                    await RunHandlerAsync(provider, update, token);
                    return true;
                },
                cancellationToken: cancellationToken);
            if (!isHandled)
                LogDuplicate(logger, update.Id);

            return isHandled;
        }
        catch (Exception exception) when (!(exception is OperationCanceledException && cancellationToken.IsCancellationRequested))
        {
            LogRolledBack(logger, update.Id, exception);
            await TellTheFailureAsync(update);
            return false;
        }
    }

    private static Task RunHandlerAsync(IServiceProvider provider, Update update, CancellationToken cancellationToken)
        => provider.GetRequiredService<TelegramUpdateHandler>().HandleAsync(update, cancellationToken);

    /// <summary>Inserts the update's row; false when the row was there already.</summary>
    private async Task<bool> TryRecordAsync(IdentityDbContext context, int updateId, CancellationToken cancellationToken)
    {
        var entity = context.Model.FindEntityType(typeof(IdentityTelegramUpdateEntity))!;
        var table = entity.GetSchema() is { } schema ? $"\"{schema}\".\"{entity.GetTableName()}\"" : $"\"{entity.GetTableName()}\"";
        // The table name comes from the model, never from a person; the three values are parameters.
#pragma warning disable EF1002
        var rows = await context.Database.ExecuteSqlRawAsync(
            $"INSERT INTO {table} (bot_user_name, update_id, handled_at) VALUES ({{0}}, {{1}}, {{2}}) ON CONFLICT (bot_user_name, update_id) DO NOTHING",
            [options.CurrentValue.NormalizedBotUserName, (long)updateId, time.GetUtcNow()],
            cancellationToken);
#pragma warning restore EF1002
        return rows > 0;
    }

    /// <summary>Answers a private message with the try-again reply, in a scope of its own and outside the rolled-back unit; its failure is logged.</summary>
    private async Task TellTheFailureAsync(Update update)
    {
        if (update.Message is not { From: { IsBot: false } from, Chat: { Type: ChatType.Private } chat })
            return;

        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var culture = scope.ServiceProvider.GetRequiredService<TelegramBotMessages>().CultureOf(from.LanguageCode);
            await scope.ServiceProvider.GetRequiredService<TelegramBotReplier>().ReplyAsync(chat.Id, TelegramBotMessageKeyConstants.UpdateFailed, culture);
        }
        catch (Exception exception)
        {
            LogReplyFailed(logger, update.Id, exception);
        }
    }

    [LoggerMessage(EventId = 7306, Level = LogLevel.Information, Message = "Telegram update {UpdateId} was already handled")]
    private static partial void LogDuplicate(ILogger logger, int updateId);

    [LoggerMessage(EventId = 7307, Level = LogLevel.Error, Message = "Telegram update {UpdateId} failed and was rolled back")]
    private static partial void LogRolledBack(ILogger logger, int updateId, Exception exception);

    [LoggerMessage(EventId = 7308, Level = LogLevel.Warning, Message = "Telegram update {UpdateId} failed, and the try-again reply failed too")]
    private static partial void LogReplyFailed(ILogger logger, int updateId, Exception exception);
}
