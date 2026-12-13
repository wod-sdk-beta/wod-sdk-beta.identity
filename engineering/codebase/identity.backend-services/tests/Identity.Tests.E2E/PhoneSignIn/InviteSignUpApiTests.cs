using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OtpNet;
using SkiaSharp;
using Telegram.Bot;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Core.Admin;
using WoD.Sdk.Beta.Be.Identity.Core.Invitations;
using WoD.Sdk.Beta.Be.Identity.Core.Organizations;
using WoD.Sdk.Beta.Be.Identity.Core.TwoFactor;
using WoD.Sdk.Beta.Be.Identity.Otp;
using WoD.Sdk.Beta.Be.Identity.Otp.Models;
using WoD.Sdk.Beta.Be.Identity.Telegram;
using WoD.Sdk.Beta.Be.Testing;

namespace Identity.Tests.E2E.PhoneSignIn;

/// <summary>
/// Sign-up from an invitation an owner made, through the real service with a fake bot: the declaration asks for a name and a picture;
/// the start route checks both and answers the bot link; the shared contact proves the phone, creates the person and joins
/// the organization; the browser's poll signs it in once; the picture is served as WebP; the invitation is spent.
/// </summary>
public sealed class InviteSignUpApiTests
{
    private const string Phone = "+998901234567";
    private const string Secret = "hook-secret_e2e";
    private const long ChatId = 6161;
    private const string OwnerPhone = "+998907777777";
    private const long OwnerChat = 6262;

    [Fact]
    public async Task InviteSignUp_ShouldJoinThroughTheBot_SignTheBrowserInOnce_AndKeepThePicture()
    {
        var connectionString = await PostgresTestServer.CreateDatabaseAsync();
        try
        {
            var bot = new FakeTelegramBotClient();
            await using var host = CreateHost(connectionString, bot);
            using var browser = Client(host);
            var (organizationId, token) = await InviteAsync(host);

            var options = await DataAsync(await browser.GetAsync("/api/account/sign-in-options"));
            var profile = options.GetProperty("signUpProfile");
            profile.GetProperty("displayName").GetString().Should().Be("required");
            profile.GetProperty("picture").GetString().Should().Be("required");
            profile.GetProperty("pictureRules").GetProperty("acceptedTypes").EnumerateArray().Select(type => type.GetString())
                .Should().Equal("image/jpeg", "image/png", "image/webp");

            (await CodeOfAsync(await StartAsync(browser, token, name: null, Png(400, 300)))).Should().Be("DisplayNameRequired");
            (await CodeOfAsync(await StartAsync(browser, token, "Maftuna", Encoding.ASCII.GetBytes("GIF89a......")))).Should().Be("PictureUnsupportedType");
            (await CodeOfAsync(await StartAsync(browser, token, "Maftuna", Png(100, 100)))).Should().Be("PictureTooSmall");

            using var started = await StartAsync(browser, token, " Maftuna Karimova ", Png(400, 300));
            var link = (await DataAsync(started)).GetProperty("telegramLinkUrl").GetString()!;
            link.Should().StartWith("https://t.me/ocharo_e2e_bot?start=");
            (await StatusAsync(browser)).GetProperty("status").GetString().Should().Be("pending");
            using (var stranger = Client(host))
                (await stranger.GetAsync("/api/account/invitations/sign-up/status")).StatusCode.Should().Be(HttpStatusCode.NotFound, "only the starting browser reads it");

            (await PostUpdateAsync(browser, StartUpdate(link))).StatusCode.Should().Be(HttpStatusCode.OK);
            bot.To(ChatId).Last().Text.Should().Contain("finish signing up");
            (await PostUpdateAsync(browser, ContactUpdate("998901234567"))).StatusCode.Should().Be(HttpStatusCode.OK);
            bot.To(ChatId).Last().Text.Should().Contain("Your number is verified");

            var done = await StatusAsync(browser);
            done.GetProperty("status").GetString().Should().Be("completed");
            done.GetProperty("isSignedIn").GetBoolean().Should().BeTrue();
            var info = await DataAsync(await browser.GetAsync("/api/account/manage/info"));
            var userId = Guid.Parse(info.GetProperty("userId").GetString()!);
            (await browser.GetAsync("/api/account/invitations/sign-up/status")).StatusCode.Should().Be(HttpStatusCode.NotFound, "a finished sign-up clears the cookie");

            await using (var scope = host.Services.CreateAsyncScope())
            {
                var person = (await scope.ServiceProvider.GetRequiredService<UserAccountService>().FindByIdAsync(userId))!;
                person.Should().BeEquivalentTo(new { DisplayName = "Maftuna Karimova", PhoneNumber = Phone, IsPhoneNumberConfirmed = true, Email = (string?)null }, o => o.ExcludingMissingMembers());
                var organizations = scope.ServiceProvider.GetRequiredService<OrganizationService>();
                (await organizations.GetRoleAsync((await organizations.FindByIdAsync(organizationId))!, person)).Should().Be("editor");
            }

            using var picture = await browser.GetAsync($"/api/account/pictures/{userId}");
            picture.StatusCode.Should().Be(HttpStatusCode.OK);
            picture.Content.Headers.ContentType!.MediaType.Should().Be("image/webp");
            var bytes = await picture.Content.ReadAsByteArrayAsync();
            Encoding.ASCII.GetString(bytes, 8, 4).Should().Be("WEBP");
            using (var decoded = SKBitmap.Decode(bytes))
                (decoded.Width, decoded.Height).Should().Be((512, 512));

            (await CodeOfAsync(await StartAsync(Client(host), token, "Maftuna", Png(400, 300)))).Should().Be("InvitationAccepted", "the invitation is spent");
        }
        finally
        {
            await PostgresTestServer.DropDatabaseAsync(connectionString);
        }
    }

