using System.Security.Claims;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using OtpNet;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Core.Lockout;
using WoD.Sdk.Beta.Be.Identity.Core.ExternalAccounts;
using WoD.Sdk.Beta.Be.Identity.Core.Passwords;
using WoD.Sdk.Beta.Be.Identity.Core.PersonalData;
using WoD.Sdk.Beta.Be.Identity.Core.Roles;
using WoD.Sdk.Beta.Be.Identity.Core.SignIn;
using WoD.Sdk.Beta.Be.Identity.Core.SignInLog;
using WoD.Sdk.Beta.Be.Identity.Core.Tokens;
using WoD.Sdk.Beta.Be.Identity.Core.TwoFactor;
using WoD.Sdk.Beta.Be.Identity.Core.UserClaims;
using WoD.Sdk.Beta.Be.Identity.Mfa.Totp;

namespace WoD.Sdk.Beta.Be.Identity.Tests.Accounts;

/// <summary>Roles, user claims, the principal factory, sign-in orchestration, two-factor and external accounts.</summary>
public sealed class RolesAndSignInTests
{
    private const string Password = "correct horse battery";

    private static AccountsHost CreateHost(Action<IdentityCoreOptions>? options = null) => AccountsHost.Create(
        identity => identity
            .AddArgon2Passwords()
            .AddUserTokens(o => o.SigningKey = AccountsHost.SigningKey)
            .AddLockout()
            .AddRoles()
            .AddUserClaims()
            .AddExternalAccounts()
            .AddTwoFactor(o => o.Issuer = "Tests")
            .AddPersonalData()
            .AddSignIn(),
        options);

    [Fact]
    public async Task Principal_ShouldCarryIdentityRolesRoleClaimsAndUserClaims()
    {
        await using var host = CreateHost();
        var user = await host.CreateUserAsync("nora");
        await using var scope = host.Scope();
        var roles = scope.ServiceProvider.GetRequiredService<RoleService>();
        var memberships = scope.ServiceProvider.GetRequiredService<UserRoleService>();
        var claims = scope.ServiceProvider.GetRequiredService<UserClaimService>();

        var admin = new IdentityRoleEntity { Name = "Admin" };
        (await roles.CreateAsync(admin)).IsSuccess.Should().BeTrue();
        (await roles.CreateAsync(new IdentityRoleEntity { Name = "ADMIN" })).Errors.Should().ContainSingle(e => e.Code == IdentityErrorCodeConstants.DuplicateRoleName);
        await roles.AddClaimAsync(admin, new Claim("permission", "users.write"));
        (await memberships.AddToRoleAsync(user, "admin")).IsSuccess.Should().BeTrue();
        (await memberships.AddToRoleAsync(user, "Admin")).Errors.Should().ContainSingle(e => e.Code == IdentityErrorCodeConstants.UserAlreadyInRole);
        (await memberships.AddToRoleAsync(user, "Missing")).Errors.Should().ContainSingle(e => e.Code == IdentityErrorCodeConstants.RoleNotFound);
        await claims.AddClaimsAsync(user, [new Claim("tier", "gold")]);

        var principal = await scope.ServiceProvider.GetRequiredService<UserClaimsPrincipalFactory>().CreateAsync(user);

        principal.Identity!.IsAuthenticated.Should().BeTrue();
        principal.Identity.Name.Should().Be("nora");
        principal.IsInRole("Admin").Should().BeTrue();
        principal.FindFirst(ClaimTypes.NameIdentifier)!.Value.Should().Be(user.Id.ToString());
        principal.FindFirst("AspNet.Identity.SecurityStamp")!.Value.Should().Be(user.SecurityStamp);
        principal.HasClaim("permission", "users.write").Should().BeTrue();
        principal.HasClaim("tier", "gold").Should().BeTrue();
        (await memberships.GetUserIdsInRoleAsync("admin")).Should().ContainSingle().Which.Should().Be(user.Id);
    }

