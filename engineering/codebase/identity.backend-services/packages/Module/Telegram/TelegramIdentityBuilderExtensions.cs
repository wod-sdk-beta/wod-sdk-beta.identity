using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Telegram.Bot;
using WoD.Sdk.Beta.Be.Foundation.Options;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Core.Channels;
using WoD.Sdk.Beta.Be.Identity.Core.PersonalData;
using WoD.Sdk.Beta.Be.Identity.Core.Retention;
using WoD.Sdk.Beta.Be.Identity.Notices;
using WoD.Sdk.Beta.Be.Identity.Otp.Telegram;
using WoD.Sdk.Beta.Be.Jobs.Core;

namespace WoD.Sdk.Beta.Be.Identity.Telegram;

/// <summary>Opts the instance's own Telegram bot into an identity registration.</summary>
public static class TelegramIdentityBuilderExtensions
{
    private const string SweepJobName = "identity-telegram-sweep";

    /// <summary>
    /// Registers the bot: <see cref="TelegramBotOptions"/> from <paramref name="configure"/>, then the host section
    /// <c>Identity:Telegram</c>, checked at boot; the bot client over <see cref="TelegramBotOptions.BotToken"/> unless one is
    /// registered already; the <c>telegram</c> OTP channel; the links over <see cref="IdentityDbContext"/>, the start links,
    /// the pending link changes (<see cref="TelegramLinkChangeService"/>) and the <see cref="TelegramUpdateHandler"/> both
    /// update modes feed; the linked chat as a verified channel
    /// (<see cref="TelegramVerifiedChannelSource"/>); the message ledger (<see cref="ITelegramMessageLedger"/>), which records
    /// every code the <c>telegram</c> channel sends and every notice of <see cref="ITelegramNoticeSender"/>, the button
    /// presses' <see cref="TelegramCallbackRouter"/>, and the periodic job <c>identity-telegram-sweep</c>, which cleans up due
    /// messages each minute while the bot is on; and the two update services, which each act only in their own
    /// <see cref="TelegramBotOptions.UpdateMode"/>: <see cref="TelegramPollingService"/> and, on a deployed boot,
    /// <see cref="TelegramWebhookRegistrationService"/>, with the <c>identity-telegram</c> health check that reports Degraded when it could not register; and people's mutes of app notices (<see cref="IAppNoticeRepository"/>),
    /// set by <c>/stop</c> or a notice's mute button and lifted by a bare <c>/start</c>. Map the webhook with
    /// <c>MapTelegramWebhook</c>; register button actions with <see cref="AddTelegramCallbackHandler{THandler}"/>; send app
    /// notices with <see cref="AppNoticeIdentityBuilderExtensions.AddAppNotices"/>.
    /// </summary>
    /// <param name="builder">The identity builder.</param>
    /// <param name="configure">The switch, the bot, the webhook secret, the link and notice lifetimes and the wording.</param>
    public static IdentityBuilder AddTelegramLinks(this IdentityBuilder builder, Action<TelegramBotOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var services = builder.Services;
        services.AddModuleOptions(TelegramBotOptions.SectionName, configure);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<TelegramBotOptions>, TelegramBotOptionsValidator>());
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<ITelegramBotClient>(provider => new TelegramBotClient(
            provider.GetRequiredService<IOptionsMonitor<TelegramBotOptions>>().CurrentValue.BotToken
                ?? throw new InvalidOperationException($"{TelegramBotOptions.SectionName}:{nameof(TelegramBotOptions.BotToken)} is required to reach the bot.")));
        services.AddTelegramOtpDelivery();
        services.TryAddScoped<ITelegramLinkRepository, EfTelegramLinkRepository>();
        services.TryAddScoped<TelegramLinkService>();
        services.TryAddScoped<TelegramLinkChangeService>();
        services.TryAddSingleton<TelegramBotMessages>();
        services.TryAddScoped<TelegramBotReplier>();
        services.TryAddScoped<TelegramUpdateHandler>();
        services.TryAddSingleton<TelegramUpdateDispatcher>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAccountDeletionHandler, TelegramLinkDeletionHandler>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IUserVerifiedChannelSource, TelegramVerifiedChannelSource>());
        services.TryAddScoped<ITelegramMessageLedger, EfTelegramMessageLedger>();
        services.TryAddScoped<ITelegramCodeMessageRecorder, TelegramCodeMessageRecorder>();
        services.TryAddScoped<ITelegramNoticeSender, TelegramNoticeSender>();
        services.TryAddScoped<TelegramCallbackRouter>();
        services.TryAddScoped<TelegramMessageSweeper>();
        services.TryAddSingleton<TelegramMessageSweepSchedule>();
        services.TryAddSingleton<TelegramPollingSchedule>();
        if (!services.Any(descriptor => descriptor.ServiceType == typeof(TelegramWebhookStatus)))
        {
            services.AddSingleton<TelegramWebhookStatus>();
            services.AddHealthChecks().AddCheck<TelegramWebhookHealthCheck>(TelegramWebhookHealthCheck.Name, HealthStatus.Degraded, tags: ["ready"]);
        }

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, TelegramPollingService>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, TelegramWebhookRegistrationService>());
        if (RetentionJobMarker.TryMark(services, SweepJobName))
        {
            services.AddPeriodicJob<TelegramMessageSweeper>(
                SweepJobName,
                (sweeper, token) => sweeper.SweepPassAsync(token),
                (job, provider) =>
                {
                    // Let the host finish starting; the first sweep waits one interval, and only while the bot is on, in either update mode.
                    var interval = provider.GetRequiredService<TelegramMessageSweepSchedule>().Interval;
                    job.Interval = interval;
                    job.InitialDelay = interval;
                    job.RunWhen = pass => pass.GetRequiredService<IOptionsMonitor<TelegramBotOptions>>().CurrentValue.IsEnabled;
                    IdentityRetentionIdentityBuilderExtensions.UseSingleRunnerWhenLeased(job, provider);
                });
        }

        services.TryAddScoped<IAppNoticeRepository, EfAppNoticeRepository>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAccountDeletionHandler, AppNoticeDeletionHandler>());
        if (!services.Any(descriptor => descriptor.IsKeyedService && Equals(descriptor.ServiceKey, AppNoticeService.MuteAction)))
            builder.AddTelegramCallbackHandler<AppNoticeMuteHandler>(AppNoticeService.MuteAction);
        return builder;
    }

    /// <summary>
    /// Registers <typeparamref name="THandler"/> for presses of notice buttons whose action is <paramref name="action"/>,
    /// scoped and keyed by it (<see cref="TelegramNoticeButton.Action"/>); a later registration of the same action wins.
    /// </summary>
    /// <typeparam name="THandler">The handler.</typeparam>
    /// <param name="builder">The identity builder.</param>
    /// <param name="action">The action name, at most 64 characters, such as <c>trusted-contacts.revoke</c>.</param>
    public static IdentityBuilder AddTelegramCallbackHandler<THandler>(this IdentityBuilder builder, string action)
        where THandler : class, ITelegramCallbackHandler
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(action);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(action.Length, 64);
        builder.Services.AddKeyedScoped<ITelegramCallbackHandler, THandler>(action);
        return builder;
    }
}