    [Fact]
    public async Task Status_ShouldReportNotSignedIn_ForAPersonWithASecondFactor()
    {
        var connectionString = await PostgresTestServer.CreateDatabaseAsync();
        try
        {
            var bot = new FakeTelegramBotClient();
            await using var host = CreateHost(connectionString, bot, configure: services => new IdentityBuilder(services).AddTwoFactor(options => options.Issuer = "E2E"));
            using var browser = Client(host);
            var (organizationId, token) = await InviteAsync(host);
            var personId = await SeedPersonWithTwoFactorAsync(host);

            var link = (await DataAsync(await StartAsync(browser, token, "Maftuna", Png(400, 300)))).GetProperty("telegramLinkUrl").GetString()!;
            (await PostUpdateAsync(browser, StartUpdate(link))).StatusCode.Should().Be(HttpStatusCode.OK);
            (await PostUpdateAsync(browser, ContactUpdate("998901234567"))).StatusCode.Should().Be(HttpStatusCode.OK);

            var done = await StatusAsync(browser);

            done.GetProperty("status").GetString().Should().Be("completed", "the person joined all the same");
            done.GetProperty("isSignedIn").GetBoolean().Should().BeFalse("a person with a second factor signs in themselves");
            (await browser.GetAsync("/api/account/manage/info")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            await using var scope = host.Services.CreateAsyncScope();
            (await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Memberships.AnyAsync(m => m.UserId == personId && m.OrganizationId == organizationId)).Should().BeTrue();
        }
        finally
        {
            await PostgresTestServer.DropDatabaseAsync(connectionString);
        }
    }

    [Fact]
    public async Task Status_ShouldSendNoCode_ForAPersonWhoseSecondFactorIsDelivered()
    {
        var connectionString = await PostgresTestServer.CreateDatabaseAsync();
        try
        {
            var bot = new FakeTelegramBotClient();
            var codes = new SentCodes();
            await using var host = CreateHost(connectionString, bot, configure: services =>
            {
                new IdentityBuilder(services).AddTwoFactor(options =>
                {
                    options.Issuer = "E2E";
                    options.Methods["sms"] = new TwoFactorMethodOptions { Channel = OtpChannelNameConstants.Sms };
                });
                services.AddKeyedSingleton<IOtpDeliveryHandler>(OtpChannelNameConstants.Sms, codes);
            });
            using var browser = Client(host);
            var (_, token) = await InviteAsync(host);
            await SeedPersonWithTwoFactorAsync(host, preferred: "sms");

            var link = (await DataAsync(await StartAsync(browser, token, "Maftuna", Png(400, 300)))).GetProperty("telegramLinkUrl").GetString()!;
            (await PostUpdateAsync(browser, StartUpdate(link))).StatusCode.Should().Be(HttpStatusCode.OK);
            (await PostUpdateAsync(browser, ContactUpdate("998901234567"))).StatusCode.Should().Be(HttpStatusCode.OK);

            var done = await StatusAsync(browser);

            done.GetProperty("status").GetString().Should().Be("completed");
            done.GetProperty("isSignedIn").GetBoolean().Should().BeFalse("a person with a second factor signs in themselves");
            codes.Sent.Should().BeEmpty("a poll is a GET: the second factor's code goes out only when the person asks to sign in");
        }
        finally
        {
            await PostgresTestServer.DropDatabaseAsync(connectionString);
        }
    }

    [Fact]
    public async Task InviteSignUp_ShouldRefuseAnUnknownVerification_AndSpendNothing()
    {
        var connectionString = await PostgresTestServer.CreateDatabaseAsync();
        try
        {
            var bot = new FakeTelegramBotClient();
            await using var host = CreateHost(connectionString, bot);
            using var browser = Client(host);
            var (_, token) = await InviteAsync(host);

            using var refused = await StartAsync(browser, token, "Maftuna", Png(400, 300), verification: "carrier-pigeon");

            refused.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await CodeOfAsync(refused)).Should().Be("InvalidSignUpVerification");
            (await browser.GetAsync("/api/account/invitations/sign-up/status")).StatusCode.Should().Be(HttpStatusCode.NotFound, "no sign-up started, so no cookie was set");
            (await DataAsync(await StartAsync(browser, token, "Maftuna", Png(400, 300)))).GetProperty("telegramLinkUrl").GetString().Should().StartWith("https://t.me/", "the invitation is still unspent");
        }
        finally
        {
            await PostgresTestServer.DropDatabaseAsync(connectionString);
        }
    }

