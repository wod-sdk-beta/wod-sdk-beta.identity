using System.Net;
using System.Net.Http.Json;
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
using WoD.Sdk.Beta.Be.Identity.Core.Endpoints;
using WoD.Sdk.Beta.Be.Identity.Core.Lockout;
using WoD.Sdk.Beta.Be.Identity.Core.Passwords;
using WoD.Sdk.Beta.Be.Identity.Core.SecurityStamps;
using WoD.Sdk.Beta.Be.Identity.Core.Sessions;
using WoD.Sdk.Beta.Be.Identity.Core.SignIn;
using WoD.Sdk.Beta.Be.Identity.Core.SignInLog;
using WoD.Sdk.Beta.Be.Identity.Core.Tokens;
using WoD.Sdk.Beta.Be.Identity.Core.TwoFactor;
using WoD.Sdk.Beta.Be.Meta;

namespace WoD.Sdk.Beta.Be.Identity.Tests.Accounts;

/// <summary>
/// The sign-in branches a happy path never reaches: a password attempt on an account without one, a second factor that
/// locks the account or meets a lockout before its code is read, and the proof that turns two-factor on for a passwordless
/// account, which is the session making the request and nothing else.
/// </summary>
public sealed class SignInBranchTests
{
    private const string Password = "correct horse battery";
    private const string Phone = "+998901234567";
    private const string Authenticator = "2fa:authenticator";

    private static AccountsHost CreateHost() => AccountsHost.Create(
        identity => identity
            .AddArgon2Passwords()
            .AddUserTokens(o => o.SigningKey = AccountsHost.SigningKey)
            .AddLockout()
            .AddTwoFactor(o => o.Issuer = "Tests")
            .AddSignIn()
            .AddSignInLog(),
        options => options.Lockout.MaxFailedAttempts = 2);

    [Fact]
    public async Task PasswordSignIn_ShouldAnswerAPasswordlessAccountAsAnUnknownOne_AndCountNothing()
    {
        await using var host = CreateHost();
        await using var scope = host.Scope();
        var signIn = scope.ServiceProvider.GetRequiredService<SignInService>();
        var phoneUser = new IdentityUserEntity { UserName = Phone, PhoneNumber = Phone, IsPhoneNumberConfirmed = true };
        (await scope.ServiceProvider.GetRequiredService<UserAccountService>().CreateAsync(phoneUser)).IsSuccess.Should().BeTrue();

        var unknown = await signIn.PasswordSignInAsync("+998907777777", "guess");
        var byName = new List<SignInResult>();
        for (var attempt = 0; attempt < 3; attempt++)
            byName.Add(await signIn.PasswordSignInAsync(Phone, "guess"));
        var byUser = await signIn.PasswordSignInAsync(phoneUser, "guess");

        foreach (var answer in byName.Append(byUser))
            (answer with { SignInLogEntryId = null }).Should().Be(unknown with { SignInLogEntryId = null }, "the answer is the one an unknown identifier gets");
        unknown.Status.Should().Be(SignInStatus.Failed);
        var stored = await host.ReloadAsync(phoneUser.Id);
        stored.AccessFailedCount.Should().Be(0, "no failed attempt counted");
        stored.LockoutEnd.Should().BeNull("three guesses are more than the two the lockout allows");
        (await RowsAsync(host)).Select(row => (row.UserId, row.Method, row.Result, row.Reason)).Should().Equal(
            (null, SignInMethodConstants.Password, SignInResultConstants.Failed, SignInReasonConstants.UnknownAccount),
            (phoneUser.Id, SignInMethodConstants.Password, SignInResultConstants.Failed, SignInReasonConstants.NoPassword),
            (phoneUser.Id, SignInMethodConstants.Password, SignInResultConstants.Failed, SignInReasonConstants.NoPassword),
            (phoneUser.Id, SignInMethodConstants.Password, SignInResultConstants.Failed, SignInReasonConstants.NoPassword),
            (phoneUser.Id, SignInMethodConstants.Password, SignInResultConstants.Failed, SignInReasonConstants.NoPassword));
    }