    [Fact]
    public async Task ClaimRemoval_ShouldRotateTheStamp_ButRoleRemovalShouldNot()
    {
        await using var host = CreateHost();
        var user = await host.CreateUserAsync("owen");
        await using var scope = host.Scope();
        var tracked = (await scope.ServiceProvider.GetRequiredService<UserAccountService>().FindByIdAsync(user.Id))!;
        await scope.ServiceProvider.GetRequiredService<RoleService>().CreateAsync(new IdentityRoleEntity { Name = "Editor" });
        var memberships = scope.ServiceProvider.GetRequiredService<UserRoleService>();
        var claims = scope.ServiceProvider.GetRequiredService<UserClaimService>();
        await memberships.AddToRoleAsync(tracked, "Editor");
        await claims.AddClaimsAsync(tracked, [new Claim("beta", "yes")]);

        var stamp = tracked.SecurityStamp;
        (await memberships.RemoveFromRoleAsync(tracked, "Editor")).IsSuccess.Should().BeTrue();
        tracked.SecurityStamp.Should().Be(stamp, "the cookie reads its roles fresh, so nobody signs out");
        (await memberships.GetRolesAsync(tracked)).Should().BeEmpty();

        stamp = tracked.SecurityStamp;
        (await claims.RemoveClaimAsync(tracked, new Claim("beta", "yes"))).IsSuccess.Should().BeTrue();
        tracked.SecurityStamp.Should().NotBe(stamp);
        (await claims.GetClaimsAsync(tracked)).Should().BeEmpty();
    }

