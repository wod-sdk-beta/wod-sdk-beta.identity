using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Core.OneTimeCodes;
using WoD.Sdk.Beta.Be.Identity.Core.PhoneSignIn;
using WoD.Sdk.Beta.Be.Identity.Core.Retention;
using WoD.Sdk.Beta.Be.Identity.Core.SignIn;
using WoD.Sdk.Beta.Be.Identity.Otp;
using WoD.Sdk.Beta.Be.Identity.Telegram;
using WoD.Sdk.Beta.Be.Identity.Tests.Accounts;
using WoD.Sdk.Beta.Be.Identity.Tests.PhoneSignIn;

namespace WoD.Sdk.Beta.Be.Identity.Tests.TelegramDispatch;

/// <summary>
/// One atomic, deduplicated dispatcher for the webhook and polling alike (ID1-13), over PostgreSQL with a fake bot: an update id
/// is recorded and handled once; a handler that fails leaves nothing behind, so the person's second try works, gets a try-again
/// reply and never a code; and the webhook answers <c>200</c> either way.
/// </summary>
public sealed partial class TelegramDispatcherTests
{
    private const string Phone = "+998901234567";
    private const string Address = "203.0.113.5";
    private const long Chat = 4242;
    private const string Secret = "hook-secret";
    private const string BoomPurpose = "test-boom";
    private const string CodeBoomPurpose = "test-code-boom";
    private const string BrokenAction = "test.broken";
    private const int AlreadyHandledEvent = 7306;
    private const int RolledBackEvent = 7307;

    [Fact]
    public async Task ContactShare_ShouldCompleteOnTheSecondShare_WhenTheHandlerFailedTheFirst()
    {
        var bot = new FakeTelegramBotClient();
        var boom = new BoomHandler();
        await using var host = CreateHost(bot, boom);
        var dispatcher = host.Provider.GetRequiredService<TelegramUpdateDispatcher>();
        var token = await StartLinkAsync(host, BoomPurpose);

        (await dispatcher.DispatchAsync(Start(1, token))).Should().BeTrue();
        boom.FailNext = true;
        (await dispatcher.DispatchAsync(Contact(2))).Should().BeFalse("the handler failed, so the update was rolled back");
        (await dispatcher.DispatchAsync(Contact(3))).Should().BeTrue("the second share finds its start link again and completes");

        boom.Completed.Should().Be(1);
        bot.To(Chat).Should().NotContain(m => m.Text.Contains("expired"), "the start link was not spent by the failed share");
    }

    [Fact]
    public async Task Webhook_ShouldAnswer200_WhenTheHandlerThrows()
    {
        var bot = new FakeTelegramBotClient();
        var boom = new BoomHandler();
        await using var app = await StartWebhookAsync(bot, boom);
        var token = await StartLinkAsync(app.Web.Services, BoomPurpose);
        using var client = app.CreateClient();
        (await PostAsync(client, Start(1, token))).Should().Be(HttpStatusCode.OK);

        boom.FailNext = true;
        var status = await PostAsync(client, Contact(2));

        status.Should().Be(HttpStatusCode.OK, "Telegram retries a failed webhook for hours, so the transport never fails");
        bot.To(Chat).Last().Text.Should().Be("Something went wrong. Please share your contact again.");
    }

    [Fact]
    public async Task RepeatedUpdateId_ShouldBeHandledOnce()
    {
        var bot = new FakeTelegramBotClient();
        await using var host = CreateHost(bot, new BoomHandler());
        var dispatcher = host.Provider.GetRequiredService<TelegramUpdateDispatcher>();
        var token = await StartLinkAsync(host, TelegramLinkPurposeConstants.PhoneSignIn);
        (await dispatcher.DispatchAsync(Start(1, token))).Should().BeTrue();

        (await dispatcher.DispatchAsync(Contact(2))).Should().BeTrue();
        (await dispatcher.DispatchAsync(Contact(2))).Should().BeFalse("Telegram delivered update 2 twice");

        bot.To(Chat).Count(m => CodePattern().IsMatch(m.Text)).Should().Be(1, "one code, not a second code or a link-expired reply");
        bot.To(Chat).Should().NotContain(m => m.Text.Contains("expired"));
        await using var scope = host.Scope();
        (await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Set<IdentityTelegramUpdateEntity>().Select(u => u.UpdateId).OrderBy(id => id).ToListAsync())
            .Should().Equal(1L, 2L);
    }

