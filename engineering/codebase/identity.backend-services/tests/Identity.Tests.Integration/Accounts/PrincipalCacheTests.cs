using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using WoD.Sdk.Beta.Be.Caching.Hybrid;
using WoD.Sdk.Beta.Be.Data.EntityFrameworkCore.Interceptors;
using WoD.Sdk.Beta.Be.Identity.Cookies;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Core.Endpoints;
using WoD.Sdk.Beta.Be.Identity.Core.Lockout;
using WoD.Sdk.Beta.Be.Identity.Core.Organizations;
using WoD.Sdk.Beta.Be.Identity.Core.Passwords;
using WoD.Sdk.Beta.Be.Identity.Core.Roles;
using WoD.Sdk.Beta.Be.Identity.Core.SecurityStamps;
using WoD.Sdk.Beta.Be.Identity.Core.Sessions;
using WoD.Sdk.Beta.Be.Identity.Core.SignIn;
using WoD.Sdk.Beta.Be.Identity.Core.UserClaims;
using WoD.Sdk.Beta.Be.Meta;

namespace WoD.Sdk.Beta.Be.Identity.Tests.Accounts;

/// <summary>
/// The cookie principal through the account API's cookie with an <c>ICacheRepository</c> registered: the second request of
/// a browser rebuilds nothing (no role, claim or membership query, one user read), and every change that reaches the
/// person's claims, a role, a role claim, a user claim, a membership, the email or a stamp, shows on their next request.
/// </summary>
public sealed class PrincipalCacheTests
{
    private const string Password = "correct horse battery";
    private const string Email = "ann@example.test";

    private static readonly string[] BuildTables = ["identity_user_roles", "identity_role_claims", "identity_user_claims", "identity_memberships"];

