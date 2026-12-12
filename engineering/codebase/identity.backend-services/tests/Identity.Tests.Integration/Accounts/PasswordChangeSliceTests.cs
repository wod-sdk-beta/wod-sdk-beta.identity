using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using OtpNet;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Core.Lockout;
using WoD.Sdk.Beta.Be.Identity.Core.Passwords;
using WoD.Sdk.Beta.Be.Identity.Core.Sessions;
using WoD.Sdk.Beta.Be.Identity.Core.SignIn;
using WoD.Sdk.Beta.Be.Identity.Core.Tokens;
using WoD.Sdk.Beta.Be.Identity.Core.TwoFactor;
using WoD.Sdk.Beta.Be.Identity.Mfa.Totp;

namespace WoD.Sdk.Beta.Be.Identity.Tests.Accounts;

/// <summary>The password change slice below the HTTP API: the forced change at sign-in with a second factor, and what a change does to sessions.</summary>
public sealed class PasswordChangeSliceTests
{
    private const string OldPassword = "old-password!";
    private const string NewPassword = "a brand new passphrase";

    private static AccountsHost CreateHost(Action<IdentityCoreOptions>? options = null) => AccountsHost.Create(
        identity => identity
            .AddArgon2Passwords()
            .AddUserTokens(o => o.SigningKey = AccountsHost.SigningKey)
            .AddLockout()
            .AddSessions()
            .AddTwoFactor(o => o.Issuer = "Tests")
            .AddPasswordChange()
            .AddSignIn(),
        options);

    [Fact]
    public async Task SignIn_ShouldForceTheChangeOnlyAfterTheSecondFactor_WhenThePasswordBreaksTheCurrentRules()
    {
        await using var host = CreateHost(options => options.Password.MinLength = 8);
        await using var scope = host.Scope();
        var services = scope.ServiceProvider;
        var twoFactor = services.GetRequiredService<UserTwoFactorService>();
        var signIn = services.GetRequiredService<SignInService>();
        var totp = services.GetRequiredService<ITotpService>();
        var user = new IdentityUserEntity { UserName = "rita", Email = "rita@example.test" };
        (await services.GetRequiredService<UserPasswordService>().CreateWithPasswordAsync(user, OldPassword)).IsSuccess.Should().BeTrue();
        var key = Base32Encoding.ToBytes(await twoFactor.ResetAuthenticatorKeyAsync(user));
        (await twoFactor.EnableAsync(user, TotpCodes.At(key, 0))).IsSuccess.Should().BeTrue();

        // The rule tightens after the password was stored.
        host.Provider.GetRequiredService<IdentityCoreOptions>().Password.MinLength = 15;

        var first = await signIn.PasswordSignInAsync("rita", OldPassword);

        first.Status.Should().Be(SignInStatus.RequiresTwoFactor, "the second factor comes before anything about the password is revealed");
        first.TwoFactorTicket.Should().NotBeNullOrEmpty();
        first.PasswordChangeTicket.Should().BeNull();
        (await signIn.TwoFactorSignInAsync(user.Id, first.TwoFactorTicket!, "000000")).Status.Should().Be(SignInStatus.Failed);

        var completed = await signIn.TwoFactorSignInAsync(user.Id, first.TwoFactorTicket!, TotpCodes.At(key, 1));

        completed.Status.Should().Be(SignInStatus.PasswordChangeRequired);
        completed.Principal.Should().BeNull();
        completed.UserId.Should().Be(user.Id.ToString());
        (await services.GetRequiredService<UserPasswordChangeService>().RedeemRequiredChangeTicketAsync(completed.PasswordChangeTicket))!.Id.Should().Be(user.Id);
    }

    [Fact]
    public async Task RecoveryCodeSignIn_ShouldForceTheChange_WhenThePasswordBreaksTheRules()
    {
        await using var host = CreateHost(options => options.Password.MinLength = 8);
        await using var scope = host.Scope();
        var services = scope.ServiceProvider;
        var twoFactor = services.GetRequiredService<UserTwoFactorService>();
        var signIn = services.GetRequiredService<SignInService>();
        var user = new IdentityUserEntity { UserName = "uma", Email = "uma@example.test" };
        (await services.GetRequiredService<UserPasswordService>().CreateWithPasswordAsync(user, OldPassword)).IsSuccess.Should().BeTrue();
        var key = Base32Encoding.ToBytes(await twoFactor.ResetAuthenticatorKeyAsync(user));
        (await twoFactor.EnableAsync(user, TotpCodes.At(key, 0))).IsSuccess.Should().BeTrue();
        var recovery = await twoFactor.GenerateRecoveryCodesAsync(user);
        host.Provider.GetRequiredService<IdentityCoreOptions>().Password.MinLength = 15;

        var first = await signIn.PasswordSignInAsync("uma", OldPassword);
        var completed = await signIn.RecoveryCodeSignInAsync(user.Id, first.TwoFactorTicket!, recovery[0]);

        completed.Status.Should().Be(SignInStatus.PasswordChangeRequired);
        completed.Principal.Should().BeNull();
        (await services.GetRequiredService<UserPasswordChangeService>().RedeemRequiredChangeTicketAsync(completed.PasswordChangeTicket))!.Id.Should().Be(user.Id);
    }

