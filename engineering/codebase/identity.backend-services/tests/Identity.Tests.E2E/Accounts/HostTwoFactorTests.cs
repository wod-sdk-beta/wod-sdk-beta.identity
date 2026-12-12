using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using OtpNet;

namespace Identity.Tests.E2E.Accounts;

/// <summary>
/// Two-factor on the deployed host as the hosted security page uses it, over the real <c>Identity.Api</c> configuration with
/// no slice added by the test: a signed-in person stages an authenticator key and turns two-factor on, a later password
/// sign-in answers the challenge with the account's <c>twoFactorMethods</c>, and a correct code finishes it.
/// </summary>
public sealed class HostTwoFactorTests
{
    private const string Email = "tess@example.test";

    [Fact]
    public async Task SecurityPage_ShouldEnrolTheAuthenticator_ChallengeALaterSignIn_AndFinishWithACode()
    {
        await using var host = new AccountHost();
        await host.CreateUserAsync(Email);
        using var page = host.CreateClient();
        (await AccountHost.SignInAsync(page, Email, AccountHost.StrongPassword)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        // The page reads the state first, stages a key (an empty JSON proof, as the page sends while two-factor is off), then turns two-factor on with a code from it and the password.
        var before = await DataAsync(await page.GetAsync("/api/account/manage/2fa"));
        before.GetProperty("isEnabled").GetBoolean().Should().BeFalse();
        before.GetProperty("hasAuthenticator").GetBoolean().Should().BeFalse();

        var setup = await DataAsync(await page.PostAsJsonAsync("/api/account/manage/2fa/authenticator", new { }));
        var key = Base32Encoding.ToBytes(setup.GetProperty("sharedKey").GetString());
        var uri = setup.GetProperty("authenticatorUri").GetString()!;
        uri.Should().StartWith("otpauth://totp/").And.Contain("issuer=Identity", "the authenticator app labels the entry with the instance's brand, not the library's 'App'");

        var enabled = await DataAsync(await page.PostAsJsonAsync("/api/account/manage/2fa/enable", new { code = TotpAt(host, key, steps: 0), password = AccountHost.StrongPassword }));
        enabled.GetProperty("recoveryCodes").GetArrayLength().Should().Be(10);

        // Turning it on ends the page's session (the stamp rotates); a later password sign-in stops at the challenge.
        using var browser = host.CreateClient();
        using var challenged = await AccountHost.SignInAsync(browser, Email, AccountHost.StrongPassword);
        challenged.StatusCode.Should().Be(HttpStatusCode.Unauthorized, await challenged.Content.ReadAsStringAsync());
        var problem = await AccountHost.ProblemAsync(challenged);
        problem.GetProperty("identityCode").GetString().Should().Be("TwoFactorRequired");
        problem.GetProperty("twoFactorMethods").EnumerateArray().Select(method => method.GetString()).Should().Equal("authenticator");
        (await browser.GetAsync("/api/account/manage/info")).StatusCode.Should().Be(HttpStatusCode.Unauthorized, "the challenge started no session");

        // A correct code finishes it; the session it starts carries the stamp turning two-factor on rotated to, which the validator's cache has not seen.
        using var finished = await browser.PostAsJsonAsync("/api/account/sign-in/two-factor?useCookies=true", new
        {
            userId = problem.GetProperty("userId").GetString(),
            ticket = problem.GetProperty("twoFactorTicket").GetString(),
            twoFactorCode = TotpAt(host, key, steps: 1),
        });
        finished.StatusCode.Should().Be(HttpStatusCode.NoContent, await finished.Content.ReadAsStringAsync());
        (await browser.GetAsync("/api/account/manage/info")).StatusCode.Should().Be(HttpStatusCode.OK);
        var after = await DataAsync(await browser.GetAsync("/api/account/manage/2fa"));
        after.GetProperty("isEnabled").GetBoolean().Should().BeTrue();
        after.GetProperty("recoveryCodesLeft").GetInt32().Should().Be(10);
        after.GetProperty("methods").EnumerateArray().Select(method => method.GetString()).Should().Equal("authenticator");
    }

    [Fact]
    public async Task Issuer_ShouldTakeTheTwoFactorSection_OverTheBrand()
    {
        await using var host = new AccountHost(new Dictionary<string, string?> { ["Identity:TwoFactor:Issuer"] = "Ocharo" });
        await host.CreateUserAsync(Email);
        using var page = host.CreateClient();
        (await AccountHost.SignInAsync(page, Email, AccountHost.StrongPassword)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var setup = await DataAsync(await page.PostAsJsonAsync("/api/account/manage/2fa/authenticator", new { }));

        setup.GetProperty("authenticatorUri").GetString().Should().Contain("issuer=Ocharo");
    }

    /// <summary>The <c>data</c> of a <c>200</c> answer; a failure carries the answer's body.</summary>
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

    /// <summary>The authenticator code <paramref name="steps"/> (0 or 1) after the current step; enabling spends step 0, so a sign-in takes 1.</summary>
    private static string TotpAt(AccountHost host, byte[] key, int steps)
    {
        host.Host.Clock.SetUtcNow(DateTimeOffset.UtcNow);
        return new Totp(key).ComputeTotp(DateTime.UtcNow.AddSeconds(30 * steps));
    }
}
