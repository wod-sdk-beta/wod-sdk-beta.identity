using AwesomeAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Core.TrustedContacts;
using WoD.Sdk.Beta.Be.Identity.Otp;
using WoD.Sdk.Beta.Be.Identity.Telegram;

namespace WoD.Sdk.Beta.Be.Identity.Tests.PhoneSignIn;

/// <summary>
/// The rules under trusted contacts that need no database: a bound code verifies only for its target and shares its
/// subject's window and failure budget; a contact's name is masked to initials; the settings refuse a cap out of range and
/// a switch without the bot.
/// </summary>
public sealed class TrustedContactRuleTests
{
    private const string Contact = "trusted-contact:0190";
    private const string Scope = "identity.trusted-contact";

    [Fact]
    public async Task BoundCode_ShouldVerifyOnlyForItsTarget_AndCountAMismatchAgainstTheSubject()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 11, 3, 9, 0, 0, TimeSpan.Zero));
        await using var provider = new ServiceCollection().AddSingleton<TimeProvider>(time).AddMemoryOtpStore().AddOtpService(o => o.MaxSubjectFailures = 2).BuildServiceProvider();
        var otp = provider.GetRequiredService<IOtpService>();
        var spec = new OtpCodeSpec();

        var forLola = await otp.CreateBoundAsync(Contact, Scope, spec, origin: null, "account:lola");
        (await otp.CreateBoundAsync(Contact, Scope, spec, origin: null, "account:aziz")).FailureReason.Should().Be(OtpFailureReason.RateLimited, "the window is the subject's, whatever the target");
        (await otp.VerifyAsync(Contact, forLola.Code!, Scope)).IsSuccess.Should().BeFalse("a bound code needs its binding");
        (await otp.VerifyBoundAsync(Contact, forLola.Code!, Scope, "account:aziz")).IsSuccess.Should().BeFalse("nor does it serve another target");
        (await otp.VerifyBoundAsync(Contact, forLola.Code!, Scope, "account:lola")).FailureReason.Should().Be(OtpFailureReason.MaxAttemptsReached, "the two mismatches spent the subject's budget of two");

        time.Advance(TimeSpan.FromHours(2));
        var again = await otp.CreateBoundAsync(Contact, Scope, spec, origin: null, "account:lola");
        (await otp.VerifyBoundAsync(Contact, again.Code!, Scope, "account:lola")).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task FailureCap_ShouldCountWrongTriesAcrossSubjects_AndRefuseEveryCodeOfTheCapSubject_UntilTheWindowPasses()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 11, 3, 9, 0, 0, TimeSpan.Zero));
        await using var provider = new ServiceCollection().AddSingleton<TimeProvider>(time).AddMemoryOtpStore().AddOtpService(o => o.MaxSubjectFailures = 3).BuildServiceProvider();
        var otp = provider.GetRequiredService<IOtpService>();
        var spec = new OtpCodeSpec();

        // Three accounts' codes to one contact: each has its own subject, so none retires another's.
        var lola = await otp.CreateBoundAsync($"{Contact}:account:lola", Scope, spec, origin: null, "account:lola");
        var aziz = await otp.CreateBoundAsync($"{Contact}:account:aziz", Scope, spec, origin: null, "account:aziz");
        var mira = await otp.CreateBoundAsync($"{Contact}:account:mira", Scope, spec, origin: null, "account:mira");
        (await otp.IsPastFailureBudgetAsync(Contact, Scope)).Should().BeFalse();

        (await otp.VerifyBoundAsync($"{Contact}:account:lola", Wrong(lola.Code!), Scope, "account:lola", Contact)).FailureReason.Should().Be(OtpFailureReason.InvalidCode);
        (await otp.VerifyBoundAsync($"{Contact}:account:lola", Wrong(lola.Code!), Scope, "account:lola", Contact)).FailureReason.Should().Be(OtpFailureReason.InvalidCode);
        (await otp.VerifyBoundAsync($"{Contact}:account:aziz", Wrong(aziz.Code!), Scope, "account:aziz", Contact)).FailureReason.Should().Be(OtpFailureReason.InvalidCode);

        // Three wrong tries over two subjects spent the cap subject's budget; each subject alone is below it.
        (await otp.IsPastFailureBudgetAsync(Contact, Scope)).Should().BeTrue();
        (await otp.IsPastFailureBudgetAsync($"{Contact}:account:mira", Scope)).Should().BeFalse("mira's own budget is untouched");
        (await otp.VerifyBoundAsync($"{Contact}:account:mira", mira.Code!, Scope, "account:mira", Contact)).FailureReason.Should().Be(OtpFailureReason.MaxAttemptsReached, "the cap refuses even a right code");

        time.Advance(TimeSpan.FromHours(1) + TimeSpan.FromMinutes(1));
        (await otp.IsPastFailureBudgetAsync(Contact, Scope)).Should().BeFalse();
        var again = await otp.CreateBoundAsync($"{Contact}:account:mira", Scope, spec, origin: null, "account:mira");
        (await otp.VerifyBoundAsync($"{Contact}:account:mira", again.Code!, Scope, "account:mira", Contact)).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task FailureCap_ShouldCountOnlyTriesAgainstAPendingCode()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 11, 3, 9, 0, 0, TimeSpan.Zero));
        await using var provider = new ServiceCollection().AddSingleton<TimeProvider>(time).AddMemoryOtpStore().AddOtpService(o => o.MaxSubjectFailures = 2).BuildServiceProvider();
        var otp = provider.GetRequiredService<IOtpService>();

        for (var probe = 0; probe < 5; probe++)
            (await otp.VerifyBoundAsync($"{Contact}:account:lola", "000000", Scope, "account:lola", Contact)).FailureReason.Should().Be(OtpFailureReason.InvalidCode, "no code waits to be guessed");

        (await otp.IsPastFailureBudgetAsync(Contact, Scope)).Should().BeFalse("a probe with no pending code is no guess");
    }

    private static string Wrong(string code) => code[0] == '0' ? "1" + code[1..] : "0" + code[1..];

    [Theory]
    [InlineData("Sultonbek Rakhimov", "S*** R***")]
    [InlineData("  Maftuna  ", "M***")]
    [InlineData("Лола", "Л***")]
    [InlineData("   ", null)]
    [InlineData(null, null)]
    public void Name_ShouldKeepEachWordsInitialOnly(string? name, string? masked)
        => PersonalDataMasks.MaskName(name).Should().Be(masked);

    [Theory]
    [InlineData(0, true, false)]
    [InlineData(11, true, false)]
    [InlineData(3, true, true)]
    [InlineData(3, false, false)]
    public void Settings_ShouldTakeACapOf1To10_AndTheSwitchOnlyWithTheBot(int maxPerPerson, bool isBotOn, bool isValid)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        new IdentityBuilder(services)
            .AddTelegramLinks(o =>
            {
                o.IsEnabled = isBotOn;
                o.BotToken = "123456:TEST-token";
                o.BotUserName = "ocharo_bot";
                o.UpdateMode = TelegramUpdateMode.Polling;
            })
            .AddTrustedContacts(o =>
            {
                o.IsEnabled = true;
                o.MaxPerPerson = maxPerPerson;
            });
        using var provider = services.BuildServiceProvider();

        var read = () => provider.GetRequiredService<IOptionsMonitor<TrustedContactOptions>>().CurrentValue;

        if (isValid)
            read.Should().NotThrow();
        else
            read.Should().Throw<OptionsValidationException>().Which.Message.Should().Contain(isBotOn ? "MaxPerPerson" : "Identity:TrustedContacts:IsEnabled");
    }
}
