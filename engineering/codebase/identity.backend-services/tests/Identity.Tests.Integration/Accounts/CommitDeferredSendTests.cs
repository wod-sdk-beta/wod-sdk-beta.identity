using System.Collections.Concurrent;
using System.Globalization;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;
using WoD.Sdk.Beta.Be.Caching.Core;
using WoD.Sdk.Beta.Be.Data.EntityFrameworkCore.Transactions;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Core.Invitations;
using WoD.Sdk.Beta.Be.Identity.Core.Organizations;
using WoD.Sdk.Beta.Be.Identity.Core.PhoneSignIn;
using WoD.Sdk.Beta.Be.Identity.Core.Phones;
using WoD.Sdk.Beta.Be.Identity.Core.Roles;
using WoD.Sdk.Beta.Be.Identity.Core.SignIn;
using WoD.Sdk.Beta.Be.Identity.Otp;
using WoD.Sdk.Beta.Be.Identity.Otp.Models;
using WoD.Sdk.Beta.Be.Identity.Telegram;
using WoD.Sdk.Beta.Be.Identity.Tests.PhoneSignIn;

namespace WoD.Sdk.Beta.Be.Identity.Tests.Accounts;

/// <summary>
/// A send inside a library data unit waits for its commit (ID1-12): a rolled-back step never sends a code or a bot reply, and a
/// send outside a unit goes at once, as it always did.
/// </summary>
public sealed class CommitDeferredSendTests
{
    private const string Phone = "+998901234567";
    private const long ChatId = 4242;
    private const string RevokeAction = "test.revoke";

    [Fact]
    public async Task CodeSend_ShouldWaitForTheCommit_InsideAUnit()
    {
        var channel = new RecordingChannel();
        await using var host = CreateHost(channel, new FakeTelegramBotClient());
        await using var scope = host.Scope();
        var context = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var signIn = scope.ServiceProvider.GetRequiredService<UserPhoneSignInService>();
        PhoneSignInResult? inside = null;
        int sentBeforeCommit = -1;

        await context.InTransactionAsync(async token =>
        {
            inside = await signIn.SendCodeAsync(Phone, ChatId, origin: null, CultureInfo.InvariantCulture, isKeyboardRemoved: false, token);
            sentBeforeCommit = channel.Sent.Count;
        });

        sentBeforeCommit.Should().Be(0, "a code goes out only once the row that holds it is committed");
        inside!.Status.Should().Be(PhoneSignInStatus.CodeSent);
        channel.Sent.Should().ContainSingle(envelope => envelope.DeliveryAddress == ChatId.ToString(CultureInfo.InvariantCulture), "the commit released the send");
    }

