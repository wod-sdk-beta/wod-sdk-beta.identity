using System.Net;
using System.Security.Claims;
using AwesomeAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using WoD.Sdk.Beta.Be.Identity.Core;

namespace Identity.Tests.E2E.Accounts;

/// <summary>
/// A signed-in person whose account is gone gets <c>401</c> with <c>identityCode</c> <c>AccountNotFound</c> from every
/// route that loads the account: the current-user binder, the organization manager check and the trusted-contact caller.
/// One host serves the tests; each signs in its own person.
/// </summary>
public sealed class AccountGoneTests(AccountGoneTests.Fixture fixture) : IClassFixture<AccountGoneTests.Fixture>
{
    [Fact]
    public async Task ManageInfo_ShouldAnswerAccountNotFound_WhenThePersonIsGone()
    {
        using var client = await SignedInThenGoneAsync("info-gone@example.test");

        using var response = await client.GetAsync("/api/account/manage/info");

        await ShouldBeAccountNotFoundAsync(response);
    }

    [Fact]
    public async Task OrganizationRoute_ShouldAnswerAccountNotFound_WhenThePersonIsGone()
    {
        using var client = await SignedInThenGoneAsync("org-gone@example.test");

        using var response = await client.GetAsync($"/api/organizations/{Guid.NewGuid()}/members");

        await ShouldBeAccountNotFoundAsync(response);
    }

    [Fact]
    public async Task TrustedContactRoute_ShouldAnswerAccountNotFound_WhenThePersonIsGone()
    {
        using var client = await SignedInThenGoneAsync("contact-gone@example.test");

        using var response = await client.GetAsync("/api/account/manage/trusted-contacts");

        await ShouldBeAccountNotFoundAsync(response);
    }

    /// <summary>
    /// The other half of the contract: a real sign-in's cookie carries a <c>sid</c>, so the session check ends it with a plain
    /// <c>401</c> once the person is gone, whatever happens to the code a session-less principal gets.
    /// </summary>
    [Fact]
    public async Task SessionCookie_ShouldAnswer401_WhenThePersonIsGone()
    {
        var host = fixture.Host;
        var id = await host.CreateUserAsync("cookie-gone@example.test");
        using var client = host.CreateClient();
        (await AccountHost.SignInAsync(client, "cookie-gone@example.test", AccountHost.StrongPassword)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.GetAsync("/api/account/manage/info")).StatusCode.Should().Be(HttpStatusCode.OK, "the person is signed in before the account goes");
        await using (var scope = host.Host.Services.CreateAsyncScope())
        {
            var sessions = scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Sessions;
            (await sessions.AsNoTracking().CountAsync(session => session.UserId == id)).Should().Be(1, "the sign-in opened the session whose sid the cookie carries");
        }

        await using (var scope = host.Host.Services.CreateAsyncScope())
        {
            var removed = await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Users.Where(user => user.Id == id).ExecuteDeleteAsync();
            removed.Should().Be(1);
        }

        using var response = await client.GetAsync("/api/account/manage/info");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized, await response.Content.ReadAsStringAsync());
    }

    private static async Task ShouldBeAccountNotFoundAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized, body);
        (await AccountHost.ProblemAsync(response)).TryGetProperty("identityCode", out var code).Should().BeTrue(body);
        // The literal, not the constant: fe-identity mirrors this wire string, so a rename must turn this red.
        code.GetString().Should().Be("AccountNotFound", body);
    }

    /// <summary>
    /// A cookie that names a person and carries the stored stamp but no session, then the account row removed. A cookie with a
    /// session is refused by the session check before any route runs, so only a session-less principal reaches the routes' own check;
    /// the stamp check, cached for a minute, still passes it after the row is gone.
    /// </summary>
    private async Task<HttpClient> SignedInThenGoneAsync(string email)
    {
        var host = fixture.Host;
        var id = await host.CreateUserAsync(email);
        var claims = host.Host.Services.GetRequiredService<IdentityCoreOptions>().Claims;
        var options = host.Host.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(CookieAuthenticationDefaults.AuthenticationScheme);
        var now = host.Host.Clock.GetUtcNow();
        var identity = new ClaimsIdentity(
            [new Claim(claims.UserIdClaimType, id.ToString()), new Claim(claims.SecurityStampClaimType, (await host.FindAsync(id)).SecurityStamp!)],
            CookieAuthenticationDefaults.AuthenticationScheme);
        var ticket = new AuthenticationTicket(
            new ClaimsPrincipal(identity),
            new AuthenticationProperties { IssuedUtc = now, ExpiresUtc = now.AddHours(1) },
            CookieAuthenticationDefaults.AuthenticationScheme);

        var client = host.Host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false, HandleCookies = false });
        client.DefaultRequestHeaders.Add("Cookie", $"{options.Cookie.Name}={options.TicketDataFormat.Protect(ticket)}");
        (await client.GetAsync("/api/account/manage/info")).StatusCode.Should().Be(HttpStatusCode.OK, "the person is signed in before the account goes");

        await using var scope = host.Host.Services.CreateAsyncScope();
        var removed = await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Users.Where(user => user.Id == id).ExecuteDeleteAsync();
        removed.Should().Be(1);
        return client;
    }

    /// <summary>The one host the tests share.</summary>
    public sealed class Fixture : IAsyncLifetime
    {
        /// <summary>Gets the host; it exists after <see cref="InitializeAsync"/>.</summary>
        public AccountHost Host { get; private set; } = null!;

        /// <inheritdoc />
        public Task InitializeAsync()
        {
            Host = new AccountHost();
            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public async Task DisposeAsync() => await Host.DisposeAsync();
    }
}
