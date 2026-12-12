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
using WoD.Sdk.Beta.Be.Identity.Core.Endpoints;
using WoD.Sdk.Beta.Be.Identity.Core.Passwords;
using WoD.Sdk.Beta.Be.Meta;

namespace WoD.Sdk.Beta.Be.Identity.Tests.Accounts;

/// <summary>
/// A host that maps the account routes without <c>AddSignIn</c>: the method gate and the bearer check still answer before
/// the sign-in services are asked for.
/// </summary>
public sealed class AccountWithoutSignInTests
{
    [Fact]
    public async Task SignIn_ShouldAnswer404_WhenThePasswordMethodIsOff_WithoutSignInRegistered()
    {
        await using var app = await StartAsync(passwordOn: false);
        using var client = app.Client;

        using var response = await client.PostAsJsonAsync("/account/sign-in", new { identifier = "a@b.test", password = "x" });

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await CodeAsync(response)).Should().Be(IdentityErrorCodeConstants.SignInMethodOff);
    }

    [Fact]
    public async Task Refresh_ShouldAnswer400BearerSignInUnsupported_WithoutSignInRegistered()
    {
        await using var app = await StartAsync(passwordOn: true);
        using var client = app.Client;

        using var response = await client.PostAsJsonAsync("/account/refresh", new { refreshToken = "x" });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await CodeAsync(response)).Should().Be(AccountApiErrorCodeConstants.BearerSignInUnsupported);
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.GetProperty(IdentityErrorCodeConstants.ProblemCodeKey).GetString();
    }

    private static async Task<BareApp> StartAsync(bool passwordOn)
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
        builder.Services.AddUserAccounts()
            .AddArgon2Passwords()
            .AddAccountEndpoints(o => o.Mode = SignUpMode.Open, methods => methods.Password.IsEnabled = passwordOn);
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