    [Fact]
    public async Task SecondFactorSignIn_ShouldFail_WhenAChangeTicketReachesAHostWithoutThePasswordChange()
    {
        await using var host = AccountsHost.Create(
            identity => identity
                .AddArgon2Passwords()
                .AddUserTokens(o => o.SigningKey = AccountsHost.SigningKey)
                .AddLockout()
                .AddTwoFactor(o => o.Issuer = "Tests")
                .AddSignIn(),
            options => options.Password.MinLength = 8);
        await using var scope = host.Scope();
        var services = scope.ServiceProvider;
        var twoFactor = services.GetRequiredService<UserTwoFactorService>();
        var user = new IdentityUserEntity { UserName = "vera", Email = "vera@example.test" };
        (await services.GetRequiredService<UserPasswordService>().CreateWithPasswordAsync(user, OldPassword)).IsSuccess.Should().BeTrue();
        var key = Base32Encoding.ToBytes(await twoFactor.ResetAuthenticatorKeyAsync(user));
        (await twoFactor.EnableAsync(user, TotpCodes.At(key, 0))).IsSuccess.Should().BeTrue();
        var ticket = services.GetRequiredService<UserTokenIssuer>().Issue(user, UserTokenPurposeConstants.TwoFactorSignInPasswordChange)!;

        var completed = await services.GetRequiredService<SignInService>().TwoFactorSignInAsync(user.Id, ticket, TotpCodes.At(key, 1));

        completed.Status.Should().Be(SignInStatus.Failed, "a host that cannot force the change must not open a session on a ticket that demands it");
        completed.Principal.Should().BeNull();
    }

    [Fact]
    public async Task SignIn_ShouldCompleteAsBefore_WhenThePasswordMeetsTheCurrentRules()
    {
        await using var host = CreateHost();
        await using var scope = host.Scope();
        var signIn = scope.ServiceProvider.GetRequiredService<SignInService>();
        var user = new IdentityUserEntity { UserName = "sol", Email = "sol@example.test" };
        await scope.ServiceProvider.GetRequiredService<UserPasswordService>().CreateWithPasswordAsync(user, NewPassword);

        var result = await signIn.PasswordSignInAsync("sol", NewPassword);

        result.Status.Should().Be(SignInStatus.Succeeded);
    }

    [Fact]
    public async Task Ticket_ShouldDieWithTheChangeItAuthorized()
    {
        await using var host = CreateHost(options => options.Password.MinLength = 8);
        await using var scope = host.Scope();
        var services = scope.ServiceProvider;
        var change = services.GetRequiredService<UserPasswordChangeService>();
        var user = new IdentityUserEntity { UserName = "tom", Email = "tom@example.test" };
        await services.GetRequiredService<UserPasswordService>().CreateWithPasswordAsync(user, OldPassword);
        host.Provider.GetRequiredService<IdentityCoreOptions>().Password.MinLength = 15;
        var ticket = (await services.GetRequiredService<SignInService>().PasswordSignInAsync("tom", OldPassword)).PasswordChangeTicket!;
        var holder = (await change.RedeemRequiredChangeTicketAsync(ticket))!;

        (await change.ChangeAsync(holder, currentPassword: null, NewPassword, code: null, isTicketed: true)).IsSuccess.Should().BeTrue();

        (await change.RedeemRequiredChangeTicketAsync(ticket)).Should().BeNull("the change rotated the stamp the ticket was bound to");
    }

    [Fact]
    public async Task Change_ShouldEndEveryOtherSession_AndKeepTheOneItWasMadeIn()
    {
        await using var host = CreateHost();
        await using var scope = host.Scope();
        var services = scope.ServiceProvider;
        var change = services.GetRequiredService<UserPasswordChangeService>();
        var sessions = services.GetRequiredService<UserSessionService>();
        var user = new IdentityUserEntity { UserName = "una", Email = "una@example.test" };
        await services.GetRequiredService<UserPasswordService>().CreateWithPasswordAsync(user, NewPassword);
        var here = await sessions.StartAsync(user, ["pwd"]);
        var elsewhere = await sessions.StartAsync(user, ["pwd"]);

        var changed = await change.ChangeAsync(user, NewPassword, "yet another passphrase", code: null, isTicketed: false, here.Id);

        changed.IsSuccess.Should().BeTrue();
        changed.IsSessionKept.Should().BeTrue();
        (await sessions.ValidateAsync(here.Id, user.Id)).Should().BeTrue("the session the change was made in takes the new stamp");
        (await sessions.ValidateAsync(elsewhere.Id, user.Id)).Should().BeFalse();
    }

    [Fact]
    public async Task Change_ShouldEndEverySession_WhenSignInAgainIsRequired()
    {
        await using var host = CreateHost(options => options.Password.Change.IsSignInAgainRequired = true);
        await using var scope = host.Scope();
        var services = scope.ServiceProvider;
        var change = services.GetRequiredService<UserPasswordChangeService>();
        var sessions = services.GetRequiredService<UserSessionService>();
        var user = new IdentityUserEntity { UserName = "vic", Email = "vic@example.test" };
        await services.GetRequiredService<UserPasswordService>().CreateWithPasswordAsync(user, NewPassword);
        var here = await sessions.StartAsync(user, ["pwd"]);

        var changed = await change.ChangeAsync(user, NewPassword, "yet another passphrase", code: null, isTicketed: false, here.Id);

        changed.IsSuccess.Should().BeTrue();
        changed.IsSessionKept.Should().BeFalse();
        (await sessions.ValidateAsync(here.Id, user.Id)).Should().BeFalse();
    }
}