    [Fact]
    public async Task SecondCookieRequest_ShouldNotRebuildThePrincipal()
    {
        await using var app = await StartAsync(cache: true);
        var person = await app.SignUpAsync(Email);
        await app.GrantRoleAsync(person, "editor");
        using var browser = app.SignedInBrowser(await app.SignInAsync(Email));

        (await WhoAmIAsync(browser)).Should().Contain(claim => claim.Value == "editor", "the first request builds and stores the principal");
        app.Commands.Clear();
        (await WhoAmIAsync(browser)).Should().Contain(claim => claim.Value == "editor");
        var second = app.Commands.Snapshot();
        app.Commands.Clear();
        (await WhoAmIAsync(browser)).Should().Contain(claim => claim.Value == "editor");
        var third = app.Commands.Snapshot();

        foreach (var commands in new[] { second, third })
        {
            commands.Where(sql => BuildTables.Any(sql.Contains)).Should().BeEmpty("a cached principal is not rebuilt from roles, claims and memberships");
            commands.Count(sql => sql.Contains("identity_users", StringComparison.Ordinal) && sql.TrimStart().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase))
                .Should().BeLessThanOrEqualTo(1, "the session check loads the user once and the transformation reuses it");
            commands.Should().HaveCountLessThanOrEqualTo(3, "session, user and at most the touch");
        }
    }

    [Fact]
    public async Task RoleRemoval_ShouldReachTheNextRequest()
    {
        await using var app = await StartAsync(cache: true);
        var person = await app.SignUpAsync(Email);
        await app.GrantRoleAsync(person, "editor");
        using var browser = app.SignedInBrowser(await app.SignInAsync(Email));
        (await WhoAmIAsync(browser)).Should().Contain(claim => claim.Value == "editor");

        await app.WithScopeAsync(async services =>
        {
            var user = (await services.GetRequiredService<UserAccountService>().FindByIdAsync(person))!;
            (await services.GetRequiredService<UserRoleService>().RemoveFromRoleAsync(user, "editor")).IsSuccess.Should().BeTrue();
        });

        (await WhoAmIAsync(browser)).Should().NotContain(claim => claim.Value == "editor", "a stale principal must not outlive the role");
    }

    [Fact]
    public async Task RoleClaimRemoval_ShouldReachTheNextRequest()
    {
        await using var app = await StartAsync(cache: true);
        var person = await app.SignUpAsync(Email);
        await app.GrantRoleAsync(person, "editor");
        await app.WithScopeAsync(async services =>
        {
            var roles = services.GetRequiredService<RoleService>();
            await roles.AddClaimAsync((await roles.FindByNameAsync("editor"))!, new Claim("perm", "publish"));
        });
        using var browser = app.SignedInBrowser(await app.SignInAsync(Email));
        (await WhoAmIAsync(browser)).Should().Contain(claim => claim.Type == "perm" && claim.Value == "publish");

        await app.WithScopeAsync(async services =>
        {
            var roles = services.GetRequiredService<RoleService>();
            await roles.RemoveClaimAsync((await roles.FindByNameAsync("editor"))!, new Claim("perm", "publish"));
        });

        (await WhoAmIAsync(browser)).Should().NotContain(claim => claim.Type == "perm", "a role claim leaves every holder's next request");
    }

    [Fact]
    public async Task UserClaimChange_ShouldReachTheNextRequest()
    {
        await using var app = await StartAsync(cache: true);
        var person = await app.SignUpAsync(Email);
        using var browser = app.SignedInBrowser(await app.SignInAsync(Email));
        (await WhoAmIAsync(browser)).Should().NotContain(claim => claim.Type == "tier");

        await app.WithScopeAsync(async services =>
        {
            var user = (await services.GetRequiredService<UserAccountService>().FindByIdAsync(person))!;
            (await services.GetRequiredService<UserClaimService>().AddClaimsAsync(user, [new Claim("tier", "gold")])).IsSuccess.Should().BeTrue();
        });

        (await WhoAmIAsync(browser)).Should().Contain(claim => claim.Type == "tier" && claim.Value == "gold", "an added claim shows on the next request");
    }

    [Fact]
    public async Task MembershipRemoval_ShouldReachTheNextRequest()
    {
        await using var app = await StartAsync(cache: true);
        var person = await app.SignUpAsync(Email);
        var organizationId = Guid.Empty;
        await app.WithScopeAsync(async services =>
        {
            var user = (await services.GetRequiredService<UserAccountService>().FindByIdAsync(person))!;
            var organization = new IdentityOrganizationEntity { Name = "Acme", Slug = "acme" };
            (await services.GetRequiredService<OrganizationService>().CreateAsync(organization, user)).IsSuccess.Should().BeTrue();
            organizationId = organization.Id;
        });
        using var browser = app.SignedInBrowser(await app.SignInAsync(Email));
        (await WhoAmIAsync(browser)).Should().Contain(claim => claim.Value.StartsWith(organizationId.ToString("D"), StringComparison.Ordinal));

        await app.WithScopeAsync(async services =>
        {
            var organizations = services.GetRequiredService<OrganizationService>();
            var user = (await services.GetRequiredService<UserAccountService>().FindByIdAsync(person))!;
            (await organizations.RemoveMemberAsync((await organizations.FindByIdAsync(organizationId))!, user)).IsSuccess.Should().BeTrue();
        });

        (await WhoAmIAsync(browser)).Should().NotContain(claim => claim.Value.StartsWith(organizationId.ToString("D"), StringComparison.Ordinal), "the removed member's next request carries no claim of the organization");
    }

    [Fact]
    public async Task EmailChange_ShouldReachTheNextRequest()
    {
        await using var app = await StartAsync(cache: true);
        var person = await app.SignUpAsync(Email);
        using var browser = app.SignedInBrowser(await app.SignInAsync(Email));
        (await WhoAmIAsync(browser)).Should().Contain(claim => claim.Value == Email);

        await app.WithScopeAsync(async services =>
        {
            var accounts = services.GetRequiredService<UserAccountService>();
            var user = (await accounts.FindByIdAsync(person))!;
            user.Email = "ann.new@example.test";
            (await accounts.UpdateAsync(user)).IsSuccess.Should().BeTrue();
        });

        var claims = await WhoAmIAsync(browser);
        claims.Should().Contain(claim => claim.Value == "ann.new@example.test", "the user row's concurrency stamp moved, so the old entry is a miss");
        claims.Should().NotContain(claim => claim.Value == Email);
    }

    [Fact]
    public async Task SignOutEverywhere_ShouldReachTheNextRequest()
    {
        await using var app = await StartAsync(cache: true);
        var person = await app.SignUpAsync(Email);
        using var browser = app.SignedInBrowser(await app.SignInAsync(Email));
        (await WhoAmIAsync(browser)).Should().NotBeEmpty();

        await app.WithScopeAsync(async services =>
        {
            var accounts = services.GetRequiredService<UserAccountService>();
            (await accounts.RotateSecurityStampAsync((await accounts.FindByIdAsync(person))!)).IsSuccess.Should().BeTrue();
        });

        (await browser.GetAsync("/whoami")).StatusCode.Should().Be(HttpStatusCode.Unauthorized, "the stamp changed, so the cached principal is a miss and the session ended");
    }

    [Fact]
    public async Task NoCacheRegistered_ShouldStillRebuildCorrectly()
    {
        await using var app = await StartAsync(cache: false);
        var person = await app.SignUpAsync(Email);
        await app.GrantRoleAsync(person, "editor");
        using var browser = app.SignedInBrowser(await app.SignInAsync(Email));
        (await WhoAmIAsync(browser)).Should().Contain(claim => claim.Value == "editor");
        app.Commands.Clear();
        (await WhoAmIAsync(browser)).Should().Contain(claim => claim.Value == "editor");
        app.Commands.Snapshot().Where(sql => BuildTables.Any(sql.Contains)).Should().NotBeEmpty("without a cache each request reads the store");

        await app.WithScopeAsync(async services =>
        {
            var user = (await services.GetRequiredService<UserAccountService>().FindByIdAsync(person))!;
            await services.GetRequiredService<UserRoleService>().RemoveFromRoleAsync(user, "editor");
        });

        (await WhoAmIAsync(browser)).Should().NotContain(claim => claim.Value == "editor");
    }

    private static async Task<List<ClaimRow>> WhoAmIAsync(HttpClient browser)
    {
        using var response = await browser.GetAsync("/whoami");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<List<ClaimRow>>(JsonSerializerOptions.Web))!;
    }

    private static async Task<CacheApp> StartAsync(bool cache)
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
        builder.Services.AddEfInterceptor<CommandLog>();
        if (cache)
            builder.Services.AddHybridCaching();

        builder.Services.AddUserAccounts()
            .AddArgon2Passwords()
            .AddLockout()
            .AddSecurityStampValidation()
            .AddSessions()
            .AddSignIn()
            .AddRoles()
            .AddUserClaims()
            .AddOrganizations()
            .AddAccountEndpoints(o => o.Mode = SignUpMode.Open);
        builder.Services.AddCookieAuthentication(o => o.Mode = AuthChallengeMode.Api);
        builder.Services.AddAuthorization();

        var web = builder.Build();
        web.UseApiDefaults(pipeline =>
        {
            pipeline.UseAuthentication();
            pipeline.UseAuthorization();
        });
        web.MapGroup("/account").MapUserAccountEndpoints();
        web.MapGet("/whoami", (ClaimsPrincipal user) => user.Claims.Select(claim => new ClaimRow(claim.Type, claim.Value))).RequireAuthorization();
        await IdentityTestDatabase.MigrateAsync(web.Services);
        await web.StartAsync();
        return new CacheApp(web, database);
    }

    private sealed record ClaimRow(string Type, string Value);

    private sealed class CacheApp(WebApplication web, IdentityTestDatabase database) : IAsyncDisposable
    {
        public CommandLog Commands => web.Services.GetRequiredService<CommandLog>();

        public async Task<Guid> SignUpAsync(string email)
        {
            await using var scope = web.Services.CreateAsyncScope();
            var user = new IdentityUserEntity { UserName = "ann", Email = email };
            (await scope.ServiceProvider.GetRequiredService<UserPasswordService>().CreateWithPasswordAsync(user, Password)).IsSuccess.Should().BeTrue();
            return user.Id;
        }

        public async Task GrantRoleAsync(Guid userId, string role)
            => await WithScopeAsync(async services =>
            {
                (await services.GetRequiredService<RoleService>().CreateAsync(new IdentityRoleEntity { Name = role })).IsSuccess.Should().BeTrue();
                var user = (await services.GetRequiredService<UserAccountService>().FindByIdAsync(userId))!;
                (await services.GetRequiredService<UserRoleService>().AddToRoleAsync(user, role)).IsSuccess.Should().BeTrue();
            });

        public async Task WithScopeAsync(Func<IServiceProvider, Task> work)
        {
            await using var scope = web.Services.CreateAsyncScope();
            await work(scope.ServiceProvider);
        }

        /// <summary>Signs in over the cookie and returns the cookie pair the response set.</summary>
        public async Task<string> SignInAsync(string identifier)
        {
            using var client = new HttpClient(web.GetTestServer().CreateHandler()) { BaseAddress = new Uri("http://localhost") };
            using var response = await client.PostAsJsonAsync("/account/sign-in?useCookies=true", new { identifier, password = Password });
            response.StatusCode.Should().Be(HttpStatusCode.NoContent);
            return response.Headers.GetValues("Set-Cookie").Last().Split(';')[0];
        }

        /// <summary>A browser that sends the cookie on every request, whatever its Secure flag.</summary>
        public HttpClient SignedInBrowser(string cookie)
        {
            var client = new HttpClient(new FixedCookie(cookie) { InnerHandler = web.GetTestServer().CreateHandler() }) { BaseAddress = new Uri("http://localhost") };
            return client;
        }

        public async ValueTask DisposeAsync()
        {
            await web.DisposeAsync();
            await database.DisposeAsync();
        }
    }

    private sealed class FixedCookie(string cookie) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Headers.Add("Cookie", cookie);
            return base.SendAsync(request, cancellationToken);
        }
    }

    /// <summary>Records the text of every command the identity context runs.</summary>
    public sealed class CommandLog : DbCommandInterceptor
    {
        private readonly List<string> _commands = [];

        public void Clear()
        {
            lock (_commands)
                _commands.Clear();
        }

        public IReadOnlyList<string> Snapshot()
        {
            lock (_commands)
                return [.. _commands];
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Record(command);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Record(command);
            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
        {
            Record(command);
            return base.ScalarExecutingAsync(command, eventData, result, cancellationToken);
        }

        private void Record(DbCommand command)
        {
            lock (_commands)
                _commands.Add(command.CommandText);
        }
    }
}
