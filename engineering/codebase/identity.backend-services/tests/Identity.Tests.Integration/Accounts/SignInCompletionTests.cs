using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OtpNet;
using WoD.Sdk.Beta.Be.Identity.Cookies;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Core.EmailSignIn;
using WoD.Sdk.Beta.Be.Identity.Core.Endpoints;
using WoD.Sdk.Beta.Be.Identity.Core.Lockout;
using WoD.Sdk.Beta.Be.Identity.Core.Passwords;
using WoD.Sdk.Beta.Be.Identity.Core.RefreshTokens;
using WoD.Sdk.Beta.Be.Identity.Core.SecurityStamps;
using WoD.Sdk.Beta.Be.Identity.Core.Sessions;
using WoD.Sdk.Beta.Be.Identity.Core.SignIn;
using WoD.Sdk.Beta.Be.Identity.Core.SignInLog;
using WoD.Sdk.Beta.Be.Identity.Core.Tokens;
using WoD.Sdk.Beta.Be.Identity.Core.TwoFactor;
using WoD.Sdk.Beta.Be.Identity.Jwt;
using WoD.Sdk.Beta.Be.Identity.Jwt.Issuance;
using WoD.Sdk.Beta.Be.Meta;

namespace WoD.Sdk.Beta.Be.Identity.Tests.Accounts;

/// <summary>
/// The account sign-in routes through the one completion: the challenge a password step answers, the codes a wrong second
/// factor is refused with, the session each cookie sign-in starts and the bearer pair each entry issues.
/// </summary>
public sealed class SignInCompletionTests
{
    private const string Password = "correct horse battery";
    private const string JwtKey = "0123456789abcdef0123456789abcdef";

    [Fact]
    public async Task PasswordChallenge_ShouldCarryTheTicket_AndTheTwoFactorRouteShouldFinishIt()
    {
        await using var app = await StartAsync(isBearer: true);
        var person = await app.CreateUserAsync("ada", withTwoFactor: true);
        using var client = app.CreateClient();

        using var challenge = await client.PostAsJsonAsync("/account/sign-in", new { identifier = person.Email, password = Password });

        challenge.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var problem = await ProblemAsync(challenge);
        problem.GetProperty(IdentityErrorCodeConstants.ProblemCodeKey).GetString().Should().Be(IdentityErrorCodeConstants.TwoFactorRequired);
        problem.GetProperty("userId").GetString().Should().Be(person.Id.ToString());
        var ticket = problem.GetProperty("twoFactorTicket").GetString();
        ticket.Should().NotBeNullOrEmpty("a password challenge exposes its ticket, so the code step never resends");

        using var finished = await client.PostAsJsonAsync("/account/sign-in/two-factor", new { userId = person.Id, ticket, twoFactorCode = TotpCodes.At(person.Key, 1) });

        (await DataAsync(finished)).GetProperty("accessToken").GetString().Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task SecondFactorRoute_ShouldAnswerInvalidTwoFactorCode_ForAWrongCode()
    {
        await using var app = await StartAsync(isBearer: true);
        var person = await app.CreateUserAsync("bea", withTwoFactor: true);
        var ticket = await app.TicketOfAsync(person.Email);
        using var client = app.CreateClient();

        using var wrong = await client.PostAsJsonAsync("/account/sign-in/two-factor", new { userId = person.Id, ticket, twoFactorCode = "000000" });

        wrong.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await ProblemAsync(wrong)).GetProperty(IdentityErrorCodeConstants.ProblemCodeKey).GetString().Should().Be(IdentityErrorCodeConstants.InvalidTwoFactorCode);
    }

