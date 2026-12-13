using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OtpNet;
using Telegram.Bot;
using Telegram.Bot.Types.ReplyMarkups;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Core.Invitations;
using WoD.Sdk.Beta.Be.Identity.Core.Lockout;
using WoD.Sdk.Beta.Be.Identity.Core.Organizations;
using WoD.Sdk.Beta.Be.Identity.Core.SignIn.Completion;
using WoD.Sdk.Beta.Be.Identity.Core.TrustedContacts;
using WoD.Sdk.Beta.Be.Identity.Core.TwoFactor;
using WoD.Sdk.Beta.Be.Identity.Telegram;
using WoD.Sdk.Beta.Be.Testing;

namespace Identity.Tests.E2E.PhoneSignIn;

/// <summary>
/// Sign-in by phone through the real service with a fake bot: <c>phone-sign-in/send</c>, the bot's webhook with its
/// secret header, the start link and the shared contact, then <c>phone-sign-in</c> with the code the bot sent, ending in
/// the <c>__Host-identity</c> cookie, a session with <c>amr</c> <c>otp</c> and a <c>phone_code</c> sign-in log row.
/// </summary>
[Collection(IdentityApiCollection.Name)]
public sealed class PhoneSignInApiTests(IdentityApiFixture fixture)
{
    private const string Phone = "+998901234567";
    private const string Secret = "hook-secret_e2e";
    private const long ChatId = 5151;
    private const string OtherPhone = "+998903333333";
    private const long OtherChatId = 9404;

    [Fact]
    public async Task FirstSignIn_ShouldLinkTheBot_CreateThePerson_AndOpenACookieSession()
    {
        var bot = new FakeTelegramBotClient();
        var connectionString = await PostgresTestServer.CreateDatabaseAsync();
        try
        {
            await using var host = CreateHost(connectionString, bot, isSignUpOpen: true);
            using var client = host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = true });

            var link = await SendAsync(client, Phone);
            link.GetProperty("isCodeSent").GetBoolean().Should().BeFalse();
            var url = link.GetProperty("telegramLinkUrl").GetString()!;
            url.Should().StartWith("https://t.me/ocharo_e2e_bot?start=");

            using (var forged = await PostUpdateAsync(client, StartUpdate(url), secret: "wrong"))
                forged.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            bot.Sent.Should().BeEmpty("a forged update reaches nothing");

            (await PostUpdateAsync(client, StartUpdate(url))).StatusCode.Should().Be(HttpStatusCode.OK);
            (await PostUpdateAsync(client, ContactUpdate("998901234567"))).StatusCode.Should().Be(HttpStatusCode.OK);
            var code = bot.LastCode(ChatId);

            using (var wrong = await client.PostAsJsonAsync("/api/account/phone-sign-in?useCookies=true", new { phone = Phone, code = code == "000000" ? "111111" : "000000" }))
            {
                wrong.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
                (await IdentityCodeAsync(wrong)).Should().Be("InvalidPhoneCode");
            }

            using var signedIn = await client.PostAsJsonAsync("/api/account/phone-sign-in?useCookies=true&clientId=ocharo-web", new { phone = Phone, code });
            signedIn.StatusCode.Should().Be(HttpStatusCode.NoContent);
            signedIn.Headers.GetValues("Set-Cookie").Should().Contain(cookie => cookie.StartsWith("__Host-identity="));
            (await client.GetAsync("/api/account/manage/info")).StatusCode.Should().Be(HttpStatusCode.OK);

            await using (var scope = host.Services.CreateAsyncScope())
            {
                var context = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
                var person = await context.Users.SingleAsync(u => u.PhoneNumber == Phone);
                person.IsPhoneNumberConfirmed.Should().BeTrue();
                (await context.Sessions.SingleAsync(s => s.UserId == person.Id)).AuthenticationMethods.Should().Equal("otp");
                var logged = await context.SignInLog.Where(e => e.Method == "phone_code").OrderBy(e => e.Id).ToListAsync();
                logged.Select(e => e.Result).Should().Equal("failed", "succeeded");
                logged[^1].ClientId.Should().Be("ocharo-web");
                logged[^1].UserId.Should().Be(person.Id);
            }

