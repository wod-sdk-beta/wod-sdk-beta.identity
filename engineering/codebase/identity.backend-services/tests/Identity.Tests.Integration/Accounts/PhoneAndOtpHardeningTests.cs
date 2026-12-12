using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Core.Phones;
using WoD.Sdk.Beta.Be.Identity.Core.SignIn;
using WoD.Sdk.Beta.Be.Identity.Otp;

namespace WoD.Sdk.Beta.Be.Identity.Tests.Accounts;

/// <summary>
/// Two audit fixes that live in the database: one live account per confirmed phone number (ID1-06), and exactly one
/// pending code per subject and scope however many sends run at once (ID1-23).
/// </summary>
public sealed class PhoneAndOtpHardeningTests
{
    private const string Phone = "+998901234567";

    [Fact]
    public async Task ConfirmPhoneNumber_ShouldRefuseASecondHolder_AndLetOnlyOneOfTwoParallelConfirmationsWin()
    {
        await using var host = AccountsHost.Create(identity => identity.AddPhoneNumbers().AddSignIn());
        var first = await HolderAsync(host, "first");
        var second = await HolderAsync(host, "second");
        var third = await HolderAsync(host, "third");

        var results = await Task.WhenAll(ConfirmAsync(host, first.Id), ConfirmAsync(host, second.Id));

        results.Count(result => result.IsSuccess).Should().Be(1, "the unique index lets one account hold the number confirmed");
        results.Single(result => !result.IsSuccess).Errors.Should().ContainSingle(error => error.Code == IdentityErrorCodeConstants.DuplicatePhone);
        await using var scope = host.Scope();
        (await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Set<IdentityUserEntity>().CountAsync(user => user.IsPhoneNumberConfirmed && user.PhoneNumber == Phone)).Should().Be(1);

        // A later holder is refused by the check before the index: a number already confirmed elsewhere stays with its holder.
        (await ConfirmAsync(host, third.Id)).Errors.Should().ContainSingle(error => error.Code == IdentityErrorCodeConstants.DuplicatePhone);
    }

    [Fact]
    public async Task CreateAsync_ShouldAnswerDuplicatePhone_WhenANewAccountBringsANumberAnotherAccountHoldsConfirmed()
    {
        await using var host = AccountsHost.Create(identity => identity.AddPhoneNumbers().AddSignIn());
        await using var scope = host.Scope();
        var accounts = scope.ServiceProvider.GetRequiredService<UserAccountService>();
        (await accounts.CreateAsync(new IdentityUserEntity { UserName = "holder", PhoneNumber = Phone, IsPhoneNumberConfirmed = true })).IsSuccess.Should().BeTrue();

        // The first phone sign-up of a second person races the first: the unique index refuses it, and the answer is a result, not an exception.
        var result = await accounts.CreateAsync(new IdentityUserEntity { UserName = "latecomer", PhoneNumber = Phone, IsPhoneNumberConfirmed = true });

        result.Errors.Should().ContainSingle(error => error.Code == IdentityErrorCodeConstants.DuplicatePhone);
        (await accounts.FindByNameAsync("latecomer")).Should().BeNull("nothing of the refused account persists");
    }

    [Fact]
    public async Task ParallelSends_ShouldLeaveOnePendingCodeForTheSubject()
    {
        await using var host = AccountsHost.Create(identity => identity.AddPhoneNumbers().AddSignIn());

        await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            await using var scope = host.Scope();
            await scope.ServiceProvider.GetRequiredService<IOtpService>().CreateAsync("subject-1", "identity.test");
        }));

        await using var check = host.Scope();
        var now = host.Time.GetUtcNow();
        (await check.ServiceProvider.GetRequiredService<IdentityDbContext>().Set<IdentityOtpCodeEntity>()
            .CountAsync(code => code.Scope == "identity.test" && code.ConsumedAt == null && code.ExpiresAt > now))
            .Should().Be(1, "a send retires every older code under one lock, so two sends never leave two live codes");
    }

    /// <summary>A person holding <see cref="Phone"/> unconfirmed.</summary>
    private static async Task<IdentityUserEntity> HolderAsync(AccountsHost host, string userName)
    {
        var user = await host.CreateUserAsync(userName);
        await using var scope = host.Scope();
        var tracked = (await scope.ServiceProvider.GetRequiredService<UserAccountService>().FindByIdAsync(user.Id))!;
        (await scope.ServiceProvider.GetRequiredService<UserPhoneService>().SetPhoneNumberAsync(tracked, Phone)).IsSuccess.Should().BeTrue();
        return user;
    }

    /// <summary>Sends <paramref name="userId"/> a confirmation code and confirms the number with it, as the person would.</summary>
    private static async Task<IdentityResult> ConfirmAsync(AccountsHost host, Guid userId)
    {
        await using var scope = host.Scope();
        var tracked = (await scope.ServiceProvider.GetRequiredService<UserAccountService>().FindByIdAsync(userId))!;
        var phones = scope.ServiceProvider.GetRequiredService<UserPhoneService>();
        var code = await phones.CreateConfirmationCodeAsync(tracked);
        return await phones.ConfirmPhoneNumberAsync(tracked, code.Code!);
    }
}