    [Fact]
    public async Task PasswordSignIn_ShouldSucceedByNameOrEmailAndLockAfterRepeatedFailures()
    {
        await using var host = CreateHost(o => o.Lockout.MaxFailedAttempts = 2);
        await using var scope = host.Scope();
        var passwords = scope.ServiceProvider.GetRequiredService<UserPasswordService>();
        var signIn = scope.ServiceProvider.GetRequiredService<SignInService>();
        (await passwords.CreateWithPasswordAsync(new IdentityUserEntity { UserName = "pete", Email = "pete@example.test" }, Password)).IsSuccess.Should().BeTrue();

        var byName = await signIn.PasswordSignInAsync("PETE", Password);
        byName.IsSuccess.Should().BeTrue();
        byName.Principal!.Identity!.Name.Should().Be("pete");
        (await signIn.PasswordSignInAsync("pete@example.test", Password)).IsSuccess.Should().BeTrue();
        (await signIn.PasswordSignInAsync("nobody", Password)).Status.Should().Be(SignInStatus.Failed);

        (await signIn.PasswordSignInAsync("pete", "wrong")).Status.Should().Be(SignInStatus.Failed);
        (await signIn.PasswordSignInAsync("pete", "wrong")).Status.Should().Be(SignInStatus.LockedOut);
        (await signIn.PasswordSignInAsync("pete", Password)).Status.Should().Be(SignInStatus.LockedOut);

        host.Time.Advance(TimeSpan.FromMinutes(5));
        (await signIn.PasswordSignInAsync("pete", Password)).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task PasswordSignIn_ShouldRefuseAnUnconfirmedEmail_WhenConfirmationIsRequired()
    {
        await using var host = CreateHost(o => o.SignIn.IsConfirmedEmailRequired = true);
        await using var scope = host.Scope();
        var passwords = scope.ServiceProvider.GetRequiredService<UserPasswordService>();
        var user = new IdentityUserEntity { UserName = "quinn", Email = "quinn@example.test" };
        await passwords.CreateWithPasswordAsync(user, Password);

        var result = await scope.ServiceProvider.GetRequiredService<SignInService>().PasswordSignInAsync("quinn", Password);

        result.Status.Should().Be(SignInStatus.NotAllowed);
        result.Principal.Should().BeNull();
    }

    [Fact]
    public async Task PasswordSignIn_ShouldAnswerAPasswordlessAccountAsUnknown_AndNeverLockItOut()
    {
        await using var host = CreateHost(o => o.Lockout.MaxFailedAttempts = 2);
        await using var scope = host.Scope();
        var signIn = scope.ServiceProvider.GetRequiredService<SignInService>();
        var phoneUser = new IdentityUserEntity { UserName = "+998901234567", PhoneNumber = "+998901234567", IsPhoneNumberConfirmed = true };
        (await scope.ServiceProvider.GetRequiredService<UserAccountService>().CreateAsync(phoneUser)).IsSuccess.Should().BeTrue();

        for (var attempt = 0; attempt < 5; attempt++)
            (await signIn.PasswordSignInAsync("+998901234567", "guess")).Status.Should().Be(SignInStatus.Failed, "an account without a password has nothing to guess");

        var stored = await host.ReloadAsync(phoneUser.Id);
        stored.AccessFailedCount.Should().Be(0, "no failed attempt counted");
        stored.LockoutEnd.Should().BeNull();
        (await signIn.SignInAsync(stored, [AuthenticationMethodConstants.OneTimePassword])).IsSuccess.Should().BeTrue("their phone sign-in still works");
    }

    [Fact]
    public async Task Renew_ShouldPassALockout_SinceItGuardsNewCredentialAttemptsOnly()
    {
        await using var host = CreateHost(o => o.Lockout.MaxFailedAttempts = 2);
        await using var scope = host.Scope();
        var signIn = scope.ServiceProvider.GetRequiredService<SignInService>();
        var user = new IdentityUserEntity { UserName = "rita", Email = "rita@example.test" };
        await scope.ServiceProvider.GetRequiredService<UserPasswordService>().CreateWithPasswordAsync(user, Password);

        (await signIn.PasswordSignInAsync("rita", "wrong")).Status.Should().Be(SignInStatus.Failed);
        (await signIn.PasswordSignInAsync("rita", "wrong")).Status.Should().Be(SignInStatus.LockedOut);

        (await signIn.RenewAsync(await host.ReloadAsync(user.Id))).IsSuccess.Should().BeTrue("someone else's wrong guesses must not end the person's sessions");
        (await signIn.PasswordSignInAsync("rita", Password)).Status.Should().Be(SignInStatus.LockedOut, "a new password attempt still waits for the window");
    }

    [Fact]
    public async Task NotAllowed_ShouldNameTheUnmetPrecondition_AndLetAPhoneOnlyPersonMeetTheEmailOne()
    {
        await using var host = CreateHost(o =>
        {
            o.SignIn.IsConfirmedEmailRequired = true;
            o.SignIn.IsConfirmedPhoneNumberRequired = false;
        });
        await using var scope = host.Scope();
        var signIn = scope.ServiceProvider.GetRequiredService<SignInService>();
        var emailUser = new IdentityUserEntity { UserName = "sara", Email = "sara@example.test" };
        await scope.ServiceProvider.GetRequiredService<UserPasswordService>().CreateWithPasswordAsync(emailUser, Password);
        var phoneUser = new IdentityUserEntity { UserName = "+998907654321", PhoneNumber = "+998907654321", IsPhoneNumberConfirmed = true };
        await scope.ServiceProvider.GetRequiredService<UserAccountService>().CreateAsync(phoneUser);

        (await signIn.PasswordSignInAsync("sara", Password)).UnmetPrecondition.Should().Be(SignInReasonConstants.UnconfirmedEmail);
        var byPhone = await signIn.SignInAsync(phoneUser, [AuthenticationMethodConstants.OneTimePassword], SignInMethodConstants.PhoneCode);
        byPhone.IsSuccess.Should().BeTrue("a phone sign-in's person has no email to confirm; the phone proves them");
        (await signIn.RenewAsync(phoneUser)).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task NotAllowed_ShouldNameAnUnconfirmedPhone()
    {
        await using var host = CreateHost(o => o.SignIn.IsConfirmedPhoneNumberRequired = true);
        await using var scope = host.Scope();
        var user = new IdentityUserEntity { UserName = "tom", Email = "tom@example.test", PhoneNumber = "+998901112233" };
        await scope.ServiceProvider.GetRequiredService<UserPasswordService>().CreateWithPasswordAsync(user, Password);

        var result = await scope.ServiceProvider.GetRequiredService<SignInService>().PasswordSignInAsync("tom", Password);

        result.Status.Should().Be(SignInStatus.NotAllowed);
        result.UnmetPrecondition.Should().Be(SignInReasonConstants.UnconfirmedPhone);
    }

    [Fact]
    public async Task Create_ShouldRefuseAMalformedEmailAndAnOverlongUserName_BeforeAnyWrite()
    {
        await using var host = CreateHost();
        await using var scope = host.Scope();
        var accounts = scope.ServiceProvider.GetRequiredService<UserAccountService>();

        (await accounts.CreateAsync(new IdentityUserEntity { UserName = "spaced", Email = "a b@c.com" })).Errors
            .Should().ContainSingle(e => e.Code == IdentityErrorCodeConstants.InvalidEmail);
        (await accounts.CreateAsync(new IdentityUserEntity { UserName = "named", Email = "Name <named@example.test>" })).Errors
            .Should().ContainSingle(e => e.Code == IdentityErrorCodeConstants.InvalidEmail);
        (await accounts.CreateAsync(new IdentityUserEntity { UserName = new string('u', 257), Email = "long@example.test" })).Errors
            .Should().ContainSingle(e => e.Code == IdentityErrorCodeConstants.InvalidUserName);
        (await accounts.CreateAsync(new IdentityUserEntity { UserName = "fine", Email = "fine@example.test" })).IsSuccess.Should().BeTrue();
        IdentityResultExtensions.FieldOf(IdentityErrorCodeConstants.InvalidEmail).Should().Be("email");
        (await accounts.FindByNameAsync("spaced")).Should().BeNull("nothing persisted");
    }

    [Fact]
    public async Task TwoFactor_ShouldGateSignInBehindATicketAndAnAuthenticatorOrRecoveryCode()
    {
        await using var host = CreateHost();
        await using var scope = host.Scope();
        var services = scope.ServiceProvider;
        var passwords = services.GetRequiredService<UserPasswordService>();
        var twoFactor = services.GetRequiredService<UserTwoFactorService>();
        var signIn = services.GetRequiredService<SignInService>();
        var totp = services.GetRequiredService<ITotpService>();
        var user = new IdentityUserEntity { UserName = "rita", Email = "rita@example.test" };
        await passwords.CreateWithPasswordAsync(user, Password);

        (await twoFactor.EnableAsync(user, "000000")).Errors.Should().ContainSingle(e => e.Code == IdentityErrorCodeConstants.AuthenticatorNotConfigured);
        var key = await twoFactor.ResetAuthenticatorKeyAsync(user);
        (await twoFactor.GetAuthenticatorUriAsync(user, key))!.ToString().Should().StartWith("otpauth://totp/").And.Contain("Tests");
        (await twoFactor.EnableAsync(user, TotpCodes.At(Base32Encoding.ToBytes(key), 0))).IsSuccess.Should().BeTrue();
        var recovery = await twoFactor.GenerateRecoveryCodesAsync(user);
        recovery.Should().HaveCount(10).And.OnlyContain(code => code.Length == 11 && code[5] == '-');

        var first = await signIn.PasswordSignInAsync("rita", Password);
        first.Status.Should().Be(SignInStatus.RequiresTwoFactor);
        first.Principal.Should().BeNull();
        first.TwoFactorTicket.Should().NotBeNullOrEmpty();

        (await signIn.TwoFactorSignInAsync(user.Id, "forged-ticket", totp.ComputeCode(Base32Encoding.ToBytes(key)))).Status.Should().Be(SignInStatus.Failed);
        (await signIn.TwoFactorSignInAsync(user.Id, first.TwoFactorTicket!, "000000")).Status.Should().Be(SignInStatus.Failed);
        (await signIn.TwoFactorSignInAsync(user.Id, first.TwoFactorTicket!, TotpCodes.At(Base32Encoding.ToBytes(key), 1))).IsSuccess.Should().BeTrue();

        var second = await signIn.PasswordSignInAsync("rita", Password);
        (await signIn.RecoveryCodeSignInAsync(user.Id, second.TwoFactorTicket!, recovery[0].ToLowerInvariant())).IsSuccess.Should().BeTrue();
        (await signIn.RecoveryCodeSignInAsync(user.Id, second.TwoFactorTicket!, recovery[0])).Status.Should().Be(SignInStatus.Failed);
        (await twoFactor.CountRecoveryCodesAsync(user)).Should().Be(9);

        host.Time.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1));
        (await signIn.RecoveryCodeSignInAsync(user.Id, second.TwoFactorTicket!, recovery[1])).Status.Should().Be(SignInStatus.Failed);
    }

