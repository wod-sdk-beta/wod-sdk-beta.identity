using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Telegram.Bot;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Core.OneTimeCodes;
using WoD.Sdk.Beta.Be.Identity.Core.PhoneSignIn;
using WoD.Sdk.Beta.Be.Identity.Core.SignIn;
using WoD.Sdk.Beta.Be.Identity.Core.TrustedContacts;
using WoD.Sdk.Beta.Be.Identity.Otp;
using WoD.Sdk.Beta.Be.Identity.Telegram;
using WoD.Sdk.Beta.Be.Identity.Tests.Accounts;

namespace WoD.Sdk.Beta.Be.Identity.Tests.PhoneSignIn;

/// <summary>
/// <see cref="TrustedContactService"/> and <see cref="OwnPhoneService"/> over PostgreSQL with a fake bot: one contact
/// trusted by several accounts shares one 30 s send window and one failure cap across them, a code for one account neither
/// retires nor signs in another's, the cap and the self-contact are refused, and an <c>add-phone</c> link refuses a taken number and a stale
/// change.
/// </summary>
public sealed class TrustedContactTests
{
    private const string HashKey = "MDEyMzQ1Njc4OWFiY2RlZjAxMjM0NTY3ODlhYmNkZWY=";
    private const string ContactPhone = "+998907777777";
    private const long ContactChat = 8101;

    [Fact]
    public async Task OneContact_ShouldShareItsSendWindow_AcrossTheAccountsTrustingIt_AndKeepEachAccountsCodePending()
    {
        var bot = new FakeTelegramBotClient();
        await using var host = CreateHost(bot);
        var contact = await PersonAsync(host, "contact", ContactPhone, ContactChat);
        var lola = await PersonAsync(host, "lola", "+998901111111", chatId: null);
        var aziz = await PersonAsync(host, "aziz", "+998902222222", chatId: null);
        await using (var scope = host.Scope())
        {
            var trusted = scope.ServiceProvider.GetRequiredService<TrustedContactService>();
            (await trusted.RecordAsync(lola.Id, contact.Id, contact.Id)).IsSuccess.Should().BeTrue();
            (await trusted.RecordAsync(aziz.Id, contact.Id, contact.Id)).IsSuccess.Should().BeTrue();
        }

        (await SendAsync(host, lola)).Should().Be(TrustedContactSendStatus.CodeSent);
        var lolaCode = bot.LastCode(ContactChat);
        (await SendAsync(host, aziz)).Should().Be(TrustedContactSendStatus.RateLimited, "the contact received a code moments ago, whichever account it was for");

        // ID1-24: a code for another account no longer retires this one's.
        host.Time.Advance(TimeSpan.FromSeconds(31));
        (await SendAsync(host, aziz)).Should().Be(TrustedContactSendStatus.CodeSent);
        var azizCode = bot.LastCode(ContactChat);

        await using var check = host.Scope();
        var verifier = check.ServiceProvider.GetRequiredService<TrustedContactService>();
        (await verifier.VerifySignInCodeAsync(aziz, lolaCode)).Should().BeNull("a code bound to one account signs in no other");
        (await verifier.VerifySignInCodeAsync(lola, lolaCode)).Should().Be(contact.Id, "aziz's later code did not retire lola's");
        (await verifier.VerifySignInCodeAsync(aziz, azizCode)).Should().Be(contact.Id, "nor did lola's spending retire aziz's");
    }

