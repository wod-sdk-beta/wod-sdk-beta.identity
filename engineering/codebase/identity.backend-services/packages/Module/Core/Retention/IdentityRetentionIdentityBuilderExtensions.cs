using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using WoD.Sdk.Beta.Be.Foundation.Options;
using WoD.Sdk.Beta.Be.Jobs.Core;
using WoD.Sdk.Beta.Be.Jobs.Core.Leases;

namespace WoD.Sdk.Beta.Be.Identity.Core.Retention;

/// <summary>Opts the retention jobs into an identity registration.</summary>
public static class IdentityRetentionIdentityBuilderExtensions
{
    private static readonly TimeSpan MaxOtpInterval = TimeSpan.FromMinutes(15);

    /// <summary>
    /// Registers <see cref="IdentityRetentionOptions"/> and one periodic job per growing table: refresh tokens, one-time codes,
    /// sessions, device confirmations, sign-up requests, Telegram start links and the handled Telegram update ids. <c>AddUserAccounts</c> calls it, so the jobs are
    /// on by default; a second call only adds its <paramref name="configure"/>.
    /// </summary>
    /// <param name="builder">The identity builder.</param>
    /// <param name="configure">Optional windows and batch limits; the host section <c>Identity:Retention</c> is applied last.</param>
    public static IdentityBuilder AddIdentityRetention(this IdentityBuilder builder, Action<IdentityRetentionOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var services = builder.Services;

        services.AddModuleOptions(
            IdentityRetentionOptions.SectionName,
            configure,
            options => options
                .Validate(o => o.BatchSize > 0, "IdentityRetentionOptions.BatchSize must be positive.")
                .Validate(o => o.MaxBatchesPerPass > 0, "IdentityRetentionOptions.MaxBatchesPerPass must be positive.")
                .Validate(o => o.RefreshTokenGrace > TimeSpan.Zero, "IdentityRetentionOptions.RefreshTokenGrace must be positive.")
                .Validate(o => o.EndedSessionRetention > TimeSpan.Zero, "IdentityRetentionOptions.EndedSessionRetention must be positive.")
                .Validate(o => o.DeviceConfirmationRetention > TimeSpan.Zero, "IdentityRetentionOptions.DeviceConfirmationRetention must be positive.")
                .Validate(o => o.SignUpRequestRetention > TimeSpan.Zero, "IdentityRetentionOptions.SignUpRequestRetention must be positive.")
                .Validate(o => o.TelegramLinkRequestRetention > TimeSpan.Zero, "IdentityRetentionOptions.TelegramLinkRequestRetention must be positive.")
                .Validate(o => o.TelegramUpdateRetention > TimeSpan.Zero, "IdentityRetentionOptions.TelegramUpdateRetention must be positive."));
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddScoped<IdentityRetentionSweeper>();

        AddJob(services, "identity-retention-refresh-tokens", (sweeper, token) => sweeper.DeleteRefreshTokensAsync(token), interval => interval);
        AddJob(services, "identity-retention-otp-codes", (sweeper, token) => sweeper.DeleteOtpCodesAsync(token), interval => interval > TimeSpan.Zero && interval > MaxOtpInterval ? MaxOtpInterval : interval);
        AddJob(services, "identity-retention-sessions", (sweeper, token) => sweeper.DeleteSessionsAsync(token), interval => interval);
        AddJob(services, "identity-retention-device-confirmations", (sweeper, token) => sweeper.DeleteDeviceConfirmationsAsync(token), interval => interval);
        AddJob(services, "identity-retention-sign-up-requests", (sweeper, token) => sweeper.DeleteSignUpRequestsAsync(token), interval => interval);
        AddJob(services, "identity-retention-telegram-link-requests", (sweeper, token) => sweeper.DeleteTelegramLinkRequestsAsync(token), interval => interval);
        AddJob(services, "identity-retention-telegram-updates", (sweeper, token) => sweeper.DeleteTelegramUpdatesAsync(token), interval => interval);
        return builder;
    }

    /// <summary>Takes the single-runner lease for a job when the host registered one, so a host with a lease gets one runner without opting in per job.</summary>
    /// <param name="job">The job's options.</param>
    /// <param name="provider">The root provider.</param>
    internal static void UseSingleRunnerWhenLeased(PeriodicJobOptions job, IServiceProvider provider)
        => job.SingleRunner = provider.GetService<ISingleRunnerLease>() is not null;

    private static void AddJob(IServiceCollection services, string name, Func<IdentityRetentionSweeper, CancellationToken, Task> pass, Func<TimeSpan, TimeSpan> interval)
    {
        if (!RetentionJobMarker.TryMark(services, name))
            return;

        services.AddPeriodicJob<IdentityRetentionSweeper>(
            name,
            pass,
            (job, provider) =>
            {
                job.Interval = interval(provider.GetRequiredService<IOptionsMonitor<IdentityRetentionOptions>>().CurrentValue.Interval);
                job.Cadence = PeriodicJobCadence.FixedDelay;
                job.InitialDelay = TimeSpan.FromMinutes(1);
                job.PassTimeout = TimeSpan.FromMinutes(5);
                UseSingleRunnerWhenLeased(job, provider);
            });
    }
}