    [Fact]
    public async Task ExternalAccounts_ShouldLinkFindAndUnlinkAProviderAccount()
    {
        await using var host = CreateHost();
        var user = await host.CreateUserAsync("sam");
        var other = await host.CreateUserAsync("tess");
        await using var scope = host.Scope();
        var externalAccounts = scope.ServiceProvider.GetRequiredService<ExternalAccountService>();
        var signIn = scope.ServiceProvider.GetRequiredService<SignInService>();

        (await externalAccounts.LinkAsync(user, "Google", "google-sub-1", "Google")).IsSuccess.Should().BeTrue();
        (await externalAccounts.LinkAsync(other, "Google", "google-sub-1")).Errors.Should().ContainSingle(e => e.Code == IdentityErrorCodeConstants.ExternalAccountAlreadyLinked);

        var found = await externalAccounts.FindByExternalAccountAsync("Google", "google-sub-1");
        found!.Id.Should().Be(user.Id);
        (await signIn.SignInAsync(found)).IsSuccess.Should().BeTrue();

        (await externalAccounts.UnlinkAsync(found, "Google", "google-sub-1")).IsSuccess.Should().BeTrue();
        (await externalAccounts.FindByExternalAccountAsync("Google", "google-sub-1")).Should().BeNull();
    }