    [Fact]
    public async Task WrongCodesAcrossAccounts_ShouldSpendTheContactsCap_AndBlockEveryCodeOfTheContactUntilTheWindowPasses()
    {
        var bot = new FakeTelegramBotClient();
        await using var host = CreateHost(bot);
        var contact = await PersonAsync(host, "contact", ContactPhone, ContactChat);
        var lola = await PersonAsync(host, "lola", "+998901111111", chatId: null);
        var aziz = await PersonAsync(host, "aziz", "+998902222222", chatId: null);
        var mira = await PersonAsync(host, "mira", "+998903333333", chatId: null);
        await using (var scope = host.Scope())
        {
            var trusted = scope.ServiceProvider.GetRequiredService<TrustedContactService>();
            foreach (var account in new[] { lola, aziz, mira })
                (await trusted.RecordAsync(account.Id, contact.Id, contact.Id)).IsSuccess.Should().BeTrue();
        }

        // Three accounts hold a pending code each; none has had a wrong try.
        var codes = new Dictionary<Guid, string>();
        foreach (var account in new[] { lola, aziz, mira })
        {
            host.Time.Advance(TimeSpan.FromSeconds(31));
            (await SendAsync(host, account)).Should().Be(TrustedContactSendStatus.CodeSent);
            codes[account.Id] = bot.LastCode(ContactChat);
        }

        // Five wrong tries at lola's code and five at aziz's: each below the 10 an account's own codes allow, together the contact's 10.
        await using (var scope = host.Scope())
        {
            var trusted = scope.ServiceProvider.GetRequiredService<TrustedContactService>();
            for (var attempt = 0; attempt < 5; attempt++)
            {
                (await trusted.VerifySignInCodeAsync(lola, Wrong(codes[lola.Id]))).Should().BeNull();
                (await trusted.VerifySignInCodeAsync(aziz, Wrong(codes[aziz.Id]))).Should().BeNull();
            }

            (await trusted.IsContactRateLimitedAsync(contact.Id, origin: null)).Should().BeTrue("the contact's wrong tries across accounts spent their cap");
            (await trusted.VerifySignInCodeAsync(mira, codes[mira.Id])).Should().BeNull("mira's right code is refused while the contact is capped, though no wrong try was made at it");
        }

        host.Time.Advance(TimeSpan.FromSeconds(31));
        (await SendAsync(host, mira)).Should().Be(TrustedContactSendStatus.RateLimited, "a capped contact receives no new code");

        host.Time.Advance(TimeSpan.FromMinutes(61));
        (await SendAsync(host, mira)).Should().Be(TrustedContactSendStatus.CodeSent);
        await using var later = host.Scope();
        (await later.ServiceProvider.GetRequiredService<TrustedContactService>().VerifySignInCodeAsync(mira, bot.LastCode(ContactChat))).Should().Be(contact.Id);
    }

    [Fact]
    public async Task Record_ShouldRefuseOneselfAndTheCap_AndRecordAPairOnce()
    {
        var bot = new FakeTelegramBotClient();
        await using var host = CreateHost(bot, maxPerPerson: 2);
        var lola = await PersonAsync(host, "lola", "+998901111111", chatId: null);
        var first = await PersonAsync(host, "first", "+998903333331", chatId: null);
        var second = await PersonAsync(host, "second", "+998903333332", chatId: null);
        var third = await PersonAsync(host, "third", "+998903333333", chatId: null);
        await using var scope = host.Scope();
        var trusted = scope.ServiceProvider.GetRequiredService<TrustedContactService>();

        (await trusted.RecordAsync(lola.Id, lola.Id, lola.Id)).Errors.Single().Code.Should().Be(TrustedContactErrorCodeConstants.InvalidTrustedContact);
        (await trusted.RecordAsync(lola.Id, first.Id, first.Id)).IsSuccess.Should().BeTrue();
        (await trusted.RecordAsync(lola.Id, first.Id, first.Id)).IsSuccess.Should().BeTrue("recording a pair again changes nothing");
        (await trusted.RecordAsync(lola.Id, second.Id, first.Id)).IsSuccess.Should().BeTrue();
        (await trusted.RecordAsync(lola.Id, third.Id, first.Id)).Errors.Single().Code.Should().Be(TrustedContactErrorCodeConstants.TooManyTrustedContacts);
        (await trusted.ListContactsAsync(lola)).Select(c => c.UserId).Should().Equal(first.Id, second.Id);
        (await trusted.ListContactsAsync(lola)).Should().AllSatisfy(c => c.IsDeliverable.Should().BeFalse("no contact's phone is linked to the bot"));
    }

    [Fact]
    public async Task AddPhoneLink_ShouldRefuseATakenNumber_AndAChangeTheLinkWasNotMadeFor()
    {
        var bot = new FakeTelegramBotClient();
        await using var host = CreateHost(bot);
        var holder = await PersonAsync(host, "holder", "+998904444444", chatId: null);
        var phoneless = await host.CreateUserAsync("phoneless");
        await using (var scope = host.Scope())
        {
            var phones = scope.ServiceProvider.GetRequiredService<OwnPhoneService>();
            var link = await phones.CreateLinkAsync(phoneless, sessionId: null, origin: null);
            link.Status.Should().Be(OwnPhoneLinkStatus.Created, "an account with no phone adds one from any session");
            link.TelegramLinkUrl.Should().StartWith("https://t.me/Ocharo_Bot?start=");
            (await phones.CompleteAsync(phoneless.Id, holder.PhoneNumber!)).Should().Be(TelegramBotMessageKeyConstants.AddPhoneTaken);
            (await phones.CompleteAsync(phoneless.Id, "+998905555555")).Should().Be(TelegramBotMessageKeyConstants.AddPhoneDone);
        }

        var added = await host.ReloadAsync(phoneless.Id);
        (added.PhoneNumber, added.IsPhoneNumberConfirmed).Should().Be(("+998905555555", true));
        await using var again = host.Scope();
        var own = again.ServiceProvider.GetRequiredService<OwnPhoneService>();
        (await own.CreateLinkAsync(added, sessionId: null, origin: null)).Status.Should().Be(OwnPhoneLinkStatus.MainPhoneRequired, "a token without an own-phone session changes no phone");
        (await own.CompleteAsync(added.Id, "+998906666666")).Should().Be(TelegramBotMessageKeyConstants.AddPhoneFailed, "a link made to add a phone changes none once one is held");
        (await host.ReloadAsync(added.Id)).PhoneNumber.Should().Be("+998905555555");
    }

