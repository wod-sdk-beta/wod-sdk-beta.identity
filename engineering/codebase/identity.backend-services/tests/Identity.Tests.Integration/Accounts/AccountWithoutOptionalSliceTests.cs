using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Core.EmailSignIn;
using WoD.Sdk.Beta.Be.Identity.Core.Endpoints;
using WoD.Sdk.Beta.Be.Identity.Core.Passwords;
using WoD.Sdk.Beta.Be.Identity.Core.Tokens;
using WoD.Sdk.Beta.Be.Meta;

namespace WoD.Sdk.Beta.Be.Identity.Tests.Accounts;

/// <summary>
/// Hosts that map the account routes without a slice a handler could ask for: the method gate and the missing-invitation
/// refusal still answer (<c>404</c>) before any service the host lacks is asked for, as before the routes moved into slice classes.
/// </summary>
public sealed class AccountWithoutOptionalSliceTests
{
    [Fact]
    public async Task EmailSignIn_ShouldAnswer404_WhenTheEmailMethodIsOff_WithoutSignInRegistered()
    {
        await using var app = await StartAsync(
            identity => identity.AddUserTokens(o => o.SigningKey = AccountsHost.SigningKey).AddEmailSignIn(),
            methods => methods.Email.IsEnabled = false);
        using var client = app.Client;

        using var response = await client.PostAsJsonAsync("/account/email-sign-in", new { email = "a@b.test", code = "123456" });

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await CodeAsync(response)).Should().Be(IdentityErrorCodeConstants.SignInMethodOff);
    }

    [Theory]
    [InlineData("/account/manage/password")]
    [InlineData("/account/manage/password/confirmation")]
    [InlineData("/account/password/change")]
    public async Task PasswordChange_ShouldAnswer404_WhenThePasswordMethodIsOff_WithoutSignInRegistered(string route)
    {
        await using var app = await StartAsync(
            identity => identity.AddUserTokens(o => o.SigningKey = AccountsHost.SigningKey).AddPasswordChange(),
            methods => methods.Password.IsEnabled = false);
        using var client = app.Client;

        using var response = await client.PostAsJsonAsync(route, new { currentPassword = "x", newPassword = "y", token = "t" });

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await CodeAsync(response)).Should().Be(IdentityErrorCodeConstants.SignInMethodOff);
    }

    [Fact]
    public async Task SignUp_ShouldAnswer404InvitationNotFound_WhenAnInvitationTokenComesWithoutInvitationsRegistered()
    {
        await using var app = await StartAsync(identity => { }, methods => { });
        using var client = app.Client;

        using var response = await client.PostAsJsonAsync("/account/sign-up", new { email = "a@b.test", password = "Str0ng-Passw0rd!", invitationToken = "t" });

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await CodeAsync(response)).Should().Be(IdentityErrorCodeConstants.InvitationNotFound);
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.GetProperty(IdentityErrorCodeConstants.ProblemCodeKey).GetString();
    }

    private static async Task<BareApp> StartAsync(Action<IdentityBuilder> slices, Action<SignInMethodOptions> methods)
    {
        var database = new IdentityTestDatabase();
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.AddApiDefaults(options =>
        {
            options.EnableHttpsRedirection = false;
            options.EnableOtlpExporters = false;
            options.ExposeOpenApi = false;
            options.EnableRateLimiting = false;
        });
        database.Register(builder.Services);
        var identity = builder.Services.AddUserAccounts().AddArgon2Passwords();
        slices(identity);
        identity.AddAccountEndpoints(o => o.Mode = SignUpMode.Open, methods);
        builder.Services.AddAuthorization();

        var web = builder.Build();
        web.UseApiDefaults(pipeline => pipeline.UseAuthorization());
        web.MapGroup("/account").MapUserAccountEndpoints();
        await web.StartAsync();

        return new BareApp(web, database);
    }

    private sealed class BareApp(WebApplication web, IdentityTestDatabase database) : IAsyncDisposable
    {
        public HttpClient Client => web.GetTestClient();

        public async ValueTask DisposeAsync()
        {
            await web.DisposeAsync();
            await database.DisposeAsync();
        }
    }
}