    [Fact]
    public async Task SignInRoute_ShouldAnswerInvalidTwoFactorCode_ForAWrongInlineCode()
    {
        await using var app = await StartAsync(isBearer: true);
        var person = await app.CreateUserAsync("cal", withTwoFactor: true);
        using var client = app.CreateClient();

        using var wrong = await client.PostAsJsonAsync("/account/sign-in", new { identifier = person.Email, password = Password, twoFactorCode = "000000" });

        wrong.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await ProblemAsync(wrong)).GetProperty(IdentityErrorCodeConstants.ProblemCodeKey).GetString().Should().Be(IdentityErrorCodeConstants.InvalidTwoFactorCode);
    }

    [Fact]
    public async Task RecoveryCodeOnSignIn_ShouldAnswerInvalidRecoveryCode_WhenItIsWrong()
    {
        await using var app = await StartAsync(isBearer: true);
        var person = await app.CreateUserAsync("dov", withTwoFactor: true);
        using var client = app.CreateClient();

        using var wrong = await client.PostAsJsonAsync("/account/sign-in", new { identifier = person.Email, password = Password, recoveryCode = "not-a-recovery-code" });

        wrong.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await ProblemAsync(wrong)).GetProperty(IdentityErrorCodeConstants.ProblemCodeKey).GetString().Should().Be(IdentityErrorCodeConstants.InvalidRecoveryCode);
    }

    [Fact]
    public async Task CookieSignIn_ShouldStartOneSession_AndNameItInTheLogRow()
    {
        await using var app = await StartAsync(isBearer: false);
        var person = await app.CreateUserAsync("eli");
        using var browser = app.CreateBrowser();

        using var signedIn = await browser.PostAsJsonAsync("/account/sign-in?useCookies=true", new { identifier = person.Email, password = Password });

        signedIn.StatusCode.Should().Be(HttpStatusCode.NoContent);
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var session = await db.Sessions.AsNoTracking().SingleAsync(row => row.UserId == person.Id);
        var row = await db.SignInLog.AsNoTracking().SingleAsync(entry => entry.UserId == person.Id);
        row.Result.Should().Be(SignInResultConstants.Succeeded);
        row.SessionId.Should().Be(session.Id);
        using var listed = await browser.GetAsync("/account/manage/sessions");
        var current = (await DataAsync(listed)).EnumerateArray().Single();
        current.GetProperty("id").GetGuid().Should().Be(session.Id);
        current.GetProperty("isCurrent").GetBoolean().Should().BeTrue("the cookie carries the new session's sid");
    }

    [Fact]
    public async Task BearerSignIn_ShouldIssueARefreshToken_OnEveryEntry()
    {
        await using var app = await StartAsync(isBearer: true);
        var plain = await app.CreateUserAsync("fay");
        var guarded = await app.CreateUserAsync("gus", withTwoFactor: true);
        using var client = app.CreateClient();

        using var byPassword = await client.PostAsJsonAsync("/account/sign-in", new { identifier = plain.Email, password = Password });
        using var byEmailCode = await client.PostAsJsonAsync("/account/email-sign-in", new { email = plain.Email, code = await app.EmailCodeAsync(plain.Email) });
        var ticket = await app.TicketOfAsync(guarded.Email);
        using var bySecondFactor = await client.PostAsJsonAsync("/account/sign-in/two-factor", new { userId = guarded.Id, ticket, twoFactorCode = TotpCodes.At(guarded.Key, 1) });

        var refreshTokens = new List<string?>();
        foreach (var answer in new[] { byPassword, byEmailCode, bySecondFactor })
            refreshTokens.Add((await DataAsync(answer)).GetProperty("refreshToken").GetString());

        refreshTokens.Should().OnlyContain(token => !string.IsNullOrEmpty(token));
        refreshTokens.Distinct().Should().HaveCount(3);
    }

    [Fact]
    public async Task BearerSignIn_ShouldBeRefusedBeforeTheCodeIsSpent_OnACookieOnlyHost()
    {
        await using var app = await StartAsync(isBearer: false);
        var person = await app.CreateUserAsync("hal");
        var code = await app.EmailCodeAsync(person.Email);
        using var browser = app.CreateBrowser();

        using var refused = await browser.PostAsJsonAsync("/account/email-sign-in", new { email = person.Email, code });

        refused.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ProblemAsync(refused)).GetProperty(IdentityErrorCodeConstants.ProblemCodeKey).GetString().Should().Be(AccountApiErrorCodeConstants.BearerSignInUnsupported);
        using var retried = await browser.PostAsJsonAsync("/account/email-sign-in?useCookies=true", new { email = person.Email, code });
        retried.StatusCode.Should().Be(HttpStatusCode.NoContent, "the refused bearer attempt left the code unspent");
    }

    private static async Task<JsonElement> DataAsync(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.GetProperty("data").Clone();
    }

    private static async Task<JsonElement> ProblemAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    private static async Task<CompletionApp> StartAsync(bool isBearer)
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
            .AddLockout()
            .AddRefreshTokens()
            .AddSecurityStampValidation(o => o.ValidationInterval = TimeSpan.Zero)
            .AddSessions()
            .AddSignInLog()
            .AddTwoFactor(o => o.Issuer = "Tests")
            .AddEmailSignIn()
            .AddSignIn()
            .AddAccountEndpoints(o => o.Mode = SignUpMode.Open);
        if (isBearer)
        {
            builder.Services.AddJwtBearerAuthentication(o => { o.Issuer = "tests"; o.Audience = "tests"; o.SymmetricKey = JwtKey; });
            builder.Services.AddJwtTokenIssuance(o => { o.Issuer = "tests"; o.Audience = "tests"; o.SigningKey = JwtKey; });
        }
        else
        {
            builder.Services.AddCookieAuthentication(o => o.Mode = AuthChallengeMode.Api);
        }

        builder.Services.AddAuthorization();

        var web = builder.Build();
        web.UseApiDefaults(pipeline =>
        {
            pipeline.UseAuthentication();
            pipeline.UseAuthorization();
        });
        web.MapGroup("/account").MapUserAccountEndpoints();
        await IdentityTestDatabase.MigrateAsync(web.Services);
        await web.StartAsync();
        return new CompletionApp(web, database);
    }

    private sealed record Person(Guid Id, string Email, byte[] Key);

    private sealed class CompletionApp(WebApplication web, IdentityTestDatabase database) : IAsyncDisposable
    {
        public IServiceProvider Services => web.Services;

        public HttpClient CreateClient() => web.GetTestServer().CreateClient();

        /// <summary>A browser: its own cookie jar, sent back by hand, as the test server's client keeps none.</summary>
        public HttpClient CreateBrowser()
            => new(new CookieJar { InnerHandler = web.GetTestServer().CreateHandler() }) { BaseAddress = new Uri("http://localhost") };

        /// <summary>A person with a password, and with the authenticator on when asked.</summary>
        public async Task<Person> CreateUserAsync(string name, bool withTwoFactor = false)
        {
            await using var scope = web.Services.CreateAsyncScope();
            var services = scope.ServiceProvider;
            var user = new IdentityUserEntity { UserName = name, Email = $"{name}@example.test" };
            (await services.GetRequiredService<UserPasswordService>().CreateWithPasswordAsync(user, Password)).IsSuccess.Should().BeTrue();
            var key = Array.Empty<byte>();
            if (withTwoFactor)
            {
                var twoFactor = services.GetRequiredService<UserTwoFactorService>();
                key = Base32Encoding.ToBytes(await twoFactor.ResetAuthenticatorKeyAsync(user));
                (await twoFactor.EnableAsync(user, TotpCodes.At(key, 0))).IsSuccess.Should().BeTrue();
            }

            return new Person(user.Id, user.Email, key);
        }

        /// <summary>The ticket of a password step the person's second factor answers, read from the service as the route no longer must.</summary>
        public async Task<string> TicketOfAsync(string email)
        {
            await using var scope = web.Services.CreateAsyncScope();
            var first = await scope.ServiceProvider.GetRequiredService<SignInService>().PasswordSignInAsync(email, Password);
            first.Status.Should().Be(SignInStatus.RequiresTwoFactor);
            return first.TwoFactorTicket!;
        }

        public async Task<string> EmailCodeAsync(string email)
        {
            await using var scope = web.Services.CreateAsyncScope();
            var created = await scope.ServiceProvider.GetRequiredService<UserEmailSignInService>().CreateCodeAsync(email);
            return created!.Value.Code.Code!;
        }

        public async ValueTask DisposeAsync()
        {
            await web.DisposeAsync();
            await database.DisposeAsync();
        }
    }

    /// <summary>Keeps the last cookie each response set and sends it on every request, whatever its Secure flag.</summary>
    private sealed class CookieJar : DelegatingHandler
    {
        private string? _cookie;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (_cookie is not null)
                request.Headers.Add("Cookie", _cookie);

            var response = await base.SendAsync(request, cancellationToken);
            if (response.Headers.TryGetValues("Set-Cookie", out var values))
            {
                var pair = values.Last().Split(';')[0];
                _cookie = pair.EndsWith('=') ? null : pair;
            }

            return response;
        }
    }
}
