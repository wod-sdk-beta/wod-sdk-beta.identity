using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using WoD.Sdk.Beta.Be.Identity.Tests.BotModes;
using WoD.Sdk.Beta.Be.Identity.Telegram;
using WoD.Sdk.Beta.Be.Jobs.Core.Leases;

namespace WoD.Sdk.Beta.Be.Identity.Tests.TelegramPolling;

/// <summary>
/// Polling reads one bot's updates from one host at a time (ID1-13): a host that does not hold the single-runner lease stands by
/// and never calls <c>getUpdates</c>, and a host with no lease registered polls as before.
/// </summary>
public sealed class TelegramPollingLeaseTests
{
    [Fact]
    public async Task Polling_ShouldStandBy_WhenAnotherHostHoldsTheLease()
    {
        var lease = new RecordingLease(isHeld: false);
        using var host = TelegramTestHost.Create(bot => bot.UpdateMode = TelegramUpdateMode.Polling, environment: "Development", services: services => services.AddSingleton<ISingleRunnerLease>(lease));
        host.Bot.Enqueue(BareStart(updateId: 50, chatId: 901));
        var polling = host.Service<TelegramPollingService>();

        await polling.StartAsync(CancellationToken.None);
        await TelegramTestHost.EventuallyAsync(() => lease.Asked >= 3);
        await polling.StopAsync(CancellationToken.None);

        host.Bot.Polls.Should().BeEmpty("another host holds the lease, so this one never calls getUpdates");
        host.Bot.Sent.Should().BeEmpty();
        lease.Names.Should().OnlyContain(name => name == "identity-telegram-polling");
        host.Log.Entries.Where(e => e.Message.Contains("standing by")).Should().ContainSingle("the standby is logged once, not once per check");
    }

    [Fact]
    public async Task Polling_ShouldPoll_WhenNoLeaseIsRegistered()
    {
        using var host = TelegramTestHost.Create(bot => bot.UpdateMode = TelegramUpdateMode.Polling, environment: "Development");
        host.Bot.Enqueue(BareStart(updateId: 60, chatId: 902));
        var polling = host.Service<TelegramPollingService>();

        await polling.StartAsync(CancellationToken.None);
        await TelegramTestHost.EventuallyAsync(() => host.Bot.Sent.Count == 1 && host.Bot.PendingCount == 0);
        await polling.StopAsync(CancellationToken.None);

        host.Bot.Sent.Single().ChatId.Identifier.Should().Be(902, "with no lease registered the host polls on its own");
    }

    private static Update BareStart(int updateId, long chatId) => new()
    {
        Id = updateId,
        Message = new Message
        {
            Id = updateId,
            Date = DateTime.UtcNow,
            Chat = new Chat { Id = chatId, Type = ChatType.Private },
            From = new User { Id = chatId, IsBot = false, FirstName = "Lola", LanguageCode = "en" },
            Text = "/start",
        },
    };

    /// <summary>A lease that answers a fixed yes or no and keeps the names it was asked for.</summary>
    private sealed class RecordingLease(bool isHeld) : ISingleRunnerLease
    {
        private int _asked;

        public List<string> Names { get; } = [];

        public int Asked => Volatile.Read(ref _asked);

        public ValueTask<bool> TryHoldAsync(string name, CancellationToken cancellationToken = default)
        {
            lock (Names)
                Names.Add(name);
            Interlocked.Increment(ref _asked);
            return ValueTask.FromResult(isHeld);
        }

        public ValueTask ReleaseAsync(string name, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }
}
