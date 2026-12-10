using Microsoft.Extensions.Options;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Core.OneTimeCodes;
using WoD.Sdk.Beta.Be.Identity.Core.InviteSignUp;
using WoD.Sdk.Beta.Be.Identity.Core.PhoneSignIn;
using WoD.Sdk.Beta.Be.Identity.Core.ProfilePictures;
using WoD.Sdk.Beta.Be.Identity.Core.TrustedContacts;
using WoD.Sdk.Beta.Be.Identity.OidcServer;
using WoD.Sdk.Beta.Be.Identity.Telegram;

namespace Identity.Api.Configurations;

public static partial class HostConfiguration
{
    /// <summary>
    /// Hosts sign-in by phone with a code the instance's own Telegram bot sends: one-time codes in the database, shared by
    /// every instance, the phone slice with its allowed countries, and the bot's links. Everything is registered; the bot
    /// and both routes run only while <c>Identity:Telegram:IsEnabled</c> is on.
    /// </summary>
    /// <remarks>
    ///   - the bot's token, user name and webhook secret come from <c>Identity:Telegram</c>; on, a missing one stops the start
    ///   - the bot's updates arrive by webhook (<c>Identity:Telegram:UpdateMode</c> <c>Webhook</c>, the default), which a deployed
    ///     boot registers with Telegram at <c>{https origin of Identity:Server:Issuer}/api/telegram/webhook</c> unless
    ///     <c>Identity:Telegram:WebhookUrl</c> names another address, or by polling (<c>Polling</c>), which only a local run allows
    ///   - the code key comes from <c>Identity:Otp:HashKey</c>, which a deployed boot requires while the bot is on
    ///   - the allowed countries come from <c>Identity:Phone:AllowedCountries</c>; empty allows every country the list knows
    ///   - an invitation's sign-up page asks for the profile <c>Identity:SignUp:Profile</c> names, its picture under
    ///     <c>Identity:ProfilePictures</c>, then verifies the phone through the bot with no code typed; pictures live in the
    ///     identity database and reach apps as the <c>picture</c> claim, a link on the issuer's origin
    ///   - trusted contacts (<c>Identity:TrustedContacts</c>, off by default) let an invitation name a contact whose Telegram
    ///     receives the sign-up's and later sign-ins' codes, and an account add or change its own phone through the bot
    ///   - while they are on, a browser an account hasn't used waits for a contact's press before a sign-in by the account's own
    ///     code (<c>Identity:TrustedContacts:IsNewDeviceConfirmationRequired</c>, on by default)
    ///   - a local run signs in by phone through a dev bot of its own (<c>identity.local.env</c> or
    ///     <c>appsettings.Local.json</c>), never a fake one: fakes live in the test projects
    /// </remarks>
    private static WebApplicationBuilder AddPhoneSignInByTelegram(this WebApplicationBuilder builder)
    {
        var identity = new IdentityBuilder(builder.Services)
            .AddDatabaseOtpStore()
            .AddPhoneSignIn()
            .AddProfilePictures()
            .AddInviteSignUp()
            .AddTrustedContacts();
        identity.Services.AddOptions<TelegramBotOptions>().PostConfigure<OidcServerOptions>((telegram, server) =>
        {
            // Telegram delivers to HTTPS only, so a plain-HTTP issuer (a local check) derives no address.
            if (OriginOf(server) is { } origin && origin.StartsWith(Uri.UriSchemeHttps + "://", StringComparison.OrdinalIgnoreCase))
                telegram.WebhookUrl ??= origin + TelegramWebhookEndpointRouteBuilderExtensions.DefaultPattern;
        });
        return builder;
    }

    /// <summary>Maps the phone sign-in routes under <see cref="AccountPath"/> and the bot's webhook.</summary>
    private static WebApplication MapPhoneSignInByTelegram(this WebApplication app)
    {
        app.MapGroup(AccountPath).MapPhoneSignInEndpoints().MapInviteSignUpEndpoints().MapTrustedContactEndpoints();
        app.MapTelegramWebhook(TelegramWebhookEndpointRouteBuilderExtensions.DefaultPattern);
        return app;
    }
}