    [Fact]
    public async Task CodeSend_ShouldNeverHappen_WhenTheUnitRollsBack()
    {
        var channel = new RecordingChannel();
        await using var host = CreateHost(channel, new FakeTelegramBotClient());
        await using var scope = host.Scope();
        var context = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var signIn = scope.ServiceProvider.GetRequiredService<UserPhoneSignInService>();

        var failing = () => context.InTransactionAsync(async token =>
        {
            (await signIn.SendCodeAsync(Phone, ChatId, origin: null, CultureInfo.InvariantCulture, isKeyboardRemoved: false, token)).Status.Should().Be(PhoneSignInStatus.CodeSent);
            throw new InvalidOperationException("the step after the code failed");
        });

        await failing.Should().ThrowAsync<InvalidOperationException>();
        channel.Sent.Should().BeEmpty("the code was rolled back, so the person is never told one");
        await using var check = host.Scope();
        (await check.ServiceProvider.GetRequiredService<IdentityDbContext>().Set<IdentityOtpCodeEntity>().CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task CodeSend_ShouldStillAnswerLinkRequired_OutsideAUnit()
    {
        var channel = new RecordingChannel { Refuses = true };
        await using var host = CreateHost(channel, new FakeTelegramBotClient());
        await using var scope = host.Scope();
        var signIn = scope.ServiceProvider.GetRequiredService<UserPhoneSignInService>();

        var result = await signIn.SendCodeAsync(Phone, ChatId, origin: null, CultureInfo.InvariantCulture, isKeyboardRemoved: false);

        result.Status.Should().Be(PhoneSignInStatus.LinkRequired, "the chat refused the code");
        channel.Sent.Should().ContainSingle("outside a unit the send goes out inline");
        await using var check = host.Scope();
        var now = host.Time.GetUtcNow();
        (await check.ServiceProvider.GetRequiredService<IdentityDbContext>().Set<IdentityOtpCodeEntity>().CountAsync(code => code.ConsumedAt == null && code.ExpiresAt > now))
            .Should().Be(0, "a code the person never saw is discarded");
    }

    [Fact]
    public async Task CodeSend_ShouldDiscardTheCode_WhenTheChatRefusesItAfterTheCommit()
    {
        var channel = new RecordingChannel { Refuses = true };
        await using var host = CreateHost(channel, new FakeTelegramBotClient());
        await using var scope = host.Scope();
        var context = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var signIn = scope.ServiceProvider.GetRequiredService<UserPhoneSignInService>();
        PhoneSignInResult? inside = null;

        await context.InTransactionAsync(async token =>
            inside = await signIn.SendCodeAsync(Phone, ChatId, origin: null, CultureInfo.InvariantCulture, isKeyboardRemoved: false, token));

        inside!.Status.Should().Be(PhoneSignInStatus.CodeSent, "inside a unit the refusal comes after the answer");
        channel.Sent.Should().ContainSingle();
        await using var check = host.Scope();
        var now = host.Time.GetUtcNow();
        (await check.ServiceProvider.GetRequiredService<IdentityDbContext>().Set<IdentityOtpCodeEntity>().CountAsync(code => code.ConsumedAt == null && code.ExpiresAt > now))
            .Should().Be(0, "the refused code is discarded after the commit");
    }

    [Fact]
    public async Task Reply_ShouldWaitForTheCommit_AndNeverHappenOnRollback()
    {
        var bot = new FakeTelegramBotClient();
        await using var host = CreateHost(new RecordingChannel(), bot);
        await using var scope = host.Scope();
        var context = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var replier = scope.ServiceProvider.GetRequiredService<TelegramBotReplier>();
        int sentBeforeCommit = -1;

        await context.InTransactionAsync(async token =>
        {
            await replier.ReplyAsync(ChatId, TelegramBotMessageKeyConstants.Welcome, CultureInfo.InvariantCulture, null, token);
            sentBeforeCommit = bot.Sent.Count;
        });
        sentBeforeCommit.Should().Be(0, "a bot reply goes out only once its unit commits");
        bot.Sent.Should().ContainSingle();

        var failing = () => context.InTransactionAsync(async token =>
        {
            await replier.ReplyAsync(ChatId, TelegramBotMessageKeyConstants.SignUpDone, CultureInfo.InvariantCulture, null, token);
            throw new InvalidOperationException("the step after the reply failed");
        });
        await failing.Should().ThrowAsync<InvalidOperationException>();
        bot.Sent.Should().ContainSingle("a rolled-back step sends no reply");

        await replier.ReplyAsync(ChatId, TelegramBotMessageKeyConstants.Welcome, CultureInfo.InvariantCulture, null);
        bot.Sent.Should().HaveCount(2, "outside a unit the reply goes at once");
    }

    [Fact]
    public async Task CallbackReply_ShouldWaitForTheCommit_AndNeverHappenOnRollback()
    {
        var bot = new FakeTelegramBotClient();
        await using var host = CreateHost(new RecordingChannel(), bot);
        var person = (await host.CreateUserAsync("subject")).Id;
        var committed = await NoticeAsync(host, bot, person, "notice-committed");
        var rolledBack = await NoticeAsync(host, bot, person, "notice-rolled-back");
        var outside = await NoticeAsync(host, bot, person, "notice-outside");
        await using var scope = host.Scope();
        var context = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var router = scope.ServiceProvider.GetRequiredService<TelegramCallbackRouter>();
        int sentBeforeCommit = -1;

        await context.InTransactionAsync(async token =>
        {
            await router.RouteAsync(Press(committed, "q1"), token);
            sentBeforeCommit = bot.Answers.Count + bot.TextEdits.Count;
        });
        sentBeforeCommit.Should().Be(0, "the answer and the notice's edit go out only once the press's unit commits");
        bot.Answers.Should().ContainSingle(answer => answer.CallbackQueryId == "q1");
        bot.TextEdits.Should().ContainSingle();

        var failing = () => context.InTransactionAsync(async token =>
        {
            await router.RouteAsync(Press(rolledBack, "q2"), token);
            throw new InvalidOperationException("the step after the press failed");
        });
        await failing.Should().ThrowAsync<InvalidOperationException>();
        bot.Answers.Should().ContainSingle("a rolled-back press answers nothing");
        bot.TextEdits.Should().ContainSingle("a rolled-back press edits nothing");

        await router.RouteAsync(Press(outside, "q3"));
        bot.Answers.Should().HaveCount(2, "outside a unit the answer goes at once");
        bot.TextEdits.Should().HaveCount(2);
    }

    [Fact]
    public async Task CodeSend_ShouldLogAndLeaveTheCode_WhenTheHookSendThrows()
    {
        var channel = new RecordingChannel { Throws = true };
        var log = new EventLog();
        await using var host = CreateHost(channel, new FakeTelegramBotClient(), log);
        await using var scope = host.Scope();
        var context = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var signIn = scope.ServiceProvider.GetRequiredService<UserPhoneSignInService>();
        PhoneSignInResult? inside = null;

        await context.InTransactionAsync(async token =>
            inside = await signIn.SendCodeAsync(Phone, ChatId, origin: null, CultureInfo.InvariantCulture, isKeyboardRemoved: false, token));

        inside!.Status.Should().Be(PhoneSignInStatus.CodeSent, "inside a unit the answer comes before the send");
        channel.Sent.Should().ContainSingle("the hook tried the send after the commit");
        log.EventIds.Should().Contain(3306, "the throwing send is logged as a failed commit hook");
        await using var check = host.Scope();
        var now = host.Time.GetUtcNow();
        (await check.ServiceProvider.GetRequiredService<IdentityDbContext>().Set<IdentityOtpCodeEntity>().CountAsync(code => code.ConsumedAt == null && code.ExpiresAt > now))
            .Should().Be(1, "a send that threw is not a refusal: the committed code is left for a new request to replace");
    }

    [Fact]
    public async Task CodeSend_ShouldNeverHappen_WhenAKeptInnerUnitsOuterUnitRollsBack()
    {
        var channel = new RecordingChannel();
        await using var host = CreateHost(channel, new FakeTelegramBotClient());
        var invitation = await InvitationRedemptionUnitTests.InvitationForAsync(host, Phone, email: null);
        await using var scope = host.Scope();
        var context = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var invitations = scope.ServiceProvider.GetRequiredService<InvitationService>();
        var signIn = scope.ServiceProvider.GetRequiredService<UserPhoneSignInService>();
        (PhoneSignInResult Step, IdentityResult? Redemption)? inner = null;
        int sentInside = -1;

        var failing = () => context.InTransactionAsync(async token =>
        {
            // The step signs nobody up, so the redemption unit is kept and hands its send to the outer unit.
            inner = await invitations.RedeemWithAsync(
                invitation,
                step => signIn.SendCodeAsync(Phone, ChatId, origin: null, CultureInfo.InvariantCulture, isKeyboardRemoved: false, step),
                _ => null,
                token);
            sentInside = channel.Sent.Count;
            throw new InvalidOperationException("the outer step failed after the redemption");
        });

        await failing.Should().ThrowAsync<InvalidOperationException>();
        inner!.Value.Step.Status.Should().Be(PhoneSignInStatus.CodeSent);
        inner.Value.Redemption.Should().BeNull();
        sentInside.Should().Be(0);
        channel.Sent.Should().BeEmpty("the kept unit's send now waits for the outer unit, which rolled back");
        await using var check = host.Scope();
        (await check.ServiceProvider.GetRequiredService<IdentityDbContext>().Set<IdentityOtpCodeEntity>().CountAsync()).Should().Be(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Reply_ShouldLogAndDropTheReply_WhenTheBotOutlastsTheHookBudget(bool isInsideUnit)
    {
        // The hook budget is 5 s and belongs to the be sdk: a slower Telegram loses the reply, inside a unit or not, and the
        // failure is logged (event 3306); without the budget this send would never return.
        var bot = new FakeTelegramBotClient { Stall = token => Task.Delay(Timeout.InfiniteTimeSpan, token) };
        var log = new EventLog();
        await using var host = CreateHost(new RecordingChannel(), bot, log);
        await using var scope = host.Scope();
        var context = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var replier = scope.ServiceProvider.GetRequiredService<TelegramBotReplier>();

        var reply = isInsideUnit
            ? context.InTransactionAsync(token => replier.ReplyAsync(ChatId, TelegramBotMessageKeyConstants.Welcome, CultureInfo.InvariantCulture, null, token))
            : replier.ReplyAsync(ChatId, TelegramBotMessageKeyConstants.Welcome, CultureInfo.InvariantCulture);
        await reply.WaitAsync(TimeSpan.FromSeconds(30));

        bot.Sent.Should().BeEmpty("a reply slower than the budget is dropped");
        log.EventIds.Should().Contain(3306, "the dropped reply is logged as a failed commit hook");
    }

    [Theory]
    [InlineData("reply")]
    [InlineData("code")]
    [InlineData("eviction")]
    public async Task Send_ShouldThrowInvalidOperation_InsideATransactionBegunByHand(string send)
    {
        var channel = new RecordingChannel();
        var bot = new FakeTelegramBotClient();
        var cache = new SilentCache();
        await using var host = CreateHost(channel, bot, cache: cache);
        var subject = await host.CreateUserAsync("subject");
        await using (var seed = host.Scope())
            (await seed.ServiceProvider.GetRequiredService<RoleService>().CreateAsync(new IdentityRoleEntity { Name = "editor" })).IsSuccess.Should().BeTrue();
        await using var scope = host.Scope();
        var context = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var services = scope.ServiceProvider;
        await using var transaction = await context.Database.BeginTransactionAsync();

        // The commit of a transaction begun outside the sdk cannot be observed, so a send that must wait for it refuses to go.
        Func<Task> act = send switch
        {
            "reply" => () => services.GetRequiredService<TelegramBotReplier>().ReplyAsync(ChatId, TelegramBotMessageKeyConstants.Welcome, CultureInfo.InvariantCulture),
            "code" => () => services.GetRequiredService<UserPhoneSignInService>().SendCodeAsync(Phone, ChatId, origin: null, CultureInfo.InvariantCulture, isKeyboardRemoved: false),
            "eviction" => () => services.GetRequiredService<UserRoleService>().AddToRoleAsync(subject, "editor"),
            _ => throw new ArgumentOutOfRangeException(nameof(send), send, "Unknown send."),
        };

        await act.Should().ThrowAsync<InvalidOperationException>();
        bot.Sent.Should().BeEmpty();
        channel.Sent.Should().BeEmpty();
        cache.Evictions.Should().Be(0);
    }

    /// <summary>Sends a notice of <paramref name="kind"/> with one revoke button to <see cref="ChatId"/>, returning the button's callback data.</summary>
    private static async Task<string> NoticeAsync(AccountsHost host, FakeTelegramBotClient bot, Guid person, string kind)
    {
        await using var scope = host.Scope();
        var result = await scope.ServiceProvider.GetRequiredService<ITelegramNoticeSender>().SendAsync(new TelegramNotice
        {
            Kind = kind,
            UserId = person,
            ChatId = ChatId,
            Text = "A notice with a button.",
            Buttons = [new TelegramNoticeButton { Label = "Revoke", Action = RevokeAction, Payload = kind, AllowedTelegramUserId = ChatId }],
        });
        result.IsSent.Should().BeTrue();
        return ((InlineKeyboardMarkup)bot.Sent.Last().ReplyMarkup!).InlineKeyboard.Single().Single().CallbackData!;
    }

    private static CallbackQuery Press(string data, string queryId) => new()
    {
        Id = queryId,
        From = new User { Id = ChatId, IsBot = false, FirstName = "Lola", LanguageCode = "en" },
        ChatInstance = "chat-instance",
        Data = data,
    };

    /// <summary>A stand-in for a button's action: it edits the notice's text.</summary>
    private sealed class RevokeHandler : ITelegramCallbackHandler
    {
        public Task<TelegramCallbackResult> HandleAsync(TelegramCallback callback, CancellationToken cancellationToken = default)
            => Task.FromResult(new TelegramCallbackResult { MessageText = "Revoked", AnswerText = "Done" });
    }

    private static AccountsHost CreateHost(RecordingChannel channel, FakeTelegramBotClient bot, ILoggerProvider? log = null, ICacheRepository? cache = null) => AccountsHost.Create(
        identity => identity
            .AddSignIn()
            .AddRoles()
            .AddOrganizations(o => o.Roles["editor"] = ["content:edit"])
            .AddInvitations(o => o.LinkTemplate = "https://id.example.test/sign-up?invitation={token}")
            .AddTelegramCallbackHandler<RevokeHandler>(RevokeAction)
            .AddPhoneSignIn(
                telegram =>
                {
                    telegram.IsEnabled = true;
                    telegram.BotToken = "123456:TEST-token";
                    telegram.BotUserName = "Ocharo_Bot";
                    telegram.WebhookSecret = "hook-secret";
                },
                phones => phones.AllowedCountries = ["UZ"]),
        services: services =>
        {
            services.AddOtpService(o => o.HashKey = "MDEyMzQ1Njc4OWFiY2RlZjAxMjM0NTY3ODlhYmNkZWY=");
            services.RemoveAll<ITelegramBotClient>();
            services.AddSingleton<ITelegramBotClient>(bot);
            services.Replace(ServiceDescriptor.Singleton<IOtpDeliveryHandlerFactory>(new RecordingChannels(channel)));
            if (log is not null)
                services.AddSingleton(log);
            if (cache is not null)
                services.AddSingleton(cache);
        });

    /// <summary>A logger provider that keeps the id of every event it is given.</summary>
    private sealed class EventLog : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<int> EventIds { get; } = new();

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => EventIds.Enqueue(eventId.Id);

        public void Dispose()
        {
        }
    }

    /// <summary>A cache that stores nothing and counts its evictions.</summary>
    private sealed class SilentCache : ICacheRepository
    {
        private int _evictions;

        public int Evictions => _evictions;

        public ValueTask RemoveByTagAsync(string tag, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _evictions);
            return ValueTask.CompletedTask;
        }

        public ValueTask<T> GetOrCreateAsync<T>(string key, Func<CancellationToken, ValueTask<T>> factory, CacheEntryOptions? options = null, CancellationToken cancellationToken = default)
            => factory(cancellationToken);

        public ValueTask SetAsync<T>(string key, T value, CacheEntryOptions? options = null, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask RemoveAsync(string key, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>An OTP delivery handler that keeps every envelope, and refuses them all when <see cref="Refuses"/>.</summary>
    private sealed class RecordingChannel : IOtpDeliveryHandler
    {
        public ConcurrentQueue<OtpDeliveryEnvelopeModel> Sent { get; } = new();

        public bool Refuses { get; init; }

        /// <summary>Whether the send throws, as a channel does when its transport fails.</summary>
        public bool Throws { get; init; }

        public Task<OtpDeliveryResult> SendAsync(OtpDeliveryEnvelopeModel envelope, CancellationToken cancellationToken = default)
        {
            Sent.Enqueue(envelope);
            if (Throws)
                throw new InvalidOperationException("the channel's transport failed");

            return Task.FromResult(new OtpDeliveryResult { IsSuccess = !Refuses, FailureReason = Refuses ? "chat refused" : null });
        }
    }

    private sealed class RecordingChannels(RecordingChannel channel) : IOtpDeliveryHandlerFactory
    {
        public IOtpDeliveryHandler? Create(string name) => channel;
    }
}
