using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using OtpNet;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Core.Passwords;
using WoD.Sdk.Beta.Be.Identity.Core.Sessions;
using WoD.Sdk.Beta.Be.Identity.Core.Tokens;
using WoD.Sdk.Beta.Be.Identity.Core.TwoFactor;

namespace WoD.Sdk.Beta.Be.Identity.Tests.Accounts;

/// <summary>The second factor's guards: a pending key until a code from it verifies, a time step and a recovery code each spent once.</summary>
public sealed class TwoFactorHardeningTests
{
    private const string Password = "correct-horse-battery";

    private static AccountsHost CreateHost() => AccountsHost.Create(
        identity => identity
            .AddArgon2Passwords()
            .AddUserTokens(o => o.SigningKey = AccountsHost.SigningKey)
            .AddSessions()
            .AddTwoFactor(o => o.Issuer = "Tests"));

    private static async Task<(UserTwoFactorService TwoFactor, IdentityUserEntity User, byte[] Key)> EnabledAsync(IServiceProvider services)
    {
        var twoFactor = services.GetRequiredService<UserTwoFactorService>();
        var user = new IdentityUserEntity { UserName = $"u{Guid.NewGuid():N}", Email = $"{Guid.NewGuid():N}@example.test" };
        await services.GetRequiredService<UserPasswordService>().CreateWithPasswordAsync(user, Password);
        var key = Base32Encoding.ToBytes(await twoFactor.ResetAuthenticatorKeyAsync(user));
        (await twoFactor.EnableAsync(user, TotpCodes.At(key, 0))).IsSuccess.Should().BeTrue();
        return (twoFactor, user, key);
    }

    [Fact]
    public async Task EnableAsync_ShouldRefuseAPendingKey_OnceItsLifetimeHasPassed()
    {
        await using var host = CreateHost();
        await using var scope = host.Scope();
        var twoFactor = scope.ServiceProvider.GetRequiredService<UserTwoFactorService>();
        var user = new IdentityUserEntity { UserName = $"u{Guid.NewGuid():N}", Email = $"{Guid.NewGuid():N}@example.test" };
        await scope.ServiceProvider.GetRequiredService<UserPasswordService>().CreateWithPasswordAsync(user, Password);
        var key = Base32Encoding.ToBytes(await twoFactor.ResetAuthenticatorKeyAsync(user));

        host.Time.Advance(UserTwoFactorService.PendingKeyLifetime + TimeSpan.FromSeconds(1));

        var late = await twoFactor.EnableAsync(user, TotpCodes.At(key, 0));
        late.Errors.Should().ContainSingle(error => error.Code == IdentityErrorCodeConstants.AuthenticatorNotConfigured, "a pending key past its lifetime is gone");
        user.IsTwoFactorEnabled.Should().BeFalse();

        // A fresh key set up in time still enables.
        var fresh = Base32Encoding.ToBytes(await twoFactor.ResetAuthenticatorKeyAsync(user));
        host.Time.Advance(UserTwoFactorService.PendingKeyLifetime - TimeSpan.FromSeconds(1));
        (await twoFactor.EnableAsync(user, TotpCodes.At(fresh, 0))).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task ResetAuthenticatorKey_ShouldKeepTheLiveKeyWorking_UntilACodeFromTheNewKeyVerifies()
    {
        await using var host = CreateHost();
        await using var scope = host.Scope();
        var (twoFactor, user, liveKey) = await EnabledAsync(scope.ServiceProvider);

        var pending = Base32Encoding.ToBytes(await twoFactor.ResetAuthenticatorKeyAsync(user));

        (await twoFactor.GetAuthenticatorKeyAsync(user)).Should().Be(Base32Encoding.ToString(liveKey), "a staged key is not the live key");
        (await twoFactor.VerifyAuthenticatorCodeAsync(user, TotpCodes.At(liveKey, 1))).Should().BeTrue("the owner's authenticator still works");
        (await twoFactor.EnableAsync(user, TotpCodes.At(liveKey, 0))).IsSuccess.Should().BeFalse("only a code from the pending key promotes it");
        (await twoFactor.EnableAsync(user, TotpCodes.At(pending, 0))).IsSuccess.Should().BeTrue();
        (await twoFactor.GetAuthenticatorKeyAsync(user)).Should().Be(Base32Encoding.ToString(pending));
    }

    [Fact]
    public async Task VerifyAuthenticatorCode_ShouldRefuseAStepItAlreadyAccepted()
    {
        await using var host = CreateHost();
        await using var scope = host.Scope();
        var (twoFactor, user, key) = await EnabledAsync(scope.ServiceProvider);
        var code = TotpCodes.At(key, 1);

        (await twoFactor.VerifyAuthenticatorCodeAsync(user, code)).Should().BeTrue();
        (await twoFactor.VerifyAuthenticatorCodeAsync(user, code)).Should().BeFalse("RFC 6238 section 5.2: a code is good once");
        (await twoFactor.VerifyAuthenticatorCodeAsync(user, TotpCodes.Earlier(key))).Should().BeFalse("an earlier step never comes back");
    }

    [Fact]
    public async Task RedeemRecoveryCode_ShouldSpendOnceUnderParallelRequests()
    {
        await using var host = CreateHost();
        await using var first = host.Scope();
        var (twoFactor, user, _) = await EnabledAsync(first.ServiceProvider);
        var codes = await twoFactor.GenerateRecoveryCodesAsync(user);

        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(async _ =>
        {
            await using var scope = host.Scope();
            var service = scope.ServiceProvider.GetRequiredService<UserTwoFactorService>();
            var copy = await scope.ServiceProvider.GetRequiredService<UserAccountService>().FindByIdAsync(user.Id);
            return (await service.RedeemRecoveryCodeAsync(copy!, codes[0])).IsSuccess;
        }));

        results.Count(spent => spent).Should().Be(1, "two parallel sign-ins with one recovery code never both pass");
        await using var fresh = host.Scope();
        (await fresh.ServiceProvider.GetRequiredService<UserTwoFactorService>().CountRecoveryCodesAsync(user)).Should().Be(codes.Count - 1);
    }
}