    [Fact]
    public async Task TwoFactorSignIn_ShouldLockTheAccount_AfterTooManyWrongCodes()
    {
        await using var host = CreateHost();
        await using var scope = host.Scope();
        var signIn = scope.ServiceProvider.GetRequiredService<SignInService>();
        var (user, key, _) = await EnrolAsync(scope.ServiceProvider, "wade");
        var challenge = await signIn.PasswordSignInAsync("wade", Password);
        challenge.Status.Should().Be(SignInStatus.RequiresTwoFactor);

        (await signIn.TwoFactorSignInAsync(user.Id, challenge.TwoFactorTicket!, "000000")).Status.Should().Be(SignInStatus.Failed);
        (await signIn.TwoFactorSignInAsync(user.Id, challenge.TwoFactorTicket!, "000000")).Status.Should().Be(SignInStatus.LockedOut, "the second wrong code reaches the maximum");
        var right = await signIn.TwoFactorSignInAsync(user.Id, challenge.TwoFactorTicket!, TotpCodes.At(key, 1));

        right.Status.Should().Be(SignInStatus.LockedOut, "a locked account refuses even the right code");
        right.Principal.Should().BeNull();
        (await host.ReloadAsync(user.Id)).LockoutEnd.Should().Be(host.Time.GetUtcNow() + TimeSpan.FromMinutes(5));
        (await RowsAsync(host, Authenticator)).Select(row => (row.Result, row.Reason)).Should().Equal(
            (SignInResultConstants.Failed, SignInReasonConstants.WrongCode),
            (SignInResultConstants.LockedOut, SignInReasonConstants.LockoutStarted),
            (SignInResultConstants.LockedOut, SignInReasonConstants.LockedOut));
    }

    [Fact]
    public async Task RecoveryCodeSignIn_ShouldCountWrongCodesTowardTheLockout()
    {
        await using var host = CreateHost();
        await using var scope = host.Scope();
        var services = scope.ServiceProvider;
        var signIn = services.GetRequiredService<SignInService>();
        var (user, _, recovery) = await EnrolAsync(services, "xena");
        var challenge = await signIn.PasswordSignInAsync("xena", Password);

        (await signIn.RecoveryCodeSignInAsync(user.Id, challenge.TwoFactorTicket!, "AAAAA-AAAAA")).Status.Should().Be(SignInStatus.Failed);
        (await signIn.RecoveryCodeSignInAsync(user.Id, challenge.TwoFactorTicket!, "AAAAA-AAAAA")).Status.Should().Be(SignInStatus.LockedOut, "wrong recovery codes count like wrong codes");
        var right = await signIn.RecoveryCodeSignInAsync(user.Id, challenge.TwoFactorTicket!, recovery[0]);

        right.Status.Should().Be(SignInStatus.LockedOut);
        (await services.GetRequiredService<UserTwoFactorService>().CountRecoveryCodesAsync(user)).Should().Be(10, "the locked account's right code stays unspent");
        (await RowsAsync(host, SignInMethodConstants.RecoveryCode)).Select(row => (row.Result, row.Reason)).Should().Equal(
            (SignInResultConstants.Failed, SignInReasonConstants.WrongCode),
            (SignInResultConstants.LockedOut, SignInReasonConstants.LockoutStarted),
            (SignInResultConstants.LockedOut, SignInReasonConstants.LockedOut));
    }