    [Fact]
    public async Task PersonWithNeitherEmailNorPhone_ShouldMeetTheConfirmedEmailPrecondition_ThroughTheContact()
    {
        await using var host = AccountsHost.Create(identity => identity.AddSignIn(), options => options.SignIn.IsConfirmedEmailRequired = true);
        await using var scope = host.Scope();
        var person = new IdentityUserEntity { UserName = "member-" + Guid.NewGuid().ToString("N"), DisplayName = "Maftuna" };
        (await scope.ServiceProvider.GetRequiredService<UserAccountService>().CreateAsync(person)).IsSuccess.Should().BeTrue();
        var unconfirmed = new IdentityUserEntity { UserName = "lola", PhoneNumber = "+998901111111" };
        (await scope.ServiceProvider.GetRequiredService<UserAccountService>().CreateAsync(unconfirmed)).IsSuccess.Should().BeTrue();
        var signIn = scope.ServiceProvider.GetRequiredService<SignInService>();

        (await signIn.SignInAsync(person, ["otp"], "trusted_contact_code")).IsSuccess.Should().BeTrue("the contact who signs it in proves the person");
        (await signIn.SignInAsync(unconfirmed, ["otp"], "phone_code")).IsSuccess.Should().BeFalse("an unconfirmed phone proves nothing");
    }

    private static AccountsHost CreateHost(FakeTelegramBotClient bot, int maxPerPerson = 3) => AccountsHost.Create(
        identity => identity
            .AddSignIn()
            .AddPhoneSignIn(
                telegram =>
                {
                    telegram.IsEnabled = true;
                    telegram.BotToken = "123456:TEST-token";
                    telegram.BotUserName = "Ocharo_Bot";
                    telegram.WebhookSecret = "hook-secret";
                },
                phones => phones.AllowedCountries = ["UZ"])
            .AddTrustedContacts(o =>
            {
                o.IsEnabled = true;
                o.MaxPerPerson = maxPerPerson;
            }),
        services: services =>
        {
            services.AddOtpService(o => o.HashKey = HashKey);
            services.RemoveAll<ITelegramBotClient>();
            services.AddSingleton<ITelegramBotClient>(bot);
        });

    /// <summary>A person holding <paramref name="phone"/> confirmed, linked to <paramref name="chatId"/> on the bot unless it is null.</summary>
    private static async Task<IdentityUserEntity> PersonAsync(AccountsHost host, string userName, string phone, long? chatId)
    {
        await using var scope = host.Scope();
        var person = new IdentityUserEntity { UserName = userName, DisplayName = userName, PhoneNumber = phone, IsPhoneNumberConfirmed = true };
        (await scope.ServiceProvider.GetRequiredService<UserAccountService>().CreateAsync(person)).IsSuccess.Should().BeTrue();
        if (chatId is { } chat)
        {
            await scope.ServiceProvider.GetRequiredService<ITelegramLinkRepository>().SaveLinkAsync(new IdentityTelegramLinkEntity
            {
                Id = Guid.CreateVersion7(),
                BotUserName = "ocharo_bot",
                PhoneNumber = phone,
                ChatId = chat,
                TelegramUserId = chat,
                LinkedAt = host.Time.GetUtcNow(),
            });
        }

        return person;
    }

    /// <summary>Sends <paramref name="account"/>'s sign-in code to its one contact, as <c>phone-sign-in/send</c> with a target does.</summary>
    private static async Task<TrustedContactSendStatus> SendAsync(AccountsHost host, IdentityUserEntity account)
    {
        await using var scope = host.Scope();
        var trusted = scope.ServiceProvider.GetRequiredService<TrustedContactService>();
        var target = (await trusted.ListTargetsAsync(account.PhoneNumber)).Single();
        return await trusted.SendSignInCodeAsync(account.PhoneNumber, target.Id, origin: null);
    }

    private static string Wrong(string code) => code == "000000" ? "111111" : "000000";
}
