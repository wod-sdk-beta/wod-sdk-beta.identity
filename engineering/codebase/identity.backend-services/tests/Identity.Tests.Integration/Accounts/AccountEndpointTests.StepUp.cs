using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WoD.Sdk.Beta.Be.Identity.Core;

namespace WoD.Sdk.Beta.Be.Identity.Tests.Accounts;

/// <summary>
/// The account API's proofs for the changes that matter: ending every session also ends bearer refresh tokens, wrong
/// passwords on delete-account count toward the lockout, and the two-factor management routes and a passwordless
/// delete-account ask for a code (<c>ReauthenticationRequired</c>) before they act.
/// </summary>
public sealed partial class AccountEndpointTests
{
    [Fact]
    public async Task RevokeAllSessions_ShouldEndTheRefreshTokensOfBearerSignIns()
    {
        await using var app = await StartAsync();
        var client = app.Server.CreateClient();
        await client.PostAsJsonAsync("/account/sign-up", new { email = "ray@example.test", password = Password });
        var session = await Data(await client.PostAsJsonAsync("/account/sign-in", new { identifier = "ray@example.test", password = Password }));
        var refresh = session.GetProperty("refreshToken").GetString();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.GetProperty("accessToken").GetString());

        (await client.DeleteAsync("/account/manage/sessions")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        client.DefaultRequestHeaders.Authorization = null;
        (await client.PostAsJsonAsync("/account/refresh", new { refreshToken = refresh })).StatusCode.Should().Be(HttpStatusCode.Unauthorized, "a bearer sign-in has no session row, so its refresh token ends with the rest");
    }

    [Fact]
    public async Task DeleteAccount_ShouldCountWrongPasswordsAgainstTheLockout_AndRefuseALockedAccountEvenWithTheRightOne()
    {
        await using var app = await StartAsync();
        var client = await SignedInAsync(app, "lee@example.test");

        var statuses = new List<HttpStatusCode>();
        for (var attempt = 0; attempt < 6; attempt++)
            statuses.Add((await client.PostAsJsonAsync("/account/manage/delete-account", new { password = "not the password" })).StatusCode);

        statuses.Take(4).Should().AllBeEquivalentTo(HttpStatusCode.Forbidden);
        statuses[^1].Should().Be(HttpStatusCode.TooManyRequests, "the wrong passwords reached the lockout's maximum");
        (await client.PostAsJsonAsync("/account/manage/delete-account", new { password = Password })).StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        app.Services.GetRequiredService<DeletionLog>().Deleted.Should().BeEmpty();
    }

