using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OtpNet;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Core.Lockout;
using WoD.Sdk.Beta.Be.Identity.Core.Passwords;
using WoD.Sdk.Beta.Be.Identity.Core.SignIn;
using WoD.Sdk.Beta.Be.Identity.Core.SignInLog;
using WoD.Sdk.Beta.Be.Identity.Core.Tokens;
using WoD.Sdk.Beta.Be.Identity.Core.TwoFactor;
using WoD.Sdk.Beta.Be.Identity.Mfa.Totp;

namespace WoD.Sdk.Beta.Be.Identity.Tests.Accounts;

/// <summary>The sign-in log (I16): every attempt <c>SignInService</c> judges, masked, and the retention cleanup.</summary>
public sealed class SignInLogTests
{
    private const string Password = "correct horse battery";

    private static AccountsHost CreateHost(Action<SignInLogOptions>? log = null) => AccountsHost.Create(
        identity => identity
            .AddArgon2Passwords()
            .AddUserTokens(o => o.SigningKey = AccountsHost.SigningKey)
            .AddLockout()
            .AddTwoFactor(o => o.Issuer = "Tests")
            .AddSignIn()
            .AddSignInLog(log),
        options => options.Lockout.MaxFailedAttempts = 2);

    [Fact]
    public async Task PasswordAttempts_ShouldEachLeaveAMaskedRow()
    {
        await using var host = CreateHost();
        await using var scope = host.Scope();
        var user = new IdentityUserEntity { UserName = "vera", Email = "vera@example.test" };
        await scope.ServiceProvider.GetRequiredService<UserPasswordService>().CreateWithPasswordAsync(user, Password);
        var signIn = scope.ServiceProvider.GetRequiredService<SignInService>();

        (await signIn.PasswordSignInAsync("nobody@example.test", Password)).Status.Should().Be(SignInStatus.Failed);
        (await signIn.PasswordSignInAsync("vera@example.test", "wrong")).Status.Should().Be(SignInStatus.Failed);
        (await signIn.PasswordSignInAsync("vera", "wrong")).Status.Should().Be(SignInStatus.LockedOut);
        (await signIn.PasswordSignInAsync("vera", Password)).Status.Should().Be(SignInStatus.LockedOut);
        host.Time.Advance(TimeSpan.FromMinutes(5));
        var success = await signIn.PasswordSignInAsync("vera@example.test", Password);

        success.SignInLogEntryId.Should().NotBeNull();
        var rows = await RowsAsync(host);
        rows.Select(row => (row.UserId, row.SubjectMasked, row.Method, row.Result, row.Reason)).Should().Equal(
            (null, "n***@example.test", SignInMethodConstants.Password, SignInResultConstants.Failed, SignInReasonConstants.UnknownAccount),
            (user.Id, "v***@example.test", SignInMethodConstants.Password, SignInResultConstants.Failed, SignInReasonConstants.WrongPassword),
            (user.Id, "ve***", SignInMethodConstants.Password, SignInResultConstants.LockedOut, SignInReasonConstants.LockoutStarted),
            (user.Id, "ve***", SignInMethodConstants.Password, SignInResultConstants.LockedOut, SignInReasonConstants.LockedOut),
            (user.Id, "v***@example.test", SignInMethodConstants.Password, SignInResultConstants.Succeeded, null));
        rows[^1].Id.Should().Be(success.SignInLogEntryId!.Value);
        rows.Should().OnlyContain(row => row.OccurredAt <= host.Time.GetUtcNow() && row.SessionId == null && row.IpMasked == null);
        (await scope.ServiceProvider.GetRequiredService<SignInLogService>().ListForUserAsync(user.Id, take: 2))
            .Select(row => row.Id).Should().Equal(rows[^1].Id, rows[^2].Id);
    }

    [Fact]
    public async Task SecondFactorAttempts_ShouldNameTheirMethod()
    {
        await using var host = CreateHost();
        await using var scope = host.Scope();
        var services = scope.ServiceProvider;
        var user = new IdentityUserEntity { UserName = "wade", Email = "wade@example.test" };
        await services.GetRequiredService<UserPasswordService>().CreateWithPasswordAsync(user, Password);
        var twoFactor = services.GetRequiredService<UserTwoFactorService>();
        var totp = services.GetRequiredService<ITotpService>();
        var key = Base32Encoding.ToBytes(await twoFactor.ResetAuthenticatorKeyAsync(user));
        await twoFactor.EnableAsync(user, totp.ComputeCode(key));
        var recovery = await twoFactor.GenerateRecoveryCodesAsync(user);
        var signIn = services.GetRequiredService<SignInService>();

        var first = await signIn.PasswordSignInAsync("wade", Password);
        await signIn.TwoFactorSignInAsync(user.Id, "forged-ticket", totp.ComputeCode(key));
        await signIn.TwoFactorSignInAsync(user.Id, first.TwoFactorTicket!, "000000");
        var second = await signIn.PasswordSignInAsync("wade", Password);
        (await signIn.RecoveryCodeSignInAsync(user.Id, second.TwoFactorTicket!, recovery[0])).IsSuccess.Should().BeTrue();

        (await RowsAsync(host)).Select(row => (row.Method, row.Result, row.Reason)).Should().Equal(
            (SignInMethodConstants.Password, SignInResultConstants.TwoFactorRequired, null),
            ("2fa:authenticator", SignInResultConstants.Failed, SignInReasonConstants.InvalidTicket),
            ("2fa:authenticator", SignInResultConstants.Failed, SignInReasonConstants.WrongCode),
            (SignInMethodConstants.Password, SignInResultConstants.TwoFactorRequired, null),
            (SignInMethodConstants.RecoveryCode, SignInResultConstants.Succeeded, null));
    }

