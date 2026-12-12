using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using AwesomeAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using WoD.Sdk.Beta.Be.Identity.Core.Endpoints;

namespace WoD.Sdk.Beta.Be.Identity.Tests.Accounts;

/// <summary>
/// <c>manage/2fa/methods/{method}/enable</c> takes the same enrolment proof and limits as <c>manage/2fa/enable</c>, for the
/// authenticator and for a delivered method alike: with two-factor off the password (or a fresh sign-in) first; with it on a
/// code judged against the lockout. The guards of every route under <c>manage/2fa</c> are listed in one test.
/// </summary>
public sealed partial class AccountEndpointTests
{
    [Fact]
    public async Task TwoFactorRoutes_ShouldEachRequireASignedInPerson_AndTakeTheCredentialLimitUnlessTheyCheckNothing()
    {
        await using var app = await StartAsync();

        var routes = app.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(route => route.RoutePattern.RawText!.StartsWith("/account/manage/2fa", StringComparison.Ordinal))
            .ToList();

        routes.Select(route => route.RoutePattern.RawText).Should().BeEquivalentTo(
            "/account/manage/2fa", "/account/manage/2fa/authenticator", "/account/manage/2fa/enable", "/account/manage/2fa/disable",
            "/account/manage/2fa/recovery-codes", "/account/manage/2fa/preferred", "/account/manage/2fa/methods/{method}/send",
            "/account/manage/2fa/methods/{method}/enable");
        foreach (var route in routes)
        {
            var pattern = route.RoutePattern.RawText!;
            route.Metadata.GetOrderedMetadata<IAuthorizeData>().Should().NotBeEmpty($"{pattern} is for the signed-in person");
            var isPost = route.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Contains("POST");

            // The status read and the preferred-method choice check no credential and send no code.
            if (isPost && !pattern.EndsWith("/preferred", StringComparison.Ordinal))
            {
                route.Metadata.GetOrderedMetadata<EnableRateLimitingAttribute>()
                    .Should().Contain(limit => limit.PolicyName == AccountRateLimitPolicyConstants.Credentials, $"{pattern} checks a credential or sends a code");
            }
        }
    }

    [Fact]
    public async Task EnableMethod_Authenticator_ShouldAskThePassword_WhenTwoFactorIsOff_AndCountWrongOnesTowardTheLockout()
    {
        await using var app = await StartAsync();
        var client = await SignedInAsync(app, "abe@example.test");
        var setup = await Data(await client.PostAsync("/account/manage/2fa/authenticator", null));
        var key = OtpNet.Base32Encoding.ToBytes(setup.GetProperty("sharedKey").GetString());

        // A stolen session cannot enrol an authenticator through this route either.
        using var bare = await client.PostAsJsonAsync("/account/manage/2fa/methods/authenticator/enable", new { code = TotpCodes.At(key, 0) });
        bare.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await bare.Content.ReadAsStringAsync()).Should().Contain("PasswordMismatch");
        (await Data(await client.GetAsync("/account/manage/2fa"))).GetProperty("isEnabled").GetBoolean().Should().BeFalse();

        var statuses = new List<HttpStatusCode>();
        for (var attempt = 0; attempt < 5; attempt++)
            statuses.Add((await client.PostAsJsonAsync("/account/manage/2fa/methods/authenticator/enable", new { code = TotpCodes.At(key, 0), password = "not the password" })).StatusCode);

        statuses.Take(3).Should().AllBeEquivalentTo(HttpStatusCode.Forbidden);
        statuses[^1].Should().Be(HttpStatusCode.TooManyRequests, "the wrong passwords reached the lockout's maximum");
        using var locked = await client.PostAsJsonAsync("/account/manage/2fa/methods/authenticator/enable", new { code = TotpCodes.At(key, 0), password = Password });
        locked.StatusCode.Should().Be(HttpStatusCode.TooManyRequests, "a locked account is refused even with the right password");
        (await Data(await client.GetAsync("/account/manage/2fa"))).GetProperty("isEnabled").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task EnableMethod_Authenticator_ShouldAcceptTheCurrentPassword()
    {
        await using var app = await StartAsync();
        var client = await SignedInAsync(app, "bea@example.test");
        var setup = await Data(await client.PostAsync("/account/manage/2fa/authenticator", null));
        var key = OtpNet.Base32Encoding.ToBytes(setup.GetProperty("sharedKey").GetString());

        var enabled = await Data(await client.PostAsJsonAsync("/account/manage/2fa/methods/authenticator/enable", new { code = TotpCodes.At(key, 0), password = Password }));

        enabled.GetProperty("recoveryCodes").GetArrayLength().Should().Be(10);
        var status = await Data(await client.GetAsync("/account/manage/2fa"));
        status.GetProperty("isEnabled").GetBoolean().Should().BeTrue();
        status.GetProperty("preferredMethod").GetString().Should().Be("authenticator");
    }