    [Fact]
    public async Task TwoFactorManagement_ShouldAskForACode_BeforeAResetARegenerationOrADisable()
    {
        await using var app = await StartAsync();
        var (client, key, recovery) = await EnableTwoFactorAsync(app, "sue@example.test");

        foreach (var route in new[] { "authenticator", "disable", "recovery-codes" })
        {
            using var bare = await client.PostAsJsonAsync($"/account/manage/2fa/{route}", new { });
            bare.StatusCode.Should().Be(HttpStatusCode.Forbidden, route);
            (await bare.Content.ReadAsStringAsync()).Should().Contain("ReauthenticationRequired", route);
        }

        using var wrongCode = await client.PostAsJsonAsync("/account/manage/2fa/authenticator", new { code = "000000" });
        wrongCode.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await wrongCode.Content.ReadAsStringAsync()).Should().Contain("InvalidAuthenticatorCode");
        using var wrongRecovery = await client.PostAsJsonAsync("/account/manage/2fa/disable", new { recoveryCode = "not-a-recovery-code" });
        wrongRecovery.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await wrongRecovery.Content.ReadAsStringAsync()).Should().Contain("InvalidRecoveryCode");
        (await Data(await client.GetAsync("/account/manage/2fa"))).GetProperty("isEnabled").GetBoolean().Should().BeTrue("the refused calls changed nothing");

        (await client.PostAsJsonAsync("/account/manage/2fa/authenticator", new { recoveryCode = recovery[0] })).StatusCode.Should().Be(HttpStatusCode.OK);
        var regenerated = await Data(await client.PostAsJsonAsync("/account/manage/2fa/recovery-codes", new { recoveryCode = recovery[1] }));
        regenerated.GetProperty("recoveryCodes").GetArrayLength().Should().Be(10);
        (await client.PostAsJsonAsync("/account/manage/2fa/disable", new { code = TotpCodes.At(key, 1) })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Data(await client.GetAsync("/account/manage/2fa"))).GetProperty("isEnabled").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task DeleteAccount_ShouldAskAPasswordlessAccountForACode_WhenTwoFactorIsOn()
    {
        await using var app = await StartAsync();
        var (client, _, recovery) = await EnableTwoFactorAsync(app, "pat@example.test");
        await StripPasswordAsync(app);

        using var bare = await client.PostAsJsonAsync("/account/manage/delete-account", new { });
        bare.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await bare.Content.ReadAsStringAsync()).Should().Contain("ReauthenticationRequired");
        using var wrong = await client.PostAsJsonAsync("/account/manage/delete-account", new { code = "000000" });
        wrong.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await wrong.Content.ReadAsStringAsync()).Should().Contain("InvalidAuthenticatorCode");
        app.Services.GetRequiredService<DeletionLog>().Deleted.Should().BeEmpty();

        (await client.PostAsJsonAsync("/account/manage/delete-account", new { recoveryCode = recovery[0] })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        app.Services.GetRequiredService<DeletionLog>().Deleted.Should().Equal("pat@example.test");
    }

    [Fact]
    public async Task DeleteAccount_ShouldAskAPasswordlessAccountWithoutTwoFactorToSignInAgain()
    {
        await using var app = await StartAsync();
        var client = await SignedInAsync(app, "una@example.test");
        await StripPasswordAsync(app);

        using var bare = await client.PostAsJsonAsync("/account/manage/delete-account", new { });
        bare.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await bare.Content.ReadAsStringAsync()).Should().Contain("ReauthenticationRequired");
        using var withCode = await client.PostAsJsonAsync("/account/manage/delete-account", new { code = "123456" });
        withCode.StatusCode.Should().Be(HttpStatusCode.Forbidden, "with two-factor off a code proves nothing, and a bearer token has no fresh session");
        app.Services.GetRequiredService<DeletionLog>().Deleted.Should().BeEmpty();
    }

    [Fact]
    public async Task EnableTwoFactor_ShouldAskThePassword_WhenItIsOff_AndCountWrongOnesTowardTheLockout()
    {
        await using var app = await StartAsync();
        var client = await SignedInAsync(app, "ivy@example.test");
        var setup = await Data(await client.PostAsync("/account/manage/2fa/authenticator", null));
        var key = OtpNet.Base32Encoding.ToBytes(setup.GetProperty("sharedKey").GetString());

        // A session alone cannot turn it on: with no password, or a wrong one, the account stays as it was.
        using var bare = await client.PostAsJsonAsync("/account/manage/2fa/enable", new { code = TotpCodes.At(key, 0) });
        bare.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await bare.Content.ReadAsStringAsync()).Should().Contain("PasswordMismatch");
        (await Data(await client.GetAsync("/account/manage/2fa"))).GetProperty("isEnabled").GetBoolean().Should().BeFalse();

        var statuses = new List<HttpStatusCode>();
        for (var attempt = 0; attempt < 5; attempt++)
            statuses.Add((await client.PostAsJsonAsync("/account/manage/2fa/enable", new { code = TotpCodes.At(key, 0), password = "not the password" })).StatusCode);

        statuses.Take(3).Should().AllBeEquivalentTo(HttpStatusCode.Forbidden);
        statuses[^1].Should().Be(HttpStatusCode.TooManyRequests, "the wrong passwords reached the lockout's maximum");
        using var locked = await client.PostAsJsonAsync("/account/manage/2fa/enable", new { code = TotpCodes.At(key, 0), password = Password });
        locked.StatusCode.Should().Be(HttpStatusCode.TooManyRequests, "a locked account is refused even with the right password");
        (await Data(await client.GetAsync("/account/manage/2fa"))).GetProperty("isEnabled").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task EnableTwoFactor_ShouldAcceptTheCurrentPassword()
    {
        await using var app = await StartAsync();
        var client = await SignedInAsync(app, "jon@example.test");
        var setup = await Data(await client.PostAsync("/account/manage/2fa/authenticator", null));
        var key = OtpNet.Base32Encoding.ToBytes(setup.GetProperty("sharedKey").GetString());

        (await client.PostAsJsonAsync("/account/manage/2fa/enable", new { code = TotpCodes.At(key, 0), password = Password })).StatusCode.Should().Be(HttpStatusCode.OK);

        (await Data(await client.GetAsync("/account/manage/2fa"))).GetProperty("isEnabled").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task EnableTwoFactor_ShouldAskAPasswordlessAccountToSignInAgain()
    {
        await using var app = await StartAsync();
        var client = await SignedInAsync(app, "kim@example.test");
        var setup = await Data(await client.PostAsync("/account/manage/2fa/authenticator", null));
        var key = OtpNet.Base32Encoding.ToBytes(setup.GetProperty("sharedKey").GetString());
        await StripPasswordAsync(app);

        using var refused = await client.PostAsJsonAsync("/account/manage/2fa/enable", new { code = TotpCodes.At(key, 0), password = Password });

        refused.StatusCode.Should().Be(HttpStatusCode.Forbidden, "a bearer token has no fresh session and a password proves nothing here");
        (await refused.Content.ReadAsStringAsync()).Should().Contain("ReauthenticationRequired");
        (await Data(await client.GetAsync("/account/manage/2fa"))).GetProperty("isEnabled").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task EnableTwoFactor_ShouldCountWrongCodesTowardTheLockout_WhenTwoFactorIsOn()
    {
        await using var app = await StartAsync();
        var (client, _, recovery) = await EnableTwoFactorAsync(app, "lou@example.test");
        (await client.PostAsJsonAsync("/account/manage/2fa/authenticator", new { recoveryCode = recovery[0] })).StatusCode.Should().Be(HttpStatusCode.OK);

        var statuses = new List<HttpStatusCode>();
        for (var attempt = 0; attempt < 6; attempt++)
            statuses.Add((await client.PostAsJsonAsync("/account/manage/2fa/enable", new { code = "000000" })).StatusCode);

        statuses[0].Should().NotBe(HttpStatusCode.TooManyRequests, "a first wrong code is refused, not locked out");
        statuses[^1].Should().Be(HttpStatusCode.TooManyRequests, "wrong codes on enable count toward the lockout like any second-factor proof");
    }

    /// <summary>A client holding the bearer token of a person just signed up and in.</summary>
    private static async Task<HttpClient> SignedInAsync(AccountApp app, string email)
    {
        var client = app.Server.CreateClient();
        await client.PostAsJsonAsync("/account/sign-up", new { email, password = Password });
        var access = (await Data(await client.PostAsJsonAsync("/account/sign-in", new { identifier = email, password = Password }))).GetProperty("accessToken").GetString();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", access);
        return client;
    }

    /// <summary>A signed-in client whose account has the authenticator on, with its key and recovery codes.</summary>
    private static async Task<(HttpClient Client, byte[] Key, string[] RecoveryCodes)> EnableTwoFactorAsync(AccountApp app, string email)
    {
        var client = await SignedInAsync(app, email);
        var setup = await Data(await client.PostAsync("/account/manage/2fa/authenticator", null));
        var key = OtpNet.Base32Encoding.ToBytes(setup.GetProperty("sharedKey").GetString());
        var enabled = await Data(await client.PostAsJsonAsync("/account/manage/2fa/enable", new { code = TotpCodes.At(key, 0), password = Password }));
        return (client, key, enabled.GetProperty("recoveryCodes").EnumerateArray().Select(code => code.GetString()!).ToArray());
    }

    /// <summary>Makes the one account passwordless, as a phone or passkey sign-up leaves it.</summary>
    private static async Task StripPasswordAsync(AccountApp app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Set<IdentityUserEntity>()
            .ExecuteUpdateAsync(set => set.SetProperty(user => user.PasswordHash, (string?)null));
    }
}
