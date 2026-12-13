using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WoD.Sdk.Beta.Be.Data.EntityFrameworkCore.Transactions;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Core.Phones;

namespace WoD.Sdk.Beta.Be.Identity.Tests.Accounts;

/// <summary>
/// A user the person store's unique indexes refuse, inside a host's outer data unit (ID1-12): the refusal is one exception, and the
/// rows the outer unit tracks are not detached by it.
/// </summary>
public sealed class EfUserRepositoryUnitTests
{
    private const string Phone = "+998901234567";

    [Theory]
    [InlineData("phone")]
    [InlineData("user name")]
    public async Task SaveUniqueAsync_ShouldKeepTheOuterUnitsTrackedRows_WhenTheUserIsADuplicate(string index)
    {
        await using var host = AccountsHost.Create(_ => { });
        await using (var seed = host.Scope())
        {
            var holder = new IdentityUserEntity { UserName = "holder", PhoneNumber = Phone, IsPhoneNumberConfirmed = true };
            (await seed.ServiceProvider.GetRequiredService<UserAccountService>().CreateAsync(holder)).IsSuccess.Should().BeTrue();
        }

        await using var scope = host.Scope();
        var context = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var accounts = scope.ServiceProvider.GetRequiredService<UserAccountService>();
        var users = scope.ServiceProvider.GetRequiredService<IUserRepository>();
        var outer = new IdentityUserEntity { UserName = "outer", Email = "outer@example.test" };
        var duplicate = index == "phone"
            ? Candidate("other", Phone)
            : Candidate("holder", phoneNumber: null);
        Exception? refusal = null;
        EntityState outerState = EntityState.Detached, duplicateState = EntityState.Added;

        await context.InTransactionAsync(async token =>
        {
            (await accounts.CreateAsync(outer, token)).IsSuccess.Should().BeTrue();
            refusal = await Record.ExceptionAsync(() => users.CreateAsync(duplicate, token));
            outerState = context.Entry(outer).State;
            duplicateState = context.Entry(duplicate).State;
            outer.DisplayName = "Outer";
            await context.SaveChangesAsync(token);
        });

        if (index == "phone")
            refusal.Should().BeOfType<DuplicatePhoneException>();
        else
            refusal.Should().BeOfType<DuplicateUserNameException>();
        outerState.Should().Be(EntityState.Unchanged, "a refused user never detaches the rows the outer unit tracks");
        duplicateState.Should().Be(EntityState.Detached, "only the refused user leaves the tracker");
        await using var check = host.Scope();
        var db = check.ServiceProvider.GetRequiredService<IdentityDbContext>();
        (await db.Users.SingleAsync(user => user.UserName == "outer")).DisplayName.Should().Be("Outer", "the unit went on and committed its own work");
        (await db.Users.CountAsync()).Should().Be(2, "holder and outer; the refused user never landed");
    }

    [Fact]
    public async Task UpdateAsync_ShouldRefuseAPhoneAnotherAccountHolds_WithoutDetachingTheOuterUnitsRows()
    {
        await using var host = AccountsHost.Create(_ => { });
        await using (var seed = host.Scope())
        {
            var holder = new IdentityUserEntity { UserName = "holder", PhoneNumber = Phone, IsPhoneNumberConfirmed = true };
            (await seed.ServiceProvider.GetRequiredService<UserAccountService>().CreateAsync(holder)).IsSuccess.Should().BeTrue();
        }

        var other = await host.CreateUserAsync("other");
        await using var scope = host.Scope();
        var context = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var accounts = scope.ServiceProvider.GetRequiredService<UserAccountService>();
        var users = scope.ServiceProvider.GetRequiredService<IUserRepository>();
        var outer = new IdentityUserEntity { UserName = "outer", Email = "outer@example.test" };
        Exception? refusal = null;
        EntityState outerState = EntityState.Detached;

        await context.InTransactionAsync(async token =>
        {
            (await accounts.CreateAsync(outer, token)).IsSuccess.Should().BeTrue();
            var tracked = (await users.FindByIdAsync(other.Id, token))!;
            tracked.PhoneNumber = Phone;
            tracked.IsPhoneNumberConfirmed = true;
            refusal = await Record.ExceptionAsync(() => users.UpdateAsync(tracked, token));
            outerState = context.Entry(outer).State;
        });

        refusal.Should().BeOfType<DuplicatePhoneException>();
        outerState.Should().Be(EntityState.Unchanged);
        (await host.ReloadAsync(other.Id)).PhoneNumber.Should().BeNull("the refused update never landed");
    }

    private static IdentityUserEntity Candidate(string userName, string? phoneNumber) => new()
    {
        Id = Guid.CreateVersion7(),
        UserName = userName,
        NormalizedUserName = userName.ToUpperInvariant(),
        PhoneNumber = phoneNumber,
        IsPhoneNumberConfirmed = phoneNumber is not null,
        SecurityStamp = Guid.NewGuid().ToString("N"),
        ConcurrencyStamp = Guid.NewGuid().ToString("N"),
    };
}