    [Fact]
    public async Task EnableMethod_Authenticator_ShouldAskAPasswordlessAccountToSignInAgain()
    {
        await using var app = await StartAsync();
        var client = await SignedInAsync(app, "cal@example.test");
        var setup = await Data(await client.PostAsync("/account/manage/2fa/authenticator", null));
        var key = OtpNet.Base32Encoding.ToBytes(setup.GetProperty("sharedKey").GetString());
        await StripPasswordAsync(app);

        using var refused = await client.PostAsJsonAsync("/account/manage/2fa/methods/authenticator/enable", new { code = TotpCodes.At(key, 0), password = Password });

        refused.StatusCode.Should().Be(HttpStatusCode.Forbidden, "a bearer token has no fresh session and a password proves nothing here");
        (await refused.Content.ReadAsStringAsync()).Should().Contain("ReauthenticationRequired");
        (await Data(await client.GetAsync("/account/manage/2fa"))).GetProperty("isEnabled").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task EnableMethod_Authenticator_ShouldCountWrongCodesTowardTheLockout_WhenTwoFactorIsOn()
    {
        await using var app = await StartAsync();
        var (client, _, recovery) = await EnableTwoFactorAsync(app, "dex@example.test");
        (await client.PostAsJsonAsync("/account/manage/2fa/authenticator", new { recoveryCode = recovery[0] })).StatusCode.Should().Be(HttpStatusCode.OK);

        var statuses = new List<HttpStatusCode>();
        for (var attempt = 0; attempt < 6; attempt++)
            statuses.Add((await client.PostAsJsonAsync("/account/manage/2fa/methods/authenticator/enable", new { code = "000000" })).StatusCode);

        statuses[0].Should().NotBe(HttpStatusCode.TooManyRequests, "a first wrong code is refused, not locked out");
        statuses[^1].Should().Be(HttpStatusCode.TooManyRequests, "guesses at the code count toward the lockout like any second-factor proof");
    }

    [Fact]
    public async Task EnableMethod_Email_ShouldAskThePassword_WhenTwoFactorIsOff_AndCountWrongCodesTowardTheLockout_WhenItIsOn()
    {
        await using var app = await StartAsync(DeliveredEmailMethod());
        var client = await ConfirmedSignedInAsync(app, "eli@example.test");
        await Data(await client.PostAsync("/account/manage/2fa/methods/email/send", null));
        var code = CodeOf(app.Mail.Sent.Last());

        // Off: the delivered code alone, which a stolen session could not read, is not the whole proof; the password is.
        using var bare = await client.PostAsJsonAsync("/account/manage/2fa/methods/email/enable", new { code });
        bare.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await bare.Content.ReadAsStringAsync()).Should().Contain("PasswordMismatch");
        using var wrongPassword = await client.PostAsJsonAsync("/account/manage/2fa/methods/email/enable", new { code, password = "not the password" });
        wrongPassword.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await Data(await client.GetAsync("/account/manage/2fa"))).GetProperty("isEnabled").GetBoolean().Should().BeFalse();

        (await Data(await client.PostAsJsonAsync("/account/manage/2fa/methods/email/enable", new { code, password = Password })))
            .GetProperty("recoveryCodes").GetArrayLength().Should().Be(10, "the refused calls did not spend the code");
        (await Data(await client.GetAsync("/account/manage/2fa"))).GetProperty("isEnabled").GetBoolean().Should().BeTrue();

        // On: wrong codes count toward the lockout.
        var statuses = new List<HttpStatusCode>();
        for (var attempt = 0; attempt < 6; attempt++)
            statuses.Add((await client.PostAsJsonAsync("/account/manage/2fa/methods/email/enable", new { code = "WRONG123" })).StatusCode);

        statuses[0].Should().NotBe(HttpStatusCode.TooManyRequests, "a first wrong code is refused, not locked out");
        statuses[^1].Should().Be(HttpStatusCode.TooManyRequests, "guesses at a delivered code count toward the lockout");
    }

    [Fact]
    public async Task EnableMethod_Email_ShouldAskAPasswordlessAccountToSignInAgain()
    {
        await using var app = await StartAsync(DeliveredEmailMethod());
        var client = await ConfirmedSignedInAsync(app, "fay@example.test");
        await Data(await client.PostAsync("/account/manage/2fa/methods/email/send", null));
        var code = CodeOf(app.Mail.Sent.Last());
        await StripPasswordAsync(app);

        using var refused = await client.PostAsJsonAsync("/account/manage/2fa/methods/email/enable", new { code, password = Password });

        refused.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await refused.Content.ReadAsStringAsync()).Should().Contain("ReauthenticationRequired");
        (await Data(await client.GetAsync("/account/manage/2fa"))).GetProperty("isEnabled").GetBoolean().Should().BeFalse();
    }

    private static Dictionary<string, string?> DeliveredEmailMethod() => new()
    {
        ["Identity:TwoFactor:Methods:email:Channel"] = "email",
        ["Identity:TwoFactor:Methods:email:Code:Kind"] = "Alphanumeric",
        ["Identity:TwoFactor:Methods:email:Code:Length"] = "8",
        ["Identity:Otp:RateLimitWindow"] = "00:00:00",
        ["Identity:Otp:Messages:AppName"] = "Tests",
    };

    /// <summary>A client holding the bearer token of a person whose email is confirmed, so a delivered method can reach it.</summary>
    private static async Task<HttpClient> ConfirmedSignedInAsync(AccountApp app, string email)
    {
        var client = app.Server.CreateClient();
        await client.PostAsJsonAsync("/account/sign-up", new { email, password = Password });
        var confirmation = app.Mail.Sent.Last(message => message.Subject == "Confirm your email");
        await client.GetAsync("/account/confirm-email" + new Uri(LinkPattern().Match(confirmation.TextBody!).Value).Query);
        var access = (await Data(await client.PostAsJsonAsync("/account/sign-in", new { identifier = email, password = Password }))).GetProperty("accessToken").GetString();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", access);
        return client;
    }
}