    [Fact]
    public async Task ErasingAUser_ShouldRemoveItsRelationRows()
    {
        await using var host = CreateHost();
        var user = await host.CreateUserAsync("uma");
        await using var scope = host.Scope();
        var services = scope.ServiceProvider;
        var accounts = services.GetRequiredService<UserAccountService>();
        await services.GetRequiredService<RoleService>().CreateAsync(new IdentityRoleEntity { Name = "Viewer" });
        var tracked = (await accounts.FindByIdAsync(user.Id))!;
        await services.GetRequiredService<UserRoleService>().AddToRoleAsync(tracked, "Viewer");
        await services.GetRequiredService<UserClaimService>().AddClaimsAsync(tracked, [new Claim("a", "b")]);
        await services.GetRequiredService<ExternalAccountService>().LinkAsync(tracked, "GitHub", "gh-1");
        await services.GetRequiredService<UserTwoFactorService>().ResetAuthenticatorKeyAsync(tracked);

        await services.GetRequiredService<UserPersonalDataService>().DeleteAsync(tracked);

        var context = services.GetRequiredService<IdentityDbContext>();
        context.Set<IdentityUserRoleEntity>().Should().BeEmpty();
        context.Set<IdentityUserClaimEntity>().Should().BeEmpty();
        context.Set<IdentityExternalAccountEntity>().Should().BeEmpty();
        context.Set<IdentityUserTokenEntity>().Should().BeEmpty();
    }
}