    [Fact]
    public async Task RepeatedUpdateId_ShouldSendNothingAndLogItAsHandled()
    {
        var bot = new FakeTelegramBotClient();
        var log = new EventLog();
        await using var host = CreateHost(bot, new BoomHandler(), log);
        var dispatcher = host.Provider.GetRequiredService<TelegramUpdateDispatcher>();
        var token = await StartLinkAsync(host, TelegramLinkPurposeConstants.PhoneSignIn);
        await dispatcher.DispatchAsync(Start(1, token));
        (await dispatcher.DispatchAsync(Contact(2))).Should().BeTrue();
        var before = bot.To(Chat).Count;

        (await dispatcher.DispatchAsync(Contact(2))).Should().BeFalse("Telegram delivered update 2 twice");

        bot.To(Chat).Should().HaveCount(before, "a duplicate gets no reply at all, least of all the try-again one for an update that was handled");
        var entries = log.Of<TelegramUpdateDispatcher>();
        entries.Should().ContainSingle(entry => entry.Id == AlreadyHandledEvent && entry.Level == LogLevel.Information, "the skipped duplicate is logged once as handled");
        entries.Should().NotContain(entry => entry.Id == RolledBackEvent, "a duplicate is not a fault");
    }

    [Fact]
    public async Task DispatchAsync_ShouldThrowCancellation_AndSendNoReply_WhenTheCallerCancels()
    {
        var bot = new FakeTelegramBotClient();
        var log = new EventLog();
        using var caller = new CancellationTokenSource();
        var boom = new BoomHandler();
        await using var host = CreateHost(bot, boom, log);
        var dispatcher = host.Provider.GetRequiredService<TelegramUpdateDispatcher>();
        var token = await StartLinkAsync(host, BoomPurpose);
        await dispatcher.DispatchAsync(Start(1, token));
        var before = bot.To(Chat).Count;
        boom.CancelNext = caller;

        var cancelled = () => dispatcher.DispatchAsync(Contact(2), caller.Token);

        await cancelled.Should().ThrowAsync<OperationCanceledException>("a host that is stopping sees its own cancellation, not a swallowed fault");
        bot.To(Chat).Should().HaveCount(before, "a caller that cancelled is not told to try again");
        log.Of<TelegramUpdateDispatcher>().Should().NotContain(entry => entry.Id == RolledBackEvent, "a cancellation is not a fault");
        (await dispatcher.DispatchAsync(Contact(2))).Should().BeTrue("the cancelled update rolled back with its id, so its redelivery is handled");
        boom.Completed.Should().Be(1);
    }

    [Fact]
    public async Task ConcurrentDispatch_ShouldHandleTheSameUpdateIdOnce_OnTwoHostsSharingADatabase()
    {
        var bot = new FakeTelegramBotClient();
        var log = new EventLog();
        var boom = new BoomHandler { Hold = TimeSpan.FromMilliseconds(400) };
        await using var database = new IdentityTestDatabase();
        await using var first = BuildHost(database, bot, boom, log);
        await using var second = BuildHost(database, bot, boom, log);
        await IdentityTestDatabase.MigrateAsync(first);
        var one = first.GetRequiredService<TelegramUpdateDispatcher>();
        var other = second.GetRequiredService<TelegramUpdateDispatcher>();
        one.Should().NotBeSameAs(other, "two hosts, each with its own dispatcher");
        await one.DispatchAsync(Start(1, await StartLinkAsync(first, BoomPurpose)));
        var before = bot.To(Chat).Count;

        var results = await Task.WhenAll(Task.Run(() => one.DispatchAsync(Contact(2))), Task.Run(() => other.DispatchAsync(Contact(2))));

        results.Count(handled => handled).Should().Be(1, "exactly one host handles the update");
        results.Count(handled => !handled).Should().Be(1, "the other waits for the first's unit, then skips the duplicate");
        boom.Completed.Should().Be(1);
        bot.To(Chat).Skip(before).Select(m => m.Text).Should().NotContain("Something went wrong. Please share your contact again.", "the loser is told nothing");
        log.Of<TelegramUpdateDispatcher>().Should().NotContain(entry => entry.Id == RolledBackEvent, "the loser skipped, it did not fail on a unique violation");
        await using var scope = first.CreateAsyncScope();
        (await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Set<IdentityTelegramUpdateEntity>().Select(u => u.UpdateId).OrderBy(id => id).ToListAsync())
            .Should().Equal(1L, 2L);
    }

