using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;
using WoW.Two.Sdk.Beta.Be.Identity.Core;
using WoW.Two.Sdk.Beta.Be.Identity.Core.Phones;
using WoW.Two.Sdk.Beta.Be.Identity.Notices;

namespace WoW.Two.Sdk.Beta.Be.Identity.Telegram;

/// <summary>
/// Handles the bot's updates, from the webhook or polling. <c>/start {token}</c> in a private chat attaches the chat to a
/// pending start link and asks for the person's own contact in the purpose's words; a shared contact whose user is the
/// sender, holding the link's number or, for a link that names none, any number, completes it once, saves the number's
/// link to the chat and hands over to the purpose's handler. A press of a notice's inline button (<c>callback_query</c>)
/// goes to the <see cref="TelegramCallbackRouter"/>, which always answers it. <c>/stop</c> mutes every app's notices for the
/// people whose numbers the sender linked, and a bare <c>/start</c> lifts their mutes; codes and the bot's own security
/// notices never stop. Everything else is left unanswered.
/// </summary>
/// <remarks>
/// A number a person holds confirmed and already links to another Telegram user (<c>telegram_user_id</c>, stable per
/// Telegram account) neither moves nor completes the purpose: a recycled number's new holder registers a new Telegram
/// account with it, so the share records a pending change (<see cref="TelegramLinkChangeService"/>) for an owner or admin of
/// the person's organization to approve, and the bot says so. A number nobody holds confirmed, or the same Telegram user
/// again, links as before.
/// </remarks>
/// <param name="repository">The links, start links and pending link changes.</param>
/// <param name="users">Finds the person holding a number confirmed.</param>
/// <param name="replier">Sends the bot's texts.</param>
/// <param name="messages">The person's culture.</param>
/// <param name="handlers">What follows a completed link, per purpose.</param>
/// <param name="callbacks">Routes button presses.</param>
/// <param name="notices">People's mutes of app notices.</param>
/// <param name="options">The bot; <c>Identity:Telegram</c> reloads live.</param>
/// <param name="time">The clock expiry is judged against.</param>
/// <param name="logger">Logs a completed link no handler serves.</param>
public sealed partial class TelegramUpdateHandler(
    ITelegramLinkRepository repository,
    IUserRepository users,
    TelegramBotReplier replier,
    TelegramBotMessages messages,
    IEnumerable<ITelegramLinkCompletionHandler> handlers,
    TelegramCallbackRouter callbacks,
    IAppNoticeRepository notices,
    IOptionsMonitor<TelegramBotOptions> options,
    TimeProvider time,
    ILogger<TelegramUpdateHandler> logger)
{
    private const string StartCommand = "/start";
    private const string StopCommand = "/stop";

    /// <summary>The update types the instance asks Telegram for, by webhook and by polling alike.</summary>
    internal static readonly UpdateType[] AllowedUpdates = [UpdateType.Message, UpdateType.CallbackQuery];

    /// <summary>Acts on one update.</summary>
    /// <param name="update">The update Telegram posted.</param>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    public async Task HandleAsync(Update update, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);
        if (update.CallbackQuery is { } query)
        {
            await callbacks.RouteAsync(query, cancellationToken);
            return;
        }

        if (update.Message is not { From: { IsBot: false } from, Chat: { Type: ChatType.Private } chat } message)
            return;

        var culture = messages.CultureOf(from.LanguageCode);
        if (message.Contact is { } contact)
            await OnContactAsync(contact, chat.Id, from.Id, culture, cancellationToken);
        else if (ArgumentOf(message.Text, StartCommand) is { } token)
            await OnStartAsync(token, chat.Id, from.Id, culture, cancellationToken);
        else if (ArgumentOf(message.Text, StopCommand) is not null)
            await OnStopAsync(chat.Id, from.Id, culture, cancellationToken);
    }

    /// <summary>The argument of the command <paramref name="command"/>: empty for a bare one, null for any other text.</summary>
    private static string? ArgumentOf(string? text, string command)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        var trimmed = text.Trim();
        var parts = trimmed.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        var name = parts[0].Split('@', 2)[0];
        return string.Equals(name, command, StringComparison.OrdinalIgnoreCase)
            ? (parts.Length > 1 ? parts[1].Trim() : string.Empty)
            : null;
    }

    private async Task OnStartAsync(string token, long chatId, long telegramUserId, CultureInfo culture, CancellationToken cancellationToken)
    {
        if (token.Length == 0)
        {
            var resumed = await notices.UnmuteAsync(await PeopleOfAsync(telegramUserId, cancellationToken), cancellationToken);
            await ReplyAsync(chatId, resumed > 0 ? TelegramBotMessageKeyConstants.NoticesResumed : TelegramBotMessageKeyConstants.Welcome, culture, null, cancellationToken);
            return;
        }

        var request = await repository.FindPendingRequestAsync(BotUserName, TelegramLinkService.TokenHashOf(token), time.GetUtcNow(), cancellationToken);
        if (request is null)
        {
            await ReplyAsync(chatId, TelegramBotMessageKeyConstants.LinkExpired, culture, new ReplyKeyboardRemove(), cancellationToken);
            return;
        }

        await repository.AttachAsync(request.Id, chatId, telegramUserId, cancellationToken);
        var prompt = HandlerOf(request.Purpose)?.SharePromptKey ?? TelegramBotMessageKeyConstants.SharePrompt;
        await ReplyAsync(chatId, prompt, culture, ShareKeyboard(culture), cancellationToken);
    }

    private async Task OnContactAsync(Contact contact, long chatId, long telegramUserId, CultureInfo culture, CancellationToken cancellationToken)
    {
        // A forwarded contact card names someone else; only the sender's own contact proves the number.
        if (contact.UserId != telegramUserId)
        {
            await ReplyAsync(chatId, TelegramBotMessageKeyConstants.NotOwnContact, culture, ShareKeyboard(culture), cancellationToken);
            return;
        }

        var now = time.GetUtcNow();
        var request = await repository.FindOpenedRequestAsync(BotUserName, telegramUserId, now, cancellationToken);
        if (request is null)
        {
            await ReplyAsync(chatId, TelegramBotMessageKeyConstants.LinkExpired, culture, new ReplyKeyboardRemove(), cancellationToken);
            return;
        }

        // A link the contact names the number of takes the contact's; any other must hold the link's own.
        var handler = HandlerOf(request.Purpose);
        var phone = PhoneNumberPolicy.NormalizeContact(contact.PhoneNumber);
        if (phone is null || (request.PhoneNumber is not null && !string.Equals(phone, request.PhoneNumber, StringComparison.Ordinal)))
        {
            var mismatch = handler?.NumberMismatchKey ?? TelegramBotMessageKeyConstants.NumberMismatch;
            await ReplyAsync(chatId, mismatch, culture, new ReplyKeyboardRemove(), cancellationToken);
            return;
        }

        if (!await repository.TryConsumeRequestAsync(request.Id, now, cancellationToken))
            return;

        if (await IsHeldByAnotherAccountAsync(phone, telegramUserId, cancellationToken))
        {
            await repository.SaveChangeAsync(
                new IdentityTelegramLinkChangeEntity
                {
                    Id = Guid.CreateVersion7(now),
                    BotUserName = BotUserName,
                    PhoneNumber = phone,
                    ChatId = chatId,
                    TelegramUserId = telegramUserId,
                    RequestedAt = now,
                },
                now - TelegramLinkChangeService.Lifetime,
                cancellationToken);
            await ReplyAsync(chatId, TelegramBotMessageKeyConstants.LinkChangePending, culture, new ReplyKeyboardRemove(), cancellationToken);
            return;
        }

        await repository.SaveLinkAsync(
            new IdentityTelegramLinkEntity
            {
                Id = Guid.CreateVersion7(now),
                BotUserName = BotUserName,
                PhoneNumber = phone,
                ChatId = chatId,
                TelegramUserId = telegramUserId,
                LinkedAt = now,
            },
            cancellationToken);

        var completion = new TelegramLinkCompletion
        {
            Purpose = request.Purpose,
            PhoneNumber = phone,
            ChatId = chatId,
            Culture = culture,
            TelegramUserId = telegramUserId,
            ReferenceId = request.ReferenceId,
        };
        if (handler is null)
        {
            LogNoHandler(logger, request.Purpose);
            return;
        }

        await handler.HandleAsync(completion, cancellationToken);
    }

    /// <summary>Mutes every app's notices for the sender's people; a sender with none hears the welcome.</summary>
    private async Task OnStopAsync(long chatId, long telegramUserId, CultureInfo culture, CancellationToken cancellationToken)
    {
        var people = await PeopleOfAsync(telegramUserId, cancellationToken);
        var now = time.GetUtcNow();
        foreach (var person in people)
            await notices.MuteAsync(person, IdentityNoticeMuteEntity.AllClients, now, cancellationToken);
        await ReplyAsync(chatId, people.Count > 0 ? TelegramBotMessageKeyConstants.NoticesStopped : TelegramBotMessageKeyConstants.Welcome, culture, null, cancellationToken);
    }

    /// <summary>The people holding confirmed a number the Telegram user linked to the bot.</summary>
    private async Task<IReadOnlyList<Guid>> PeopleOfAsync(long telegramUserId, CancellationToken cancellationToken)
    {
        var people = new List<Guid>();
        foreach (var link in await repository.FindLinksOfUserAsync(BotUserName, telegramUserId, cancellationToken))
        {
            if (await users.FindByConfirmedPhoneNumberAsync(link.PhoneNumber, cancellationToken) is { } person && !people.Contains(person.Id))
                people.Add(person.Id);
        }

        return people;
    }

    /// <summary>Whether the number links to another Telegram user while a person holds it confirmed, so it must not move.</summary>
    private async Task<bool> IsHeldByAnotherAccountAsync(string phone, long telegramUserId, CancellationToken cancellationToken)
        => await repository.FindLinkAsync(BotUserName, phone, cancellationToken) is { } current
            && current.TelegramUserId != telegramUserId
            && await users.FindByConfirmedPhoneNumberAsync(phone, cancellationToken) is not null;

    private ITelegramLinkCompletionHandler? HandlerOf(string purpose)
        => handlers.FirstOrDefault(h => string.Equals(h.Purpose, purpose, StringComparison.Ordinal));

    private Task ReplyAsync(long chatId, string key, CultureInfo culture, ReplyMarkup? keyboard, CancellationToken cancellationToken)
        => replier.ReplyAsync(chatId, key, culture, keyboard, cancellationToken);

    private ReplyKeyboardMarkup ShareKeyboard(CultureInfo culture) => replier.ShareKeyboard(culture);

    private string BotUserName => options.CurrentValue.NormalizedBotUserName;

    [LoggerMessage(Level = LogLevel.Warning, Message = "A Telegram start link for '{Purpose}' completed, but no handler serves that purpose.")]
    private static partial void LogNoHandler(ILogger logger, string purpose);
}