            // Past the 30 s resend window the number's start link opened.
            host.Clock.Advance(TimeSpan.FromSeconds(31));
            var linked = await SendAsync(client, Phone);
            linked.GetProperty("isCodeSent").GetBoolean().Should().BeTrue("the number is linked now");
            linked.GetProperty("telegramLinkUrl").ValueKind.Should().Be(JsonValueKind.Null);
            bot.LastCode(ChatId).Should().NotBe(code);
        }
        finally
        {
            await PostgresTestServer.DropDatabaseAsync(connectionString);
        }
    }

    [Fact]
    public async Task FirstSignIn_ShouldAnswer403_WhileSignUpIsOff_AndRefuseOtherCountriesAndRepeats()
    {
        var bot = new FakeTelegramBotClient();
        var connectionString = await PostgresTestServer.CreateDatabaseAsync();
        try
        {
            await using var host = CreateHost(connectionString, bot, isSignUpOpen: false);
            using var client = host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = true });

            using (var foreign = await client.PostAsJsonAsync("/api/account/phone-sign-in/send", new { phone = "+77011234567" }))
            {
                foreign.StatusCode.Should().Be(HttpStatusCode.BadRequest);
                (await IdentityCodeAsync(foreign)).Should().Be("PhoneCountryNotAllowed");
            }

            var url = (await SendAsync(client, Phone)).GetProperty("telegramLinkUrl").GetString()!;
            using (var repeat = await client.PostAsJsonAsync("/api/account/phone-sign-in/send", new { phone = Phone }))
            {
                repeat.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
                (await IdentityCodeAsync(repeat)).Should().Be("PhoneCodeRateLimited");
            }

            (await PostUpdateAsync(client, StartUpdate(url), secret: null)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await PostUpdateAsync(client, StartUpdate(url))).StatusCode.Should().Be(HttpStatusCode.OK);
            (await PostUpdateAsync(client, ContactUpdate(Phone))).StatusCode.Should().Be(HttpStatusCode.OK);

            using (var bearer = await client.PostAsJsonAsync("/api/account/phone-sign-in", new { phone = Phone, code = bot.LastCode(ChatId) }))
            {
                bearer.StatusCode.Should().Be(HttpStatusCode.BadRequest, "the instance signs in by cookie only");
                (await IdentityCodeAsync(bearer)).Should().Be("BearerSignInUnsupported");
            }

            using var closed = await client.PostAsJsonAsync("/api/account/phone-sign-in?useCookies=true", new { phone = Phone, code = bot.LastCode(ChatId) });
            closed.StatusCode.Should().Be(HttpStatusCode.Forbidden, "the refused bearer try left the code unspent");
            (await IdentityCodeAsync(closed)).Should().Be("SignUpClosed");
            await using var scope = host.Services.CreateAsyncScope();
            (await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Users.AnyAsync()).Should().BeFalse();
        }
        finally
        {
            await PostgresTestServer.DropDatabaseAsync(connectionString);
        }
    }

    [Fact]
    public async Task FirstSignIn_ShouldCreateThePersonIntoTheInvitationsRole_WhileSignUpIsByInvitation()
    {
        var bot = new FakeTelegramBotClient();
        var connectionString = await PostgresTestServer.CreateDatabaseAsync();
        try
        {
            await using var host = CreateHost(connectionString, bot, isSignUpOpen: false);
            using var client = host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = true });
            Guid organizationId;
            string forOtherNumber, forThisNumber;
            await using (var scope = host.Services.CreateAsyncScope())
            {
                var owner = new IdentityUserEntity { UserName = "owner", Email = "owner@example.test" };
                (await scope.ServiceProvider.GetRequiredService<UserAccountService>().CreateAsync(owner)).IsSuccess.Should().BeTrue();
                var organization = new IdentityOrganizationEntity { Name = "Ocharo", Slug = "ocharo" };
                (await scope.ServiceProvider.GetRequiredService<OrganizationService>().CreateAsync(organization, owner)).IsSuccess.Should().BeTrue();
                organizationId = organization.Id;
                var invitations = scope.ServiceProvider.GetRequiredService<InvitationService>();
                forOtherNumber = (await invitations.CreateAsync(organization, owner, "editor", "+998907654321", null)).Token!;
                forThisNumber = (await invitations.CreateAsync(organization, owner, "editor", Phone, null)).Token!;
            }

            var url = (await SendAsync(client, Phone)).GetProperty("telegramLinkUrl").GetString()!;
            (await PostUpdateAsync(client, StartUpdate(url))).StatusCode.Should().Be(HttpStatusCode.OK);
            (await PostUpdateAsync(client, ContactUpdate(Phone))).StatusCode.Should().Be(HttpStatusCode.OK);
            var code = bot.LastCode(ChatId);

            using (var mismatch = await client.PostAsJsonAsync("/api/account/phone-sign-in?useCookies=true", new { phone = Phone, code, invitationToken = forOtherNumber }))
            {
                mismatch.StatusCode.Should().Be(HttpStatusCode.Forbidden);
                (await IdentityCodeAsync(mismatch)).Should().Be("InvitationIdentifierMismatch");
            }

            using var signedIn = await client.PostAsJsonAsync("/api/account/phone-sign-in?useCookies=true", new { phone = Phone, code, invitationToken = forThisNumber });
            signedIn.StatusCode.Should().Be(HttpStatusCode.NoContent, "the refused mismatch left the code unspent");
            await using var check = host.Services.CreateAsyncScope();
            var context = check.ServiceProvider.GetRequiredService<IdentityDbContext>();
            var person = await context.Users.SingleAsync(u => u.PhoneNumber == Phone);
            (await context.Memberships.SingleAsync(m => m.UserId == person.Id)).Should().Match<IdentityMembershipEntity>(m => m.OrganizationId == organizationId && m.Role == "editor");
            (await context.Invitations.SingleAsync(i => i.AcceptedByUserId == person.Id)).PhoneNumber.Should().Be(Phone);
        }
        finally
        {
            await PostgresTestServer.DropDatabaseAsync(connectionString);
        }
    }

    [Fact]
    public async Task SecondFactor_ShouldChallengeWithTheMethods_AndFinishOnTheTwoFactorRoute()
    {
        var bot = new FakeTelegramBotClient();
        var connectionString = await PostgresTestServer.CreateDatabaseAsync();
        try
        {
            await using var host = CreateHost(connectionString, bot, isSignUpOpen: false, configure: services => new IdentityBuilder(services).AddTwoFactor(options => options.Issuer = "E2E"));
            using var client = host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = true });
            var key = await SeedPersonAsync(host, withTwoFactor: true);

            (await SendAsync(client, Phone)).GetProperty("isCodeSent").GetBoolean().Should().BeTrue("the number is linked to the bot");
            using var challenged = await client.PostAsJsonAsync("/api/account/phone-sign-in?useCookies=true", new { phone = Phone, code = bot.LastCode(ChatId) });
            challenged.StatusCode.Should().Be(HttpStatusCode.Unauthorized, await challenged.Content.ReadAsStringAsync());
            using var problem = JsonDocument.Parse(await challenged.Content.ReadAsStringAsync());
            var root = problem.RootElement;
            root.GetProperty("identityCode").GetString().Should().Be("TwoFactorRequired");
            root.GetProperty("twoFactorMethod").GetString().Should().Be("authenticator");
            root.GetProperty("twoFactorMethods").EnumerateArray().Select(method => method.GetString()).Should().Equal("authenticator");
            var userId = root.GetProperty("userId").GetString();
            var ticket = root.GetProperty("twoFactorTicket").GetString();
            (await client.GetAsync("/api/account/manage/info")).StatusCode.Should().Be(HttpStatusCode.Unauthorized, "the challenge started no session");

            using var finished = await client.PostAsJsonAsync("/api/account/sign-in/two-factor?useCookies=true", new { userId, ticket, twoFactorCode = TotpAt(host, key, steps: 1) });
            finished.StatusCode.Should().Be(HttpStatusCode.NoContent, await finished.Content.ReadAsStringAsync());
            (await client.GetAsync("/api/account/manage/info")).StatusCode.Should().Be(HttpStatusCode.OK);
        }
        finally
        {
            await PostgresTestServer.DropDatabaseAsync(connectionString);
        }
    }

    [Fact]
    public async Task OptionalSlices_ShouldResolveToNull_OnAHostWithoutTrustedContacts()
    {
        var bot = new FakeTelegramBotClient();
        var connectionString = await PostgresTestServer.CreateDatabaseAsync();
        try
        {
            await using var host = CreateHost(connectionString, bot, isSignUpOpen: false, configure: services =>
            {
                // What a host that never called AddTrustedContacts holds: the slice's services, its completion handler (the only one) and its bot buttons.
                services.RemoveAll<ISignInCompletionHandler>();
                services.RemoveAll<DeviceConfirmationService>();
                services.RemoveAll<TrustedContactService>();
                foreach (var button in services.Where(d => d.ServiceKey is string key && (key.StartsWith("trusted-contacts.", StringComparison.Ordinal) || key.StartsWith("device-confirmations.", StringComparison.Ordinal))).ToList())
                    services.Remove(button);
            });
            using var client = host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = true });
            await SeedPersonAsync(host, withTwoFactor: false);

            using var targeted = await client.PostAsJsonAsync("/api/account/phone-sign-in/send", new { phone = Phone, targetId = Guid.NewGuid().ToString() });
            targeted.StatusCode.Should().Be(HttpStatusCode.NotFound, "the null trusted-contact service answers its own refusal, not a failed resolve");
            (await IdentityCodeAsync(targeted)).Should().Be("TrustedContactsOff");

            (await SendAsync(client, Phone)).GetProperty("isCodeSent").GetBoolean().Should().BeTrue();
            using var signedIn = await client.PostAsJsonAsync("/api/account/phone-sign-in?useCookies=true", new { phone = Phone, code = bot.LastCode(ChatId) });
            signedIn.StatusCode.Should().Be(HttpStatusCode.NoContent, await signedIn.Content.ReadAsStringAsync());
            (await client.GetAsync("/api/account/manage/info")).StatusCode.Should().Be(HttpStatusCode.OK);
        }
        finally
        {
            await PostgresTestServer.DropDatabaseAsync(connectionString);
        }
    }

    [Fact]
    public async Task LockedOut_ShouldAnswer429WithItsCode_BeforeTheCodeIsSpent()
    {
        var bot = new FakeTelegramBotClient();
        var connectionString = await PostgresTestServer.CreateDatabaseAsync();
        try
        {
            await using var host = CreateHost(connectionString, bot, isSignUpOpen: false);
            using var client = host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = true });
            await SeedPersonAsync(host, withTwoFactor: false);
            await LockAsync(host, host.Clock.GetUtcNow().AddHours(1));

            (await SendAsync(client, Phone)).GetProperty("isCodeSent").GetBoolean().Should().BeTrue();
            var code = bot.LastCode(ChatId);
            using (var locked = await client.PostAsJsonAsync("/api/account/phone-sign-in?useCookies=true", new { phone = Phone, code }))
            {
                locked.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
                (await IdentityCodeAsync(locked)).Should().Be("LockedOut");
            }

            await LockAsync(host, null);
            using var signedIn = await client.PostAsJsonAsync("/api/account/phone-sign-in?useCookies=true", new { phone = Phone, code });
            signedIn.StatusCode.Should().Be(HttpStatusCode.NoContent, "the refused try left the code unspent");
        }
        finally
        {
            await PostgresTestServer.DropDatabaseAsync(connectionString);
        }
    }

    [Fact]
    public async Task Choose_ShouldRefuseABearerRequest_WithItsCode_BeforeTheChoiceIsSpent()
    {
        var bot = new FakeTelegramBotClient();
        var connectionString = await PostgresTestServer.CreateDatabaseAsync();
        try
        {
            await using var host = CreateHost(connectionString, bot, isSignUpOpen: false, settings: TrustedContactSettings);
            using var client = host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = true });
            await SeedPersonAsync(host, withTwoFactor: false);
            // The number's person is someone's trusted contact, so its own code offers a choice of accounts first.
            var trusting = await AddPersonAsync(host, "Lola", OtherPhone, OtherChatId);
            await RecordContactAsync(host, trusting, contactPhone: Phone);

            (await SendAsync(client, Phone)).GetProperty("isCodeSent").GetBoolean().Should().BeTrue();
            var choice = (await DataAsync(await client.PostAsJsonAsync("/api/account/phone-sign-in?useCookies=true", new { phone = Phone, code = bot.LastCode(ChatId) }))).GetProperty("accountChoice");
            var token = choice.GetProperty("token").GetString();

            using (var bearer = await client.PostAsJsonAsync("/api/account/phone-sign-in/choose", new { token, userId = trusting }))
                await AssertBearerRefusedAsync(bearer);
            using (var again = await client.PostAsJsonAsync("/api/account/phone-sign-in/choose?useCookies=false", new { token, userId = trusting }))
                await AssertBearerRefusedAsync(again);
            (await client.GetAsync("/api/account/manage/info")).StatusCode.Should().Be(HttpStatusCode.Unauthorized, "a refused try started no session");

            using var chosen = await client.PostAsJsonAsync("/api/account/phone-sign-in/choose?useCookies=true", new { token, userId = trusting });
            chosen.StatusCode.Should().Be(HttpStatusCode.NoContent, $"the refused bearer tries left the choice unspent: {await chosen.Content.ReadAsStringAsync()}");
            (await client.GetAsync("/api/account/manage/info")).StatusCode.Should().Be(HttpStatusCode.OK);
        }
        finally
        {
            await PostgresTestServer.DropDatabaseAsync(connectionString);
        }
    }

    [Fact]
    public async Task Confirmation_ShouldRefuseABearerPoll_WithItsCode_BeforeTheWaitIsSpent()
    {
        var bot = new FakeTelegramBotClient();
        var connectionString = await PostgresTestServer.CreateDatabaseAsync();
        try
        {
            await using var host = CreateHost(connectionString, bot, isSignUpOpen: false, settings: TrustedContactSettings);
            using var client = host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = true });
            await SeedPersonAsync(host, withTwoFactor: false);
            // The person's own code on a browser they haven't used waits for this contact's press.
            await AddPersonAsync(host, "Contact", OtherPhone, OtherChatId);
            await RecordContactAsync(host, await IdOfAsync(host, Phone), contactPhone: OtherPhone);

            (await SendAsync(client, Phone)).GetProperty("isCodeSent").GetBoolean().Should().BeTrue();
            var waiting = (await DataAsync(await client.PostAsJsonAsync("/api/account/phone-sign-in?useCookies=true", new { phone = Phone, code = bot.LastCode(ChatId) }))).GetProperty("deviceConfirmation");
            var token = waiting.GetProperty("token").GetString();
            (await client.GetAsync("/api/account/manage/info")).StatusCode.Should().Be(HttpStatusCode.Unauthorized, "the wait started no session");

            using (var pending = await client.PostAsJsonAsync("/api/account/phone-sign-in/confirmation", new { token }))
                await AssertBearerRefusedAsync(pending);

            var approve = ((InlineKeyboardMarkup)bot.To(OtherChatId).Last().ReplyMarkup!).InlineKeyboard.Select(row => row.Single()).Single(button => button.Text == "Approve").CallbackData!;
            (await PostUpdateAsync(client, CallbackUpdate(approve, OtherChatId))).StatusCode.Should().Be(HttpStatusCode.OK);

            using (var approved = await client.PostAsJsonAsync("/api/account/phone-sign-in/confirmation?useCookies=false", new { token }))
                await AssertBearerRefusedAsync(approved);

            using var finished = await client.PostAsJsonAsync("/api/account/phone-sign-in/confirmation?useCookies=true", new { token });
            finished.StatusCode.Should().Be(HttpStatusCode.NoContent, $"the refused bearer polls left the approved wait unspent: {await finished.Content.ReadAsStringAsync()}");
            (await client.GetAsync("/api/account/manage/info")).StatusCode.Should().Be(HttpStatusCode.OK);
        }
        finally
        {
            await PostgresTestServer.DropDatabaseAsync(connectionString);
        }
    }

    [Fact]
    public async Task PhoneSignIn_ShouldAnswer404_WhileTheBotIsOff()
    {
        using var client = fixture.Host.CreateClient();

        (await client.PostAsJsonAsync("/api/account/phone-sign-in/send", new { phone = Phone })).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.PostAsJsonAsync("/api/account/phone-sign-in", new { phone = Phone, code = "123456" })).StatusCode.Should().Be(HttpStatusCode.NotFound);
        using var webhook = new HttpRequestMessage(HttpMethod.Post, "/api/telegram/webhook") { Content = new StringContent("{}", Encoding.UTF8, "application/json") };
        (await client.SendAsync(webhook)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Boot_ShouldStop_WhenTheBotIsOnWithoutItsToken()
    {
        var connectionString = await PostgresTestServer.CreateDatabaseAsync();
        try
        {
            await using var host = CreateHost(connectionString, new FakeTelegramBotClient(), isSignUpOpen: false, botToken: null);

            FluentActions.Invoking(() => host.CreateClient()).Should().Throw<Exception>().Where(e => e.ToString().Contains("BotToken"));
        }
        finally
        {
            await PostgresTestServer.DropDatabaseAsync(connectionString);
        }
    }

    /// <summary>The cookie-only service host with trusted contacts on; a new browser's own code waits for a contact's press.</summary>
    private static readonly Dictionary<string, string?> TrustedContactSettings = new()
    {
        ["Identity:TrustedContacts:IsEnabled"] = "true",
        ["Identity:TrustedContacts:IsNewDeviceConfirmationRequired"] = "true",
    };

    private static WebApiTestHost<Program> CreateHost(
        string connectionString, FakeTelegramBotClient bot, bool isSignUpOpen, string? botToken = "123456:E2E-token", Action<IServiceCollection>? configure = null, Dictionary<string, string?>? settings = null)
    {
        var host = new WebApiTestHost<Program>
        {
            ConfigureConfigurationHook = configuration =>
            {
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["DatabaseSettings:ConnectionString"] = connectionString,
                    ["AllowedHosts"] = "localhost",
                    ["Logging:LogLevel:Default"] = "Warning",
                    ["Identity:SignUp:Mode"] = isSignUpOpen ? "Open" : "Invite",
                    ["Identity:Telegram:IsEnabled"] = "true",
                    ["Identity:Telegram:BotToken"] = botToken,
                    ["Identity:Telegram:BotUserName"] = "ocharo_e2e_bot",
                    ["Identity:Telegram:WebhookSecret"] = Secret,
                    ["Identity:Phone:AllowedCountries:0"] = "UZ",
                    ["Identity:Organizations:Roles:editor:0"] = "content:edit",
                    ["Identity:Otp:HashKey"] = "MDEyMzQ1Njc4OWFiY2RlZjAxMjM0NTY3ODlhYmNkZWY=",
                });
                if (settings is not null)
                    configuration.AddInMemoryCollection(settings);
            },
            ConfigureServicesHook = services =>
            {
                services.RemoveAll<ITelegramBotClient>();
                services.AddSingleton<ITelegramBotClient>(bot);
                configure?.Invoke(services);
            },
        };
        host.Clock.SetUtcNow(DateTimeOffset.UtcNow);
        return host;
    }

    /// <summary>A person holding <see cref="Phone"/> confirmed and linked to the bot; with the authenticator on, its raw key.</summary>
    private static async Task<byte[]> SeedPersonAsync(WebApiTestHost<Program> host, bool withTwoFactor)
    {
        await using var scope = host.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var person = new IdentityUserEntity { UserName = Phone, DisplayName = "Lola", PhoneNumber = Phone, IsPhoneNumberConfirmed = true };
        (await services.GetRequiredService<UserAccountService>().CreateAsync(person)).IsSuccess.Should().BeTrue();
        await services.GetRequiredService<ITelegramLinkRepository>().SaveLinkAsync(new IdentityTelegramLinkEntity
        {
            Id = Guid.CreateVersion7(),
            BotUserName = "ocharo_e2e_bot",
            PhoneNumber = Phone,
            ChatId = ChatId,
            TelegramUserId = ChatId,
            LinkedAt = DateTimeOffset.UtcNow,
        });
        if (!withTwoFactor)
            return [];

        var twoFactor = services.GetRequiredService<UserTwoFactorService>();
        var key = Base32Encoding.ToBytes(await twoFactor.ResetAuthenticatorKeyAsync(person));
        (await twoFactor.EnableAsync(person, TotpAt(host, key, steps: 0))).IsSuccess.Should().BeTrue();
        return key;
    }

    /// <summary>A second person holding <paramref name="phone"/> confirmed and linked to the bot's <paramref name="chatId"/>.</summary>
    private static async Task<Guid> AddPersonAsync(WebApiTestHost<Program> host, string name, string phone, long chatId)
    {
        await using var scope = host.Services.CreateAsyncScope();
        var person = new IdentityUserEntity { UserName = phone, DisplayName = name, PhoneNumber = phone, IsPhoneNumberConfirmed = true };
        (await scope.ServiceProvider.GetRequiredService<UserAccountService>().CreateAsync(person)).IsSuccess.Should().BeTrue();
        await scope.ServiceProvider.GetRequiredService<ITelegramLinkRepository>().SaveLinkAsync(new IdentityTelegramLinkEntity
        {
            Id = Guid.CreateVersion7(),
            BotUserName = "ocharo_e2e_bot",
            PhoneNumber = phone,
            ChatId = chatId,
            TelegramUserId = chatId,
            LinkedAt = DateTimeOffset.UtcNow,
        });
        return person.Id;
    }

    private static async Task<Guid> IdOfAsync(WebApiTestHost<Program> host, string phone)
    {
        await using var scope = host.Services.CreateAsyncScope();
        return (await scope.ServiceProvider.GetRequiredService<IUserRepository>().FindByConfirmedPhoneNumberAsync(phone))!.Id;
    }

    /// <summary>Makes the holder of <paramref name="contactPhone"/> a trusted contact of <paramref name="userId"/>.</summary>
    private static async Task RecordContactAsync(WebApiTestHost<Program> host, Guid userId, string contactPhone)
    {
        var contactId = await IdOfAsync(host, contactPhone);
        await using var scope = host.Services.CreateAsyncScope();
        (await scope.ServiceProvider.GetRequiredService<TrustedContactService>().RecordAsync(userId, contactId, contactId)).IsSuccess.Should().BeTrue();
    }

    /// <summary>The refusal <c>RequireMode</c> gives a bearer request on a cookie-only host: <c>400 BearerSignInUnsupported</c>.</summary>
    private static async Task AssertBearerRefusedAsync(HttpResponseMessage response)
    {
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest, await response.Content.ReadAsStringAsync());
        (await IdentityCodeAsync(response)).Should().Be("BearerSignInUnsupported");
    }

    private static async Task<JsonElement> DataAsync(HttpResponseMessage response)
    {
        using (response)
        {
            var body = await response.Content.ReadAsStringAsync();
            response.StatusCode.Should().Be(HttpStatusCode.OK, body);
            using var document = JsonDocument.Parse(body);
            return document.RootElement.GetProperty("data").Clone();
        }
    }

    private static string CallbackUpdate(string data, long fromId) => $$"""
        {
          "update_id": {{TelegramUpdateIds.Next()}},
          "callback_query": {
            "id": "press-1",
            "from": { "id": {{fromId}}, "is_bot": false, "first_name": "Contact", "language_code": "en" },
            "chat_instance": "1",
            "data": "{{data}}"
          }
        }
        """;

    private static async Task LockAsync(WebApiTestHost<Program> host, DateTimeOffset? end)
    {
        await using var scope = host.Services.CreateAsyncScope();
        var person = await scope.ServiceProvider.GetRequiredService<IUserRepository>().FindByConfirmedPhoneNumberAsync(Phone);
        (await scope.ServiceProvider.GetRequiredService<UserLockoutService>().LockUntilAsync(person!, end)).IsSuccess.Should().BeTrue();
    }

    /// <summary>The authenticator code <paramref name="steps"/> (0 or 1) after the current step; enabling spends step 0, so a sign-in takes 1.</summary>
    private static string TotpAt(WebApiTestHost<Program> host, byte[] key, int steps)
    {
        host.Clock.SetUtcNow(DateTimeOffset.UtcNow);
        return new Totp(key).ComputeTotp(DateTime.UtcNow.AddSeconds(30 * steps));
    }

    private static async Task<JsonElement> SendAsync(HttpClient client, string phone)
    {
        using var response = await client.PostAsJsonAsync("/api/account/phone-sign-in/send", new { phone });
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.GetProperty("data").Clone();
    }

    private static async Task<string?> IdentityCodeAsync(HttpResponseMessage response)
    {
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return problem.RootElement.TryGetProperty("identityCode", out var code) ? code.GetString() : null;
    }

    private static async Task<HttpResponseMessage> PostUpdateAsync(HttpClient client, string update, string? secret = Secret)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/telegram/webhook") { Content = new StringContent(update, Encoding.UTF8, "application/json") };
        if (secret is not null)
            request.Headers.Add("X-Telegram-Bot-Api-Secret-Token", secret);
        return await client.SendAsync(request);
    }

    private static string StartUpdate(string url) => Update($$"""
        "text": "/start {{url[(url.IndexOf('=') + 1)..]}}"
        """);

    private static string ContactUpdate(string phone) => Update($$"""
        "contact": { "phone_number": "{{phone}}", "first_name": "Lola", "user_id": {{ChatId}} }
        """);

    private static string Update(string body) => $$"""
        {
          "update_id": {{TelegramUpdateIds.Next()}},
          "message": {
            "message_id": 1,
            "date": 1793520000,
            "chat": { "id": {{ChatId}}, "type": "private", "first_name": "Lola" },
            "from": { "id": {{ChatId}}, "is_bot": false, "first_name": "Lola", "language_code": "en" },
            {{body}}
          }
        }
        """;
}
