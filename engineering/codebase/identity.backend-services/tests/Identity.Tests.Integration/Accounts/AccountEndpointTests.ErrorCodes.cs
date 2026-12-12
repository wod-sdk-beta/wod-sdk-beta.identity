using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using WoD.Sdk.Beta.Be.Identity.Core;

namespace WoD.Sdk.Beta.Be.Identity.Tests.Accounts;

/// <summary>Every refusal of the account API carries its code in the problem's <c>identityCode</c>, not only in the error text.</summary>
public sealed partial class AccountEndpointTests
{
    [Fact]
    public async Task Failures_ShouldEachCarryTheirIdentityCode()
    {
        await using var app = await StartAsync();
        var client = app.Server.CreateClient();
        await client.PostAsJsonAsync("/account/sign-up", new { email = "ode@example.test", password = Password });

        using var wrongPassword = await client.PostAsJsonAsync("/account/sign-in", new { identifier = "ode@example.test", password = "wrong password" });
        await ShouldRefuseAsync(wrongPassword, HttpStatusCode.Unauthorized, IdentityErrorCodeConstants.SignInFailed);

        using var duplicate = await client.PostAsJsonAsync("/account/sign-up", new { email = "ODE@example.test", password = Password });
        await ShouldRefuseAsync(duplicate, HttpStatusCode.BadRequest, IdentityErrorCodeConstants.DuplicateUserName);

        using var weak = await client.PostAsJsonAsync("/account/sign-up", new { email = "new@example.test", password = "short" });
        await ShouldRefuseAsync(weak, HttpStatusCode.BadRequest, IdentityErrorCodeConstants.PasswordTooShort);

        using var badRefresh = await client.PostAsJsonAsync("/account/refresh", new { refreshToken = "not-a-refresh-token" });
        await ShouldRefuseAsync(badRefresh, HttpStatusCode.Unauthorized, IdentityErrorCodeConstants.InvalidRefreshToken);

        using var wrongEmailCode = await client.PostAsJsonAsync("/account/email-sign-in", new { email = "ode@example.test", code = "000000" });
        await ShouldRefuseAsync(wrongEmailCode, HttpStatusCode.Unauthorized, IdentityErrorCodeConstants.InvalidEmailSignIn);

        using var signedIn = await client.PostAsJsonAsync("/account/sign-in", new { identifier = "ode@example.test", password = Password });
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", (await Data(signedIn)).GetProperty("accessToken").GetString());
        using var noAuthenticator = await client.PostAsJsonAsync("/account/manage/2fa/recovery-codes", new { });
        await ShouldRefuseAsync(noAuthenticator, HttpStatusCode.Conflict, IdentityErrorCodeConstants.AuthenticatorNotConfigured);

        using var wrongDeletePassword = await client.PostAsJsonAsync("/account/manage/delete-account", new { password = "not the password" });
        await ShouldRefuseAsync(wrongDeletePassword, HttpStatusCode.Forbidden, IdentityErrorCodeConstants.PasswordMismatch);

        var setup = await Data(await client.PostAsync("/account/manage/2fa/authenticator", null));
        var key = OtpNet.Base32Encoding.ToBytes(setup.GetProperty("sharedKey").GetString());
        (await client.PostAsJsonAsync("/account/manage/2fa/enable", new { code = TotpCodes.At(key, 0), password = Password })).StatusCode.Should().Be(HttpStatusCode.OK);
        client.DefaultRequestHeaders.Authorization = null;

        using var challenge = await client.PostAsJsonAsync("/account/sign-in", new { identifier = "ode@example.test", password = Password });
        var challenged = await ShouldRefuseAsync(challenge, HttpStatusCode.Unauthorized, IdentityErrorCodeConstants.TwoFactorRequired);
        challenged.GetProperty("twoFactorMethod").GetString().Should().NotBeNullOrEmpty("the challenge keeps the extensions a client acts on");

        HttpResponseMessage? locked = null;
        for (var attempt = 0; attempt < 6; attempt++)
        {
            locked?.Dispose();
            locked = await client.PostAsJsonAsync("/account/sign-in", new { identifier = "ode@example.test", password = "wrong password" });
        }

        using (locked)
            await ShouldRefuseAsync(locked!, HttpStatusCode.TooManyRequests, IdentityErrorCodeConstants.LockedOut);
    }

    private static async Task<JsonElement> ShouldRefuseAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        response.StatusCode.Should().Be(status, code);
        var problem = await Problem(response);
        problem.GetProperty(IdentityErrorCodeConstants.ProblemCodeKey).GetString().Should().Be(code, "the problem carries the code a client reads");
        return problem;
    }
}
