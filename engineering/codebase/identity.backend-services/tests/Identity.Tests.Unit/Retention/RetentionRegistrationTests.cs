using AwesomeAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Core.Retention;
using WoD.Sdk.Beta.Be.Identity.Core.SignInLog;
using WoD.Sdk.Beta.Be.Identity.Telegram;
using WoD.Sdk.Beta.Be.Jobs.Core;
using WoD.Sdk.Beta.Be.Jobs.Core.Leases;

namespace WoD.Sdk.Beta.Be.Identity.Tests.Retention;

/// <summary>The retention jobs (ID1-16): which jobs each registration adds, that a second call adds none, and when they take the single-runner lease.</summary>
public sealed class RetentionRegistrationTests
{
    private static readonly string[] CoreJobs =
    [
        "identity-retention-refresh-tokens",
        "identity-retention-otp-codes",
        "identity-retention-sessions",
        "identity-retention-device-confirmations",
        "identity-retention-sign-up-requests",
        "identity-retention-telegram-link-requests",
        "identity-retention-telegram-updates",
    ];

    private static readonly string[] AllJobs = [.. CoreJobs, "identity-sign-in-log-cleanup", "identity-telegram-sweep"];

    [Fact]
    public void AddUserAccounts_ShouldRegisterEveryRetentionJob()
    {
        var services = new ServiceCollection();
        services.AddUserAccounts();
        JobNames(services).Should().BeEquivalentTo(CoreJobs);

        var all = new ServiceCollection();
        all.AddUserAccounts().AddSignInLog().AddTelegramLinks();
        JobNames(all).Should().BeEquivalentTo(AllJobs);
    }

    [Fact]
    public void AddIdentityRetention_ShouldBeSafeToCallTwice()
    {
        var services = new ServiceCollection();
        var builder = services.AddUserAccounts();

        var again = () => builder.AddIdentityRetention(o => o.BatchSize = 10).AddIdentityRetention().AddSignInLog().AddSignInLog().AddTelegramLinks().AddTelegramLinks();

        again.Should().NotThrow();
        JobNames(services).Should().BeEquivalentTo(AllJobs).And.OnlyHaveUniqueItems();
    }

    [Fact]
    public void RetentionJobs_ShouldRunSingle_WhenTheHostRegistersALease()
    {
        var withLease = Build(lease: true);
        var without = Build(lease: false);

        foreach (var name in AllJobs)
        {
            withLease.GetRequiredService<IOptionsMonitor<PeriodicJobOptions>>().Get(name).SingleRunner.Should().BeTrue(name);
            without.GetRequiredService<IOptionsMonitor<PeriodicJobOptions>>().Get(name).SingleRunner.Should().BeFalse(name);
        }
    }

    [Fact]
    public void RetentionJobs_ShouldRunOnTheirIntervals_AndStayOffAtZero()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddUserAccounts().AddIdentityRetention(o => o.Interval = TimeSpan.Zero);
        using var provider = services.BuildServiceProvider();
        var jobs = provider.GetRequiredService<IOptionsMonitor<PeriodicJobOptions>>();

        foreach (var name in CoreJobs)
            jobs.Get(name).Interval.Should().BeLessThanOrEqualTo(TimeSpan.Zero, name);

        var defaults = new ServiceCollection();
        defaults.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        defaults.AddUserAccounts();
        using var defaultProvider = defaults.BuildServiceProvider();
        var defaultJobs = defaultProvider.GetRequiredService<IOptionsMonitor<PeriodicJobOptions>>();
        defaultJobs.Get("identity-retention-refresh-tokens").Interval.Should().Be(TimeSpan.FromHours(1));
        defaultJobs.Get("identity-retention-otp-codes").Interval.Should().Be(TimeSpan.FromMinutes(15));
    }

    [Fact]
    public void SignInLogJob_ShouldRunAtAFixedRate()
    {
        using var provider = Build(lease: false);

        provider.GetRequiredService<IOptionsMonitor<PeriodicJobOptions>>().Get("identity-sign-in-log-cleanup").Cadence
            .Should().Be(PeriodicJobCadence.FixedRate);
    }

    [Fact]
    public void TelegramSweepJob_ShouldWaitOneIntervalBeforeItsFirstPass()
    {
        using var provider = Build(lease: false);

        var job = provider.GetRequiredService<IOptionsMonitor<PeriodicJobOptions>>().Get("identity-telegram-sweep");

        job.Interval.Should().BeGreaterThan(TimeSpan.Zero);
        job.InitialDelay.Should().Be(job.Interval);
    }

    private static ServiceProvider Build(bool lease)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        if (lease)
            services.AddSingleton<ISingleRunnerLease, AlwaysHeldLease>();

        services.AddUserAccounts().AddSignInLog().AddTelegramLinks();
        return services.BuildServiceProvider();
    }

    private static string[] JobNames(IServiceCollection services) => services
        .Where(descriptor => descriptor.ServiceType.Name == "PeriodicJobName")
        .Select(descriptor => (string)descriptor.ImplementationInstance!.GetType().GetProperty("Value")!.GetValue(descriptor.ImplementationInstance)!)
        .ToArray();

    private sealed class AlwaysHeldLease : ISingleRunnerLease
    {
        public ValueTask<bool> TryHoldAsync(string name, CancellationToken cancellationToken = default) => ValueTask.FromResult(true);

        public ValueTask ReleaseAsync(string name, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }
}