    [Fact]
    public async Task FailedCallbackUpdate_ShouldAnswerTheQueryWithButtonFailed()
    {
        var bot = new FakeTelegramBotClient();
        await using var host = CreateHost(bot, new BoomHandler());
        var dispatcher = host.Provider.GetRequiredService<TelegramUpdateDispatcher>();
        var person = (await host.CreateUserAsync("subject")).Id;
        var data = await NoticeAsync(host, bot, person);

        var handled = await dispatcher.DispatchAsync(new Update { Id = 7, CallbackQuery = Press(data, "q-broken") });

        handled.Should().BeTrue("the router answered the fault itself and the press's unit committed, the button spent");
        var answer = bot.Answers.Should().ContainSingle(a => a.CallbackQueryId == "q-broken", "the presser's client stops waiting").Which;
        answer.Text.Should().Be(host.Provider.GetRequiredService<TelegramBotMessages>().Text(TelegramBotMessageKeyConstants.ButtonFailed, new CultureInfo("en")));
        answer.Text.Should().Be("Something went wrong. Check your account page.");
        bot.To(Chat).Select(m => m.Text).Should().NotContain("Something went wrong. Please share your contact again.", "a callback press is not answered with the contact reply");
    }

    [Fact]
    public async Task FailedUpdate_ShouldTellThePersonToTryAgain()
    {
        var bot = new FakeTelegramBotClient();
        var boom = new BoomHandler();
        await using var host = CreateHost(bot, boom);
        var dispatcher = host.Provider.GetRequiredService<TelegramUpdateDispatcher>();
        var token = await StartLinkAsync(host, BoomPurpose);
        await dispatcher.DispatchAsync(Start(1, token));
        var before = bot.To(Chat).Count;

        boom.FailNext = true;
        (await dispatcher.DispatchAsync(Contact(2))).Should().BeFalse();

        bot.To(Chat).Should().HaveCount(before + 1);
        bot.To(Chat).Last().Text.Should().Be(host.Provider.GetRequiredService<TelegramBotMessages>().Text(TelegramBotMessageKeyConstants.UpdateFailed, new CultureInfo("en")));
        bot.To(Chat).Last().Text.Should().Be("Something went wrong. Please share your contact again.");
    }