    [Fact]
    public async Task Verify_ShouldStartASessionNamingTheContact_AndRememberTheDevice()
    {
        var connectionString = await PostgresTestServer.CreateDatabaseAsync();
        try
        {
            var bot = new FakeTelegramBotClient();
            await using var host = CreateHost(connectionString, bot, withContacts: true);
            using var browser = Client(host);
            var (ownerId, token) = await InviteThroughContactAsync(host);

            var started = await DataAsync(await StartAsync(browser, token, "Maftuna", Png(400, 300), verification: "trusted-contact"));
            started.GetProperty("isCodeSentToTrustedContact").GetBoolean().Should().BeTrue();
            using var verified = await browser.PostAsJsonAsync("/api/account/invitations/sign-up/verify?clientId=desk", new { code = bot.LastCode(OwnerChat), isPersistent = false });

            verified.StatusCode.Should().Be(HttpStatusCode.NoContent, await verified.Content.ReadAsStringAsync());
            (await browser.GetAsync("/api/account/manage/info")).StatusCode.Should().Be(HttpStatusCode.OK);
            await using var scope = host.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            (await context.Sessions.SingleAsync()).TrustedContactUserId.Should().Be(ownerId, "the session names the contact who vouched");
            (await context.KnownDevices.SingleAsync()).ConfirmedByUserId.Should().Be(ownerId, "the contact's code makes the browser known");
        }
        finally
        {
            await PostgresTestServer.DropDatabaseAsync(connectionString);
        }
    }

