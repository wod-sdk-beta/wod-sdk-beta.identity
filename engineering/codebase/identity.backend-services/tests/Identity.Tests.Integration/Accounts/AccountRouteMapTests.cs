using AwesomeAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Core.Emails;
using WoD.Sdk.Beta.Be.Identity.Core.EmailSignIn;
using WoD.Sdk.Beta.Be.Identity.Core.Endpoints;
using WoD.Sdk.Beta.Be.Identity.Core.Invitations;
using WoD.Sdk.Beta.Be.Identity.Core.Lockout;
using WoD.Sdk.Beta.Be.Identity.Core.Organizations;
using WoD.Sdk.Beta.Be.Identity.Core.Passkeys;
using WoD.Sdk.Beta.Be.Identity.Core.Passwords;
using WoD.Sdk.Beta.Be.Identity.Core.PersonalData;
using WoD.Sdk.Beta.Be.Identity.Core.ProfilePictures;
using WoD.Sdk.Beta.Be.Identity.Core.RefreshTokens;
using WoD.Sdk.Beta.Be.Identity.Core.Roles;
using WoD.Sdk.Beta.Be.Identity.Core.Sessions;
using WoD.Sdk.Beta.Be.Identity.Core.SignIn;
using WoD.Sdk.Beta.Be.Identity.Core.Tokens;
using WoD.Sdk.Beta.Be.Identity.Core.TwoFactor;
using WoD.Sdk.Beta.Be.Identity.Jwt;
using WoD.Sdk.Beta.Be.Identity.Jwt.Issuance;
using WoD.Sdk.Beta.Be.Meta;

namespace WoD.Sdk.Beta.Be.Identity.Tests.Accounts;

/// <summary>
/// The account API's route table, pinned: the exact set of mapped routes, each once, with the guard and the credential limit
/// it carries. It is the net under moving handlers between classes, which must change none of them.
/// </summary>
public sealed class AccountRouteMapTests
{
    private const string Authorize = "authorize";
    private const string AllowAnonymous = "allow-anonymous";
    private const string Open = "open";
    private const string Credentials = AccountRateLimitPolicyConstants.Credentials;
    private const string NoLimit = "-";

    /// <summary>Method, pattern, guard, rate-limit policy: every route <c>MapUserAccountEndpoints</c> maps with every slice on.</summary>
    private static readonly (string Method, string Pattern, string Guard, string Limit)[] Expected =
    [
        ("POST", "/account/sign-up", Open, Credentials),
        ("POST", "/account/sign-in", Open, Credentials),
        ("POST", "/account/refresh", Open, NoLimit),
        ("POST", "/account/sign-out", Open, NoLimit),
        ("GET", "/account/confirm-email", Open, NoLimit),
        ("POST", "/account/confirm-email", Open, NoLimit),
        ("POST", "/account/resend-confirmation-email", Open, Credentials),
        ("POST", "/account/forgot-password", Open, Credentials),
        ("POST", "/account/reset-password", Open, Credentials),
        ("GET", "/account/manage/info", Authorize, NoLimit),

        ("POST", "/account/manage/password/confirmation", Open, Credentials),
        ("POST", "/account/manage/password", Open, Credentials),
        ("POST", "/account/password/change", Open, Credentials),

        ("GET", "/account/invitations/{token}", Open, NoLimit),
        ("POST", "/account/invitations/{token}/accept", Authorize, NoLimit),

        ("GET", "/account/manage/2fa", Authorize, NoLimit),
        ("POST", "/account/manage/2fa/authenticator", Authorize, Credentials),
        ("POST", "/account/manage/2fa/enable", Authorize, Credentials),
        ("POST", "/account/manage/2fa/disable", Authorize, Credentials),
        ("POST", "/account/manage/2fa/recovery-codes", Authorize, Credentials),
        ("POST", "/account/manage/2fa/preferred", Authorize, NoLimit),
        ("POST", "/account/manage/2fa/methods/{method}/send", Authorize, Credentials),
        ("POST", "/account/manage/2fa/methods/{method}/enable", Authorize, Credentials),
        ("POST", "/account/sign-in/two-factor", Open, Credentials),

        ("GET", "/account/manage/personal-data", Authorize, NoLimit),
        ("POST", "/account/manage/delete-account", Authorize, Credentials),

        ("POST", "/account/email-sign-in/send", Open, Credentials),
        ("POST", "/account/email-sign-in", Open, Credentials),

        ("POST", "/account/passkeys/sign-in/options", Open, NoLimit),
        ("POST", "/account/passkeys/sign-in", Open, Credentials),
        ("GET", "/account/manage/passkeys", Authorize, NoLimit),
        ("POST", "/account/manage/passkeys/options", Authorize, NoLimit),
        ("POST", "/account/manage/passkeys", Authorize, NoLimit),
        ("DELETE", "/account/manage/passkeys/{id:guid}", Authorize, NoLimit),

        ("GET", "/account/pictures/{userId:guid}", AllowAnonymous, NoLimit),

        ("GET", "/account/manage/sessions", Authorize, NoLimit),
        ("DELETE", "/account/manage/sessions/{id:guid}", Authorize, NoLimit),
        ("DELETE", "/account/manage/sessions", Authorize, NoLimit),
    ];