    [Fact]
    public async Task Cleanup_ShouldDeleteOnlyRowsPastTheRetention_EvenWhenReplicasRunItTogether()
    {
        await using var host = CreateHost(o => o.RetentionDays = 30);
        var now = host.Time.GetUtcNow();
        await using (var seed = host.Scope())
        {
            var context = seed.ServiceProvider.GetRequiredService<IdentityDbContext>();
            context.SignInLog.AddRange(Enumerable.Range(0, 40).Select(day => new IdentitySignInLogEntryEntity
            {
                OccurredAt = now.AddDays(-day).AddMinutes(-1),
                Method = SignInMethodConstants.Password,
                Result = SignInResultConstants.Failed,
            }));
            await context.SaveChangesAsync();
        }

        await using var first = host.Scope();
        await using var second = host.Scope();
        var deleted = await Task.WhenAll(
            first.ServiceProvider.GetRequiredService<SignInLogService>().DeleteExpiredAsync(),
            second.ServiceProvider.GetRequiredService<SignInLogService>().DeleteExpiredAsync());

        deleted.Sum().Should().Be(10, "days 30 to 39 lie past a 30-day retention, and each row goes once");
        (await RowsAsync(host)).Should().HaveCount(30).And.OnlyContain(row => row.OccurredAt >= now.AddDays(-30));
    }

    [Fact]
    public async Task CleanupJob_ShouldRunAtStartup()
    {
        await using var host = CreateHost();
        await using (var seed = host.Scope())
        {
            var context = seed.ServiceProvider.GetRequiredService<IdentityDbContext>();
            context.SignInLog.Add(new IdentitySignInLogEntryEntity { OccurredAt = host.Time.GetUtcNow().AddDays(-181), Method = "password", Result = "failed" });
            context.SignInLog.Add(new IdentitySignInLogEntryEntity { OccurredAt = host.Time.GetUtcNow().AddDays(-179), Method = "password", Result = "failed" });
            await context.SaveChangesAsync();
        }

        // Every retention job starts too; their first pass waits a minute of the host's fake clock, so only the sign-in log's runs.
        var jobs = host.Provider.GetServices<IHostedService>().Where(service => service.GetType().Name == "PeriodicJobBackgroundService").ToList();
        foreach (var job in jobs)
            await job.StartAsync(CancellationToken.None);
        for (var wait = 0; wait < 100 && (await RowsAsync(host)).Count > 1; wait++)
            await Task.Delay(50);
        foreach (var job in jobs)
            await job.StopAsync(CancellationToken.None);

        (await RowsAsync(host)).Should().ContainSingle().Which.OccurredAt.Should().Be(host.Time.GetUtcNow().AddDays(-179));
    }

    [Fact]
    public async Task SignInLog_ShouldRecordTheSecondFactorRowAsARequiredChange()
    {
        await using var host = AccountsHost.Create(
            identity => identity
                .AddArgon2Passwords()
                .AddUserTokens(o => o.SigningKey = AccountsHost.SigningKey)
                .AddLockout()
                .AddTwoFactor(o => o.Issuer = "Tests")
                .AddPasswordChange()
                .AddSignIn()
                .AddSignInLog(null),
            options => options.Password.MinLength = 8);
        await using var scope = host.Scope();
        var services = scope.ServiceProvider;
        var user = new IdentityUserEntity { UserName = "bree", Email = "bree@example.test" };
        await services.GetRequiredService<UserPasswordService>().CreateWithPasswordAsync(user, "old-password!");
        var twoFactor = services.GetRequiredService<UserTwoFactorService>();
        var key = Base32Encoding.ToBytes(await twoFactor.ResetAuthenticatorKeyAsync(user));
        await twoFactor.EnableAsync(user, TotpCodes.At(key, 0));
        host.Provider.GetRequiredService<IdentityCoreOptions>().Password.MinLength = 15;
        var signIn = services.GetRequiredService<SignInService>();

        var first = await signIn.PasswordSignInAsync("bree", "old-password!");
        (await signIn.TwoFactorSignInAsync(user.Id, first.TwoFactorTicket!, TotpCodes.At(key, 1))).Status.Should().Be(SignInStatus.PasswordChangeRequired);

        (await RowsAsync(host)).Select(row => (row.Method, row.Result, row.Reason)).Should().Equal(
            (SignInMethodConstants.Password, SignInResultConstants.TwoFactorRequired, null),
            ("2fa:authenticator", SignInResultConstants.PasswordChangeRequired, SignInReasonConstants.PasswordBreaksRules));
    }

    [Fact]
    public async Task ClientId_ShouldNameOnlyTheAttemptItCameWith()
    {
        await using var host = CreateHost();
        await using var scope = host.Scope();
        var user = new IdentityUserEntity { UserName = "wade", Email = "wade@example.test" };
        await scope.ServiceProvider.GetRequiredService<UserPasswordService>().CreateWithPasswordAsync(user, Password);
        var signIn = scope.ServiceProvider.GetRequiredService<SignInService>();

        (await signIn.PasswordSignInAsync("wade", Password, new SignInContext { ClientId = "app-a" })).Status.Should().Be(SignInStatus.Succeeded);
        (await signIn.PasswordSignInAsync("wade", Password)).Status.Should().Be(SignInStatus.Succeeded);

        (await RowsAsync(host)).Select(row => row.ClientId).Should().Equal("app-a", null);
    }

    private static async Task<List<IdentitySignInLogEntryEntity>> RowsAsync(AccountsHost host)
    {
        await using var scope = host.Scope();
        return await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().SignInLog.AsNoTracking().OrderBy(row => row.Id).ToListAsync();
    }
}