    private static WebApiTestHost<Program> CreateHost(
        string connectionString, FakeTelegramBotClient bot, bool withContacts = false, Action<IServiceCollection>? configure = null)
    {
        var settings = new Dictionary<string, string?>
        {
                ["DatabaseSettings:ConnectionString"] = connectionString,
                ["AllowedHosts"] = "localhost",
                ["Logging:LogLevel:Default"] = "Warning",
                ["Identity:Server:Issuer"] = "https://localhost/",
                ["Identity:SignUp:Mode"] = "Invite",
                ["Identity:SignUp:Profile:DisplayName"] = "Required",
                ["Identity:SignUp:Profile:Picture"] = "Required",
                ["Identity:Methods:Password:IsEnabled"] = "false",
                ["Identity:Methods:Email:IsEnabled"] = "false",
                ["Identity:Telegram:IsEnabled"] = "true",
                ["Identity:Telegram:BotToken"] = "123456:E2E-token",
                ["Identity:Telegram:BotUserName"] = "ocharo_e2e_bot",
                ["Identity:Telegram:WebhookSecret"] = Secret,
                ["Identity:Phone:AllowedCountries:0"] = "UZ",
                ["Identity:Otp:HashKey"] = "MDEyMzQ1Njc4OWFiY2RlZjAxMjM0NTY3ODlhYmNkZWY=",
                ["Identity:Otp:OriginRateLimitWindow"] = "00:00:00",
        };
        if (withContacts)
        {
            settings["Identity:TrustedContacts:IsEnabled"] = "true";
            settings["Identity:TrustedContacts:IsNewDeviceConfirmationRequired"] = "true";
        }

        var host = new WebApiTestHost<Program>
        {
            ConfigureConfigurationHook = configuration => configuration.AddInMemoryCollection(settings),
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

    /// <summary>A person holding the sign-up's number confirmed, with the authenticator on, so a sign-in as them needs a code; <paramref name="preferred"/> names the method that code comes by.</summary>
    private static async Task<Guid> SeedPersonWithTwoFactorAsync(WebApiTestHost<Program> host, string? preferred = null)
    {
        await using var scope = host.Services.CreateAsyncScope();
        var person = new IdentityUserEntity { UserName = Phone, DisplayName = "Maftuna", PhoneNumber = Phone, IsPhoneNumberConfirmed = true };
        (await scope.ServiceProvider.GetRequiredService<UserAccountService>().CreateAsync(person)).IsSuccess.Should().BeTrue();
        var twoFactor = scope.ServiceProvider.GetRequiredService<UserTwoFactorService>();
        var key = Base32Encoding.ToBytes(await twoFactor.ResetAuthenticatorKeyAsync(person));
        host.Clock.SetUtcNow(DateTimeOffset.UtcNow);
        (await twoFactor.EnableAsync(person, new Totp(key).ComputeTotp(DateTime.UtcNow))).IsSuccess.Should().BeTrue();
        if (preferred is not null)
            (await scope.ServiceProvider.GetRequiredService<UserTwoFactorMethodService>().SetPreferredMethodAsync(person, preferred)).IsSuccess.Should().BeTrue();

        return person.Id;
    }

    /// <summary>The instance admin, owner of Ocharo with their number linked to the bot, and an invitation naming them the trusted contact.</summary>
    private static async Task<(Guid OwnerId, string Token)> InviteThroughContactAsync(WebApiTestHost<Program> host)
    {
        await using var scope = host.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var created = await ActivatorUtilities.CreateInstance<InstanceAdminService>(services)
            .CreateAsync(new InstanceAdminRequest { DisplayName = "Sultonbek", PhoneNumber = OwnerPhone });
        created.Status.Should().Be(InstanceAdminStatus.Created, created.Error);
        var owner = (await services.GetRequiredService<UserAccountService>().FindByIdAsync(created.UserId!.Value))!;
        var organization = new IdentityOrganizationEntity { Name = "Ocharo", Slug = "ocharo" };
        (await services.GetRequiredService<OrganizationService>().CreateAsync(organization, owner)).IsSuccess.Should().BeTrue();
        await services.GetRequiredService<ITelegramLinkRepository>().SaveLinkAsync(new IdentityTelegramLinkEntity
        {
            Id = Guid.CreateVersion7(),
            BotUserName = "ocharo_e2e_bot",
            PhoneNumber = OwnerPhone,
            ChatId = OwnerChat,
            TelegramUserId = OwnerChat,
            LinkedAt = DateTimeOffset.UtcNow,
        });
        var invited = await services.GetRequiredService<InvitationService>().CreateAsync(organization, owner, "editor", phoneNumber: null, email: null, trustedContactUserId: owner.Id);
        invited.IsSuccess.Should().BeTrue();
        return (owner.Id, invited.Token!);
    }

    /// <summary>Keeps every code the delivery channel was asked to send instead of sending it.</summary>
    private sealed class SentCodes : IOtpDeliveryHandler
    {
        public ConcurrentQueue<OtpDeliveryEnvelopeModel> Sent { get; } = new();

        public Task<OtpDeliveryResult> SendAsync(OtpDeliveryEnvelopeModel envelope, CancellationToken cancellationToken = default)
        {
            Sent.Enqueue(envelope);
            return Task.FromResult(new OtpDeliveryResult { IsSuccess = true });
        }
    }

    private static HttpClient Client(WebApiTestHost<Program> host)
        => host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = true });