    [Fact]
    public async Task EveryAccountRoute_ShouldMapOnce_WithItsGuards()
    {
        await using var app = await StartAsync();

        var mapped = app.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(route => route.RoutePattern.RawText!.StartsWith("/account/", StringComparison.Ordinal))
            .SelectMany(route => MethodsOf(route).Select(method => (Method: method, Pattern: route.RoutePattern.RawText!, Guard: GuardOf(route), Limit: LimitOf(route))))
            .Select(route => Describe(route.Method, route.Pattern, route.Guard, route.Limit))
            .ToList();

        mapped.Should().HaveCount(Expected.Length, "no route is mapped twice or dropped");
        mapped.Should().BeEquivalentTo(Expected.Select(route => Describe(route.Method, route.Pattern, route.Guard, route.Limit)));
    }

    private static string Describe(string method, string pattern, string guard, string limit) => $"{method,-6} {pattern} | {guard} | limit {limit}";

    private static IEnumerable<string> MethodsOf(RouteEndpoint route) => route.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["(any)"];

    private static string GuardOf(RouteEndpoint route)
        => route.Metadata.GetOrderedMetadata<IAuthorizeData>().Count > 0 ? Authorize
            : route.Metadata.GetMetadata<IAllowAnonymous>() is not null ? AllowAnonymous
            : Open;

    private static string LimitOf(RouteEndpoint route)
        => route.Metadata.GetOrderedMetadata<EnableRateLimitingAttribute>().LastOrDefault()?.PolicyName ?? NoLimit;

    private static async Task<RouteApp> StartAsync()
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
            .AddUserTokens(o => o.SigningKey = AccountsHost.SigningKey)
            .AddEmailConfirmation()
            .AddLockout()
            .AddRefreshTokens()
            .AddSessions()
            .AddTwoFactor(o => o.Issuer = "Tests")
            .AddEmailSignIn()
            .AddRoles()
            .AddPersonalData()
            .AddPasskeys(o =>
            {
                o.ServerDomain = "app.test";
                o.Origins.Add("https://app.test");
            })
            .AddPasswordChange()
            .AddSignIn()
            .AddOrganizations()
            .AddInvitations()
            .AddProfilePictures()
            .AddAccountEndpoints(o => o.Mode = SignUpMode.Open);
        builder.Services.AddJwtBearerAuthentication(o => { o.Issuer = "tests"; o.Audience = "tests"; o.SymmetricKey = "0123456789abcdef0123456789abcdef"; });
        builder.Services.AddJwtTokenIssuance(o => { o.Issuer = "tests"; o.Audience = "tests"; o.SigningKey = "0123456789abcdef0123456789abcdef"; });
        builder.Services.AddAuthorization();

        var web = builder.Build();
        web.UseApiDefaults(pipeline =>
        {
            pipeline.UseAuthentication();
            pipeline.UseAuthorization();
        });
        web.MapGroup("/account").MapUserAccountEndpoints();
        await web.StartAsync();

        return new RouteApp(web, database);
    }

    private sealed class RouteApp(WebApplication web, IdentityTestDatabase database) : IAsyncDisposable
    {
        public IServiceProvider Services => web.Services;

        public async ValueTask DisposeAsync()
        {
            await web.DisposeAsync();
            await database.DisposeAsync();
        }
    }
}
