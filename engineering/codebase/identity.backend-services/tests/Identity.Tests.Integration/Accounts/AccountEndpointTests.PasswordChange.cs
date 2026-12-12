using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Core.SignIn;

namespace WoD.Sdk.Beta.Be.Identity.Tests.Accounts;

/// <summary>The second-factor route answers a rule-breaking password's required change, never a session.</summary>
public sealed partial class AccountEndpointTests
{
    [Fact]
    public async Task SecondFactorRoute_ShouldAnswerThePasswordChange_WhenThePasswordBreaksTheRules()
    {
        await using var app = await StartAsync();
        var (client, key, _) = await EnableTwoFactorAsync(app, "ned2@example.test");
        client.DefaultRequestHeaders.Authorization = null;
        app.Services.GetRequiredService<IdentityCoreOptions>().Password.MinLength = 30;
        await using var scope = app.Services.CreateAsyncScope();
        var first = await scope.ServiceProvider.GetRequiredService<SignInService>().PasswordSignInAsync("ned2@example.test", Password);
        first.Status.Should().Be(SignInStatus.RequiresTwoFactor);

        using var answered = await client.PostAsJsonAsync(
            "/account/sign-in/two-factor?useCookies=true",
            new { userId = first.UserId, ticket = first.TwoFactorTicket, twoFactorCode = TotpCodes.At(key, 1) });

        answered.StatusCode.Should().Be(HttpStatusCode.OK);
        answered.Headers.Contains("Set-Cookie").Should().BeFalse("a required change starts no session");
        answered.Headers.CacheControl?.NoStore.Should().BeTrue();
        using var document = JsonDocument.Parse(await answered.Content.ReadAsStringAsync());
        var body = document.RootElement.TryGetProperty("data", out var data) ? data : document.RootElement;
        body.GetProperty("isPasswordChangeRequired").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task SignInRoute_ShouldAnswerThePasswordChange_WhenTheCodeComesWithARuleBreakingPassword()
    {
        await using var app = await StartAsync();
        var (client, key, _) = await EnableTwoFactorAsync(app, "ned3@example.test");
        client.DefaultRequestHeaders.Authorization = null;
        app.Services.GetRequiredService<IdentityCoreOptions>().Password.MinLength = 30;

        using var answered = await client.PostAsJsonAsync(
            "/account/sign-in?useCookies=true",
            new { identifier = "ned3@example.test", password = Password, twoFactorCode = TotpCodes.At(key, 1) });

        await AssertPasswordChangeAnswerAsync(answered);
    }

    [Fact]
    public async Task SecondFactorRoute_ShouldAnswerThePasswordChange_WhenARecoveryCodeComesWithARuleBreakingPassword()
    {
        await using var app = await StartAsync();
        var (client, _, recovery) = await EnableTwoFactorAsync(app, "ned4@example.test");
        client.DefaultRequestHeaders.Authorization = null;
        app.Services.GetRequiredService<IdentityCoreOptions>().Password.MinLength = 30;
        await using var scope = app.Services.CreateAsyncScope();
        var first = await scope.ServiceProvider.GetRequiredService<SignInService>().PasswordSignInAsync("ned4@example.test", Password);
        first.Status.Should().Be(SignInStatus.RequiresTwoFactor);

        using var answered = await client.PostAsJsonAsync(
            "/account/sign-in/two-factor?useCookies=true",
            new { userId = first.UserId, ticket = first.TwoFactorTicket, recoveryCode = recovery[0] });

        await AssertPasswordChangeAnswerAsync(answered);
    }

    private static async Task AssertPasswordChangeAnswerAsync(HttpResponseMessage answered)
    {
        answered.StatusCode.Should().Be(HttpStatusCode.OK);
        answered.Headers.Contains("Set-Cookie").Should().BeFalse("a required change starts no session");
        using var document = JsonDocument.Parse(await answered.Content.ReadAsStringAsync());
        var body = document.RootElement.TryGetProperty("data", out var data) ? data : document.RootElement;
        body.GetProperty("isPasswordChangeRequired").GetBoolean().Should().BeTrue();
    }
}