    /// <summary>
    /// Makes the instance admin as <c>admin create</c> does, who makes Ocharo and then an editor invitation as the console
    /// does; the organization and the token.
    /// </summary>
    private static async Task<(Guid OrganizationId, string Token)> InviteAsync(WebApiTestHost<Program> host)
    {
        await using var scope = host.Services.CreateAsyncScope();
        var created = await ActivatorUtilities.CreateInstance<InstanceAdminService>(scope.ServiceProvider)
            .CreateAsync(new InstanceAdminRequest { DisplayName = "Sultonbek", PhoneNumber = "+998907777777" });
        created.Status.Should().Be(InstanceAdminStatus.Created, created.Error);
        var owner = (await scope.ServiceProvider.GetRequiredService<UserAccountService>().FindByIdAsync(created.UserId!.Value))!;
        var organization = new IdentityOrganizationEntity { Name = "Ocharo", Slug = "ocharo" };
        (await scope.ServiceProvider.GetRequiredService<OrganizationService>().CreateAsync(organization, owner)).IsSuccess.Should().BeTrue();
        var invited = await scope.ServiceProvider.GetRequiredService<InvitationService>().CreateAsync(organization, owner, "editor", phoneNumber: null, email: null);
        invited.IsSuccess.Should().BeTrue();
        return (organization.Id, invited.Token!);
    }

    private static async Task<HttpResponseMessage> StartAsync(HttpClient client, string token, string? name, byte[] picture, string? verification = null)
    {
        using var form = new MultipartFormDataContent();
        if (verification is not null)
            form.Add(new StringContent(verification), "verification");
        if (name is not null)
            form.Add(new StringContent(name), "displayName");
        var file = new ByteArrayContent(picture);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(file, "picture", "me.png");
        return await client.PostAsync($"/api/account/invitations/{token}/sign-up?clientId=desk", form);
    }

    private static async Task<JsonElement> StatusAsync(HttpClient client) => await DataAsync(await client.GetAsync("/api/account/invitations/sign-up/status"));

    private static async Task<JsonElement> DataAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.OK, body);
        using var document = JsonDocument.Parse(body);
        return document.RootElement.GetProperty("data").Clone();
    }

    private static async Task<string?> CodeOfAsync(HttpResponseMessage response)
    {
        using (response)
        {
            using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return problem.RootElement.TryGetProperty("identityCode", out var code) ? code.GetString() : null;
        }
    }

    private static byte[] Png(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.Teal);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static async Task<HttpResponseMessage> PostUpdateAsync(HttpClient client, string update)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/telegram/webhook") { Content = new StringContent(update, Encoding.UTF8, "application/json") };
        request.Headers.Add("X-Telegram-Bot-Api-Secret-Token", Secret);
        return await client.SendAsync(request);
    }

    private static string StartUpdate(string url) => Update($$"""
        "text": "/start {{url[(url.IndexOf('=') + 1)..]}}"
        """);

    private static string ContactUpdate(string phone) => Update($$"""
        "contact": { "phone_number": "{{phone}}", "first_name": "Maftuna", "user_id": {{ChatId}} }
        """);

    private static string Update(string body) => $$"""
        {
          "update_id": {{TelegramUpdateIds.Next()}},
          "message": {
            "message_id": 1,
            "date": 1793520000,
            "chat": { "id": {{ChatId}}, "type": "private", "first_name": "Maftuna" },
            "from": { "id": {{ChatId}}, "is_bot": false, "first_name": "Maftuna", "language_code": "en" },
            {{body}}
          }
        }
        """;
}