    [Fact]
    public async Task SecondFactor_ShouldRefuseALockedOutPerson_BeforeTheCodeIsChecked()
    {
        await using var host = CreateHost();
        await using var scope = host.Scope();
        var services = scope.ServiceProvider;
        var signIn = services.GetRequiredService<SignInService>();
        var (user, key, _) = await EnrolAsync(services, "yara");
        var challenge = await signIn.PasswordSignInAsync("yara", Password);
        var code = TotpCodes.At(key, 1);
        (await services.GetRequiredService<UserLockoutService>().LockUntilAsync(user, host.Time.GetUtcNow().AddMinutes(5))).IsSuccess.Should().BeTrue();

        (await signIn.TwoFactorSignInAsync(user.Id, challenge.TwoFactorTicket!, code)).Status.Should().Be(SignInStatus.LockedOut);

        (await RowsAsync(host, Authenticator)).Select(row => (row.Result, row.Reason)).Should().Equal((SignInResultConstants.LockedOut, SignInReasonConstants.LockedOut));
        host.Time.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1));
        var again = await signIn.PasswordSignInAsync("yara", Password);
        again.Status.Should().Be(SignInStatus.RequiresTwoFactor, "the lockout is over");
        (await signIn.TwoFactorSignInAsync(user.Id, again.TwoFactorTicket!, code)).IsSuccess.Should().BeTrue("the refused code was never checked, so its time step is not spent");
    }

    [Fact]
    public async Task RecoveryCodeSignIn_ShouldRefuseALockedOutPerson_BeforeTheCodeIsSpent()
    {
        await using var host = CreateHost();
        await using var scope = host.Scope();
        var services = scope.ServiceProvider;
        var signIn = services.GetRequiredService<SignInService>();
        var twoFactor = services.GetRequiredService<UserTwoFactorService>();
        var (user, _, recovery) = await EnrolAsync(services, "zane");
        var challenge = await signIn.PasswordSignInAsync("zane", Password);
        (await services.GetRequiredService<UserLockoutService>().LockUntilAsync(user, host.Time.GetUtcNow().AddMinutes(5))).IsSuccess.Should().BeTrue();

        (await signIn.RecoveryCodeSignInAsync(user.Id, challenge.TwoFactorTicket!, recovery[0])).Status.Should().Be(SignInStatus.LockedOut);

        (await twoFactor.CountRecoveryCodesAsync(user)).Should().Be(10, "a locked-out person's recovery code is not spent");
        host.Time.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1));
        var again = await signIn.PasswordSignInAsync("zane", Password);
        (await signIn.RecoveryCodeSignInAsync(user.Id, again.TwoFactorTicket!, recovery[0])).IsSuccess.Should().BeTrue("the same code works once the lockout ends");
        (await twoFactor.CountRecoveryCodesAsync(user)).Should().Be(9);
    }

    [Fact]
    public async Task EnableTwoFactor_ShouldAcceptAPasswordlessAccount_OnAFreshCookieSession()
    {
        await using var app = await StartCookieAppAsync();
        var userId = await app.SignUpAsync(Email);
        using var browser = app.CreateClient("Browser/1.0");
        await app.SignInAsync(browser, Email);
        await app.StripPasswordAsync(userId);
        var key = await StartEnrolmentAsync(browser);

        using var enabled = await browser.PostAsJsonAsync("/account/manage/2fa/enable", new { code = TotpCodes.At(key, 0) });

        enabled.StatusCode.Should().Be(HttpStatusCode.OK, "the session was signed in moments ago, and the route hands its id to the proof");
        (await app.ReloadAsync(userId)).IsTwoFactorEnabled.Should().BeTrue();
    }

    [Fact]
    public async Task EnableTwoFactor_ShouldRefuseAPasswordlessAccount_OnAStaleCookieSession_EvenWithAFreshOneElsewhere()
    {
        await using var app = await StartCookieAppAsync();
        var userId = await app.SignUpAsync(Email);
        using var laptop = app.CreateClient("Laptop/1.0");
        using var phone = app.CreateClient("Phone/2.0");
        await app.SignInAsync(laptop, Email);
        await app.SignInAsync(phone, Email);
        await app.StripPasswordAsync(userId);
        await app.AgeSessionAsync(userId, "Laptop/1.0", ReauthenticationService.FreshSessionWindow + TimeSpan.FromMinutes(1));
        var key = await StartEnrolmentAsync(laptop);
        (await app.SessionsAsync(userId)).Should().HaveCount(2, "two cookies, two sessions");
        (await laptop.GetAsync("/account/manage/info")).StatusCode.Should().Be(HttpStatusCode.OK, "the stale session still works; it is only no proof");

        using var refused = await laptop.PostAsJsonAsync("/account/manage/2fa/enable", new { code = TotpCodes.At(key, 0) });

        refused.StatusCode.Should().Be(HttpStatusCode.Forbidden, "the account has a fresh session, but this request is not on it");
        (await refused.Content.ReadAsStringAsync()).Should().Contain("ReauthenticationRequired");
        (await app.ReloadAsync(userId)).IsTwoFactorEnabled.Should().BeFalse();
        using var accepted = await phone.PostAsJsonAsync("/account/manage/2fa/enable", new { code = TotpCodes.At(key, 0) });
        accepted.StatusCode.Should().Be(HttpStatusCode.OK, "the same code, on the fresh session");
        (await app.ReloadAsync(userId)).IsTwoFactorEnabled.Should().BeTrue();
    }

    private const string Email = "erin@example.test";

    /// <summary>A person with a password and the authenticator on, with its key and recovery codes.</summary>
    private static async Task<(IdentityUserEntity User, byte[] Key, string[] RecoveryCodes)> EnrolAsync(IServiceProvider services, string name)
    {
        var user = new IdentityUserEntity { UserName = name, Email = $"{name}@example.test" };
        await services.GetRequiredService<UserPasswordService>().CreateWithPasswordAsync(user, Password);
        var twoFactor = services.GetRequiredService<UserTwoFactorService>();
        var key = Base32Encoding.ToBytes(await twoFactor.ResetAuthenticatorKeyAsync(user));
        (await twoFactor.EnableAsync(user, TotpCodes.At(key, 0))).IsSuccess.Should().BeTrue();
        return (user, key, [.. await twoFactor.GenerateRecoveryCodesAsync(user)]);
    }

    private static async Task<List<IdentitySignInLogEntryEntity>> RowsAsync(AccountsHost host, string? method = null)
    {
        await using var scope = host.Scope();
        var rows = scope.ServiceProvider.GetRequiredService<IdentityDbContext>().SignInLog.AsNoTracking();
        return await (method is null ? rows : rows.Where(row => row.Method == method)).OrderBy(row => row.Id).ToListAsync();
    }

    /// <summary>Sets up the authenticator's pending key through the route and returns it, as an app shows it for the person to scan.</summary>
    private static async Task<byte[]> StartEnrolmentAsync(HttpClient client)
    {
        using var response = await client.PostAsync("/account/manage/2fa/authenticator", null);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        return Base32Encoding.ToBytes(body.GetProperty("data").GetProperty("sharedKey").GetString());
    }

    private static async Task<CookieApp> StartCookieAppAsync()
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
            .AddSecurityStampValidation(o => o.ValidationInterval = TimeSpan.Zero)
            .AddSessions()
            .AddSignInLog()
            .AddTwoFactor(o => o.Issuer = "Tests")
            .AddSignIn()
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
        await IdentityTestDatabase.MigrateAsync(web.Services);
        await web.StartAsync();
        return new CookieApp(web, database);
    }

    private sealed class CookieApp(WebApplication web, IdentityTestDatabase database) : IAsyncDisposable
    {
        /// <summary>A browser: its own cookie jar, sent back by hand, as the test server's client keeps none.</summary>
        public HttpClient CreateClient(string userAgent)
        {
            var client = new HttpClient(new CookieJar { InnerHandler = web.GetTestServer().CreateHandler() }) { BaseAddress = new Uri("http://localhost") };
            client.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
            return client;
        }

        public async Task<Guid> SignUpAsync(string email)
        {
            await using var scope = web.Services.CreateAsyncScope();
            var user = new IdentityUserEntity { UserName = email, Email = email };
            (await scope.ServiceProvider.GetRequiredService<UserPasswordService>().CreateWithPasswordAsync(user, Password)).IsSuccess.Should().BeTrue();
            return user.Id;
        }

        public async Task SignInAsync(HttpClient client, string identifier)
        {
            using var response = await client.PostAsJsonAsync("/account/sign-in?useCookies=true", new { identifier, password = Password });
            response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        }

        /// <summary>Makes the account passwordless once its cookie sessions exist, as a phone or passkey sign-up leaves one.</summary>
        public async Task StripPasswordAsync(Guid userId)
        {
            await using var scope = web.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Set<IdentityUserEntity>()
                .Where(user => user.Id == userId)
                .ExecuteUpdateAsync(set => set.SetProperty(user => user.PasswordHash, (string?)null));
        }

        /// <summary>Moves the start of the session a browser holds back by <paramref name="age"/>.</summary>
        public async Task AgeSessionAsync(Guid userId, string userAgent, TimeSpan age)
        {
            await using var scope = web.Services.CreateAsyncScope();
            var createdAt = DateTimeOffset.UtcNow - age;
            await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Sessions
                .Where(session => session.UserId == userId && session.UserAgent == userAgent)
                .ExecuteUpdateAsync(set => set.SetProperty(session => session.CreatedAt, createdAt));
        }

        public async Task<IdentityUserEntity> ReloadAsync(Guid userId)
        {
            await using var scope = web.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<UserAccountService>().FindByIdAsync(userId)
                ?? throw new InvalidOperationException($"User {userId} is missing.");
        }

        public async Task<List<IdentitySessionEntity>> SessionsAsync(Guid userId)
        {
            await using var scope = web.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Sessions.AsNoTracking().Where(session => session.UserId == userId).ToListAsync();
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