    [Fact]
    public async Task FailedUpdate_ShouldSendNoCode()
    {
        var bot = new FakeTelegramBotClient();
        await using var host = CreateHost(bot, new BoomHandler());
        var dispatcher = host.Provider.GetRequiredService<TelegramUpdateDispatcher>();
        var token = await StartLinkAsync(host, CodeBoomPurpose);
        await dispatcher.DispatchAsync(Start(1, token));

        (await dispatcher.DispatchAsync(Contact(2))).Should().BeFalse("the handler issued a code and then failed");

        bot.To(Chat).Should().NotContain(m => CodePattern().IsMatch(m.Text), "the code went with the rolled-back unit");
        await using var scope = host.Scope();
        (await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Set<IdentityOtpCodeEntity>().CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task RetentionPass_ShouldDeleteHandledUpdatesPastTwoDays()
    {
        await using var host = CreateHost(new FakeTelegramBotClient(), new BoomHandler());
        var now = host.Time.GetUtcNow();
        await using (var seed = host.Scope())
        {
            var context = seed.ServiceProvider.GetRequiredService<IdentityDbContext>();
            context.Set<IdentityTelegramUpdateEntity>().AddRange(
                new IdentityTelegramUpdateEntity { BotUserName = "ocharo_bot", UpdateId = 1, HandledAt = now.AddDays(-3) },
                new IdentityTelegramUpdateEntity { BotUserName = "ocharo_bot", UpdateId = 2, HandledAt = now.AddDays(-1) },
                new IdentityTelegramUpdateEntity { BotUserName = "other_bot", UpdateId = 1, HandledAt = now.AddDays(-5) });
            await context.SaveChangesAsync();
        }

        await using (var pass = host.Scope())
            (await pass.ServiceProvider.GetRequiredService<IdentityRetentionSweeper>().DeleteTelegramUpdatesAsync(CancellationToken.None)).Should().Be(2);

        await using var check = host.Scope();
        (await check.ServiceProvider.GetRequiredService<IdentityDbContext>().Set<IdentityTelegramUpdateEntity>().Select(u => new { u.BotUserName, u.UpdateId }).ToListAsync())
            .Should().BeEquivalentTo([new { BotUserName = "ocharo_bot", UpdateId = 2L }]);
    }

    /// <summary>Sends a notice with one button whose action always fails to <see cref="Chat"/>, returning the button's callback data.</summary>
    private static async Task<string> NoticeAsync(AccountsHost host, FakeTelegramBotClient bot, Guid person)
    {
        await using var scope = host.Scope();
        var result = await scope.ServiceProvider.GetRequiredService<ITelegramNoticeSender>().SendAsync(new TelegramNotice
        {
            Kind = "notice-broken",
            UserId = person,
            ChatId = Chat,
            Text = "A notice with a button.",
            Buttons = [new TelegramNoticeButton { Label = "Break", Action = BrokenAction, Payload = "broken", AllowedTelegramUserId = Chat }],
        });
        result.IsSent.Should().BeTrue();
        return ((InlineKeyboardMarkup)bot.Sent.Last().ReplyMarkup!).InlineKeyboard.Single().Single().CallbackData!;
    }

    private static CallbackQuery Press(string data, string queryId) => new()
    {
        Id = queryId,
        From = new User { Id = Chat, IsBot = false, FirstName = "Lola", LanguageCode = "en" },
        ChatInstance = "chat-instance",
        Data = data,
    };

    private static async Task<string> StartLinkAsync(AccountsHost host, string purpose) => await StartLinkAsync(host.Provider, purpose);

    private static async Task<string> StartLinkAsync(IServiceProvider root, string purpose)
    {
        await using var scope = root.CreateAsyncScope();
        var url = await scope.ServiceProvider.GetRequiredService<TelegramLinkService>().CreateStartLinkAsync(Phone, purpose, origin: null);
        return url[(url.IndexOf('=') + 1)..];
    }

    private static async Task<HttpStatusCode> PostAsync(HttpClient client, Update update)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, TelegramWebhookEndpointRouteBuilderExtensions.DefaultPattern)
        {
            Content = new StringContent(JsonSerializer.Serialize(update, JsonBotAPI.Options), System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.Add(TelegramWebhookEndpointRouteBuilderExtensions.SecretHeaderName, Secret);
        using var response = await client.SendAsync(request);
        return response.StatusCode;
    }

    private static Update Start(int updateId, string token) => Message(updateId, message => message.Text = "/start " + token);

    private static Update Contact(int updateId)
        => Message(updateId, message => message.Contact = new Contact { PhoneNumber = Phone, FirstName = "Lola", UserId = Chat });

    private static Update Message(int updateId, Action<Message> shape)
    {
        var message = new Message
        {
            Id = updateId,
            Date = DateTime.UtcNow,
            Chat = new Chat { Id = Chat, Type = ChatType.Private },
            From = new User { Id = Chat, IsBot = false, FirstName = "Lola", LanguageCode = "en" },
        };
        shape(message);
        return new Update { Id = updateId, Message = message };
    }

    private static void ConfigureIdentity(IdentityBuilder identity) => identity
        .AddSignIn()
        .AddTelegramCallbackHandler<BrokenButtonHandler>(BrokenAction)
        .AddPhoneSignIn(
            telegram =>
            {
                telegram.IsEnabled = true;
                telegram.BotToken = "123456:TEST-token";
                telegram.BotUserName = "Ocharo_Bot";
                telegram.WebhookSecret = Secret;
            },
            phones => phones.AllowedCountries = ["UZ"]);

    private static void ConfigureServices(IServiceCollection services, FakeTelegramBotClient bot, BoomHandler boom, ILoggerProvider? log = null)
    {
        if (log is not null)
            services.AddSingleton(log);

        services.AddOtpService(o => o.HashKey = "MDEyMzQ1Njc4OWFiY2RlZjAxMjM0NTY3ODlhYmNkZWY=");
        services.RemoveAll<ITelegramBotClient>();
        services.AddSingleton<ITelegramBotClient>(bot);
        services.AddSingleton<ITelegramLinkCompletionHandler>(boom);
        services.AddScoped<ITelegramLinkCompletionHandler, CodeThenFailHandler>();
    }

    private static AccountsHost CreateHost(FakeTelegramBotClient bot, BoomHandler boom, ILoggerProvider? log = null)
        => AccountsHost.Create(ConfigureIdentity, services: services => ConfigureServices(services, bot, boom, log));

    /// <summary>One more host over <paramref name="database"/>, as a second instance of the service would be: its own container, its own dispatcher.</summary>
    private static ServiceProvider BuildHost(IdentityTestDatabase database, FakeTelegramBotClient bot, BoomHandler boom, ILoggerProvider log)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        database.Register(services);
        ConfigureIdentity(services.AddUserAccounts());
        ConfigureServices(services, bot, boom, log);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }

    private static async Task<WebhookApp> StartWebhookAsync(FakeTelegramBotClient bot, BoomHandler boom)
    {
        var database = new IdentityTestDatabase();
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        database.Register(builder.Services);
        ConfigureIdentity(builder.Services.AddUserAccounts());
        ConfigureServices(builder.Services, bot, boom);
        var web = builder.Build();
        web.MapTelegramWebhook();
        try
        {
            await IdentityTestDatabase.MigrateAsync(web.Services);
            await web.StartAsync();
        }
        catch
        {
            await web.DisposeAsync();
            await database.DisposeAsync();
            throw;
        }

        return new WebhookApp(web, database);
    }

    [GeneratedRegex("[0-9]{6}")]
    private static partial Regex CodePatternCore();

    private static Regex CodePattern() => CodePatternCore();

    private sealed class WebhookApp(WebApplication web, IdentityTestDatabase database) : IAsyncDisposable
    {
        public WebApplication Web => web;

        public HttpClient CreateClient() => web.GetTestServer().CreateClient();

        public async ValueTask DisposeAsync()
        {
            await web.DisposeAsync();
            await database.DisposeAsync();
        }
    }

    /// <summary>A completion handler for its own purpose that fails once, or is cancelled once, when told to, can hold each completion for a while, and counts the completions.</summary>
    private sealed class BoomHandler : ITelegramLinkCompletionHandler
    {
        private int _completed;

        public string Purpose => BoomPurpose;

        public bool FailNext { get; set; }

        /// <summary>When set, the next completion cancels this source, as a caller that gives up does, and throws its cancellation.</summary>
        public CancellationTokenSource? CancelNext { get; set; }

        /// <summary>How long each completion holds its unit open before it succeeds.</summary>
        public TimeSpan Hold { get; init; }

        public int Completed => Volatile.Read(ref _completed);

        public async Task HandleAsync(TelegramLinkCompletion completion, CancellationToken cancellationToken = default)
        {
            if (CancelNext is { } caller)
            {
                CancelNext = null;
                await caller.CancelAsync();
                throw new OperationCanceledException(caller.Token);
            }

            if (FailNext)
            {
                FailNext = false;
                throw new InvalidOperationException("the completion failed");
            }

            if (Hold > TimeSpan.Zero)
                await Task.Delay(Hold, CancellationToken.None);

            Interlocked.Increment(ref _completed);
        }
    }

    /// <summary>A button action that always fails, as a handler with a bug does.</summary>
    private sealed class BrokenButtonHandler : ITelegramCallbackHandler
    {
        public Task<TelegramCallbackResult> HandleAsync(TelegramCallback callback, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("the button's action failed");
    }

    /// <summary>One logged entry's category, event id and level.</summary>
    private readonly record struct LogEntry(string Category, int Id, LogLevel Level);

    /// <summary>A logger provider that keeps the category, event id and level of every entry it is given.</summary>
    private sealed class EventLog : ILoggerProvider
    {
        private readonly ConcurrentQueue<LogEntry> _entries = new();

        public IReadOnlyList<LogEntry> Of<T>() => [.. _entries.Where(entry => entry.Category == typeof(T).FullName)];

        public ILogger CreateLogger(string categoryName) => new Sink(categoryName, _entries);

        public void Dispose()
        {
        }

        private sealed class Sink(string category, ConcurrentQueue<LogEntry> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
                => entries.Enqueue(new LogEntry(category, eventId.Id, logLevel));
        }
    }

    /// <summary>A completion handler that issues the person's code and then fails, as a step after the code would.</summary>
    private sealed class CodeThenFailHandler(UserPhoneSignInService signIn) : ITelegramLinkCompletionHandler
    {
        public string Purpose => CodeBoomPurpose;

        public async Task HandleAsync(TelegramLinkCompletion completion, CancellationToken cancellationToken = default)
        {
            await signIn.SendCodeAsync(completion.PhoneNumber, completion.ChatId, origin: null, completion.Culture, isKeyboardRemoved: false, cancellationToken);
            throw new InvalidOperationException("the step after the code failed");
        }
    }
}
