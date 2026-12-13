using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Core.AccessChanges;
using WoD.Sdk.Beta.Be.Identity.Core.ExternalAccounts;
using WoD.Sdk.Beta.Be.Identity.Core.Organizations;
using WoD.Sdk.Beta.Be.Identity.Core.Passwords;
using WoD.Sdk.Beta.Be.Identity.Core.PersonalData;
using WoD.Sdk.Beta.Be.Identity.Core.RefreshTokens;
using WoD.Sdk.Beta.Be.Identity.Core.Sessions;
using WoD.Sdk.Beta.Be.Identity.Core.SignIn;
using WoD.Sdk.Beta.Be.Identity.Core.Signals;

namespace WoD.Sdk.Beta.Be.Identity.Tests.Accounts;

/// <summary>
/// Deleting an account is one pipeline, <c>UserPersonalDataService.DeleteAsync</c>: it keeps the row with <c>deleted_at</c> set and
/// scrubs it in place, so the account is never found again by a lookup, a sign-in or a token, and its user name and email become
/// free for a new account. A row soft-deleted before that pipeline (an older release) is scrubbed by the next run.
/// </summary>
public sealed class SoftDeleteTests
{
    private const string Password = "correct horse battery";

    private static AccountsHost CreateHost() => AccountsHost.Create(
        identity => identity
            .AddArgon2Passwords()
            .AddExternalAccounts()
            .AddRefreshTokens(o => o.Lifetime = TimeSpan.FromDays(7))
            .AddPersonalData()
            .AddSignIn(),
        options => options.User.IsUniqueEmailRequired = true);

    [Fact]
    public async Task ErasingAUser_ShouldKeepAScrubbedRow_AndHideItFromLookupsAndSignIn()
    {
        await using var host = CreateHost();
        var user = await CreateWithPasswordAsync(host, "dana");
        var deletedAt = host.Time.GetUtcNow();
        await using (var scope = host.Scope())
        {
            var accounts = scope.ServiceProvider.GetRequiredService<UserAccountService>();
            await scope.ServiceProvider.GetRequiredService<ExternalAccountService>().LinkAsync((await accounts.FindByIdAsync(user.Id))!, "GitHub", "gh-dana");

            await scope.ServiceProvider.GetRequiredService<UserPersonalDataService>().DeleteAsync((await accounts.FindByIdAsync(user.Id))!);

            (await accounts.FindByIdAsync(user.Id)).Should().BeNull("the erased user leaves the scope that erased it");
        }

        host.Time.Advance(TimeSpan.FromMinutes(1));
        await using var next = host.Scope();
        var services = next.ServiceProvider;
        var lookups = services.GetRequiredService<UserAccountService>();
        (await lookups.FindByIdAsync(user.Id)).Should().BeNull();
        (await lookups.FindByNameAsync("DANA")).Should().BeNull();
        (await lookups.FindByEmailAsync("dana@example.test")).Should().BeNull();
        (await services.GetRequiredService<ExternalAccountService>().FindByExternalAccountAsync("GitHub", "gh-dana")).Should().BeNull();
        var signIn = services.GetRequiredService<SignInService>();
        (await signIn.PasswordSignInAsync("dana", Password)).Status.Should().Be(SignInStatus.Failed);
        (await signIn.PasswordSignInAsync("dana@example.test", Password)).Status.Should().Be(SignInStatus.Failed);

        var row = await services.GetRequiredService<IdentityDbContext>().Users.IgnoreQueryFilters().AsNoTracking().SingleAsync(u => u.Id == user.Id);
        row.DeletedAt.Should().Be(deletedAt);
        row.UserName.Should().BeNull("the one deletion path scrubs the row, it does not keep the name");
        row.Email.Should().BeNull();
        (await services.GetRequiredService<IdentityDbContext>().Set<IdentityExternalAccountEntity>().CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task RefreshTokens_ShouldNotRedeem_ForADeletedUser()
    {
        await using var host = CreateHost();
        var user = await CreateWithPasswordAsync(host, "erin");
        string token;
        await using (var scope = host.Scope())
            token = (await scope.ServiceProvider.GetRequiredService<RefreshTokenService>().IssueAsync(user)).Token;

        // The row deleted under the token: the refresh tokens a delete removes are still in place here.
        await using (var scope = host.Scope())
        {
            await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Users
                .Where(u => u.Id == user.Id)
                .ExecuteUpdateAsync(setters => setters.SetProperty(u => u.DeletedAt, host.Time.GetUtcNow()));
        }

        await using var next = host.Scope();
        var redeemed = await next.ServiceProvider.GetRequiredService<RefreshTokenService>().RedeemAsync(token);

        redeemed.Status.Should().Be(RefreshTokenStatus.Invalid);
        redeemed.User.Should().BeNull();
    }

    [Fact]
    public async Task ADeletedUsersNameAndEmail_ShouldBeFreeForANewAccount()
    {
        await using var host = CreateHost();
        var first = await CreateWithPasswordAsync(host, "farah");
        await using (var scope = host.Scope())
        {
            var accounts = scope.ServiceProvider.GetRequiredService<UserAccountService>();
            await scope.ServiceProvider.GetRequiredService<UserPersonalDataService>().DeleteAsync((await accounts.FindByIdAsync(first.Id))!);
        }

        var second = await CreateWithPasswordAsync(host, "FARAH", "Farah@Example.Test");

        await using var next = host.Scope();
        var lookups = next.ServiceProvider.GetRequiredService<UserAccountService>();
        (await lookups.FindByNameAsync("farah"))!.Id.Should().Be(second.Id);
        (await lookups.FindByEmailAsync("farah@example.test"))!.Id.Should().Be(second.Id);
        (await next.ServiceProvider.GetRequiredService<SignInService>().PasswordSignInAsync("farah", Password)).UserId.Should().Be(second.Id.ToString());
        (await next.ServiceProvider.GetRequiredService<IdentityDbContext>().Users.IgnoreQueryFilters().CountAsync(u => u.NormalizedUserName == "FARAH")).Should().Be(1, "the erased row gave its name up");
        (await next.ServiceProvider.GetRequiredService<IdentityDbContext>().Users.IgnoreQueryFilters().CountAsync()).Should().Be(2, "the erased row stays, scrubbed");
    }

    [Fact]
    public async Task ErasingAnAccount_ShouldScrubThePersonalColumns_AndKeepTheRow()
    {
        await using var host = CreateHost();
        var user = await CreateWithPasswordAsync(host, "gulya");
        var erasedAt = host.Time.GetUtcNow();
        await using (var scope = host.Scope())
        {
            await scope.ServiceProvider.GetRequiredService<RefreshTokenService>().IssueAsync(user);
            var accounts = scope.ServiceProvider.GetRequiredService<UserAccountService>();
            await scope.ServiceProvider.GetRequiredService<UserPersonalDataService>().DeleteAsync((await accounts.FindByIdAsync(user.Id))!);

            (await accounts.FindByIdAsync(user.Id)).Should().BeNull("the erased user leaves the scope that erased it");
        }

        await using var next = host.Scope();
        var context = next.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var row = await context.Users.IgnoreQueryFilters().AsNoTracking().SingleAsync(u => u.Id == user.Id);
        row.Should().BeEquivalentTo(new
        {
            UserName = (string?)null,
            NormalizedUserName = (string?)null,
            Email = (string?)null,
            NormalizedEmail = (string?)null,
            IsEmailConfirmed = false,
            PasswordHash = (string?)null,
            PhoneNumber = (string?)null,
            IsPhoneNumberConfirmed = false,
            IsTwoFactorEnabled = false,
            DeletedAt = (DateTimeOffset?)erasedAt,
        }, options => options.ExcludingMissingMembers());
        row.SecurityStamp.Should().NotBe(user.SecurityStamp);
        (await context.Set<IdentityRefreshTokenEntity>().CountAsync()).Should().Be(0);
        (await next.ServiceProvider.GetRequiredService<SignInService>().PasswordSignInAsync("gulya", Password)).Status.Should().Be(SignInStatus.Failed);
    }

    [Fact]
    public async Task ErasingARowSoftDeletedBefore_ShouldScrubIt_AndKeepItsDeletionTime()
    {
        await using var host = CreateHost();
        var user = await CreateWithPasswordAsync(host, "hamid");
        var deletedAt = host.Time.GetUtcNow();
        IdentityUserEntity deleted;
        await using (var scope = host.Scope())
        {
            deleted = (await scope.ServiceProvider.GetRequiredService<UserAccountService>().FindByIdAsync(user.Id))!;

            // What the removed soft delete left in a database: the deletion time set, every personal column still in place.
            await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Users
                .Where(u => u.Id == user.Id)
                .ExecuteUpdateAsync(setters => setters.SetProperty(u => u.DeletedAt, deletedAt));
        }

        host.Time.Advance(TimeSpan.FromDays(30));
        await using (var scope = host.Scope())
        {
            var personalData = scope.ServiceProvider.GetRequiredService<UserPersonalDataService>();
            await personalData.DeleteAsync(deleted);
            await personalData.DeleteAsync(deleted);
        }

        await using var next = host.Scope();
        var row = await next.ServiceProvider.GetRequiredService<IdentityDbContext>().Users.IgnoreQueryFilters().AsNoTracking().SingleAsync(u => u.Id == user.Id);
        row.UserName.Should().BeNull();
        row.Email.Should().BeNull();
        row.DeletedAt.Should().Be(deletedAt, "erasure keeps the time the account was deleted");
        row.UpdatedAt.Should().Be(host.Time.GetUtcNow());
    }

    [Fact]
    public async Task Erasure_ShouldRemovePasskeysAndMemberships_AndTellTheAccessChange()
    {
        var log = new AccessLog();
        await using var host = AccountsHost.Create(
            identity => identity
                .AddSessions()
                .AddOrganizations(o => o.Roles[OrganizationRoleConstants.Editor] = ["content:edit"])
                .AddPersonalData(),
            services: services => services.AddScoped<IAccessChangeHandler>(_ => log));
        var person = await host.CreateUserAsync("ilhom");
        var bystander = await host.CreateUserAsync("jahon");
        var first = await CreateOrganizationAsync(host, person, "first");
        var second = await CreateOrganizationAsync(host, person, "second");
        var shared = await CreateOrganizationAsync(host, bystander, "shared");
        await AddPasskeyAsync(host, person.Id, 1);
        await AddPasskeyAsync(host, person.Id, 2);
        await AddPasskeyAsync(host, bystander.Id, 3);
        log.Changes.Clear();

        await using (var scope = host.Scope())
            await scope.ServiceProvider.GetRequiredService<UserPersonalDataService>().DeleteAsync(await host.ReloadAsync(person.Id));

        await using var next = host.Scope();
        var context = next.ServiceProvider.GetRequiredService<IdentityDbContext>();
        (await context.Set<IdentityPasskeyEntity>().CountAsync(row => row.UserId == person.Id)).Should().Be(0, "the erasure removes the passkeys");
        (await context.Set<IdentityMembershipEntity>().CountAsync(row => row.UserId == person.Id)).Should().Be(0, "the erasure removes the memberships");
        (await context.Set<IdentityPasskeyEntity>().CountAsync(row => row.UserId == bystander.Id)).Should().Be(1, "another account's passkey stays");
        (await context.Set<IdentityMembershipEntity>().CountAsync(row => row.UserId == bystander.Id && row.OrganizationId == shared)).Should().Be(1, "another account's membership stays");
        log.Changes.Select(change => change.OrganizationId).Should().BeEquivalentTo(new[] { first.ToString("D"), second.ToString("D") }, "one removal told per membership");
        log.Changes.Should().OnlyContain(change => change.Kind == AccessChangeKind.Removed && change.Subject == person.Id.ToString("D"));
    }

    private static async Task<IdentityUserEntity> CreateWithPasswordAsync(AccountsHost host, string userName, string? email = null)
    {
        await using var scope = host.Scope();
        var user = new IdentityUserEntity { UserName = userName, Email = email ?? $"{userName}@example.test" };
        var created = await scope.ServiceProvider.GetRequiredService<UserPasswordService>().CreateWithPasswordAsync(user, Password);
        created.IsSuccess.Should().BeTrue();
        return user;
    }

    private static async Task<Guid> CreateOrganizationAsync(AccountsHost host, IdentityUserEntity owner, string slug)
    {
        await using var scope = host.Scope();
        var organization = new IdentityOrganizationEntity { Name = slug, Slug = slug };
        (await scope.ServiceProvider.GetRequiredService<OrganizationService>().CreateAsync(organization, owner)).IsSuccess.Should().BeTrue();
        return organization.Id;
    }

    private static async Task AddPasskeyAsync(AccountsHost host, Guid userId, byte credential)
    {
        await using var scope = host.Scope();
        var context = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        context.Set<IdentityPasskeyEntity>().Add(new IdentityPasskeyEntity
        {
            Id = Guid.CreateVersion7(),
            UserId = userId,
            CredentialId = [credential],
            PublicKey = [credential],
            UserHandle = userId.ToByteArray(),
            Name = "MacBook",
            CreatedAt = host.Time.GetUtcNow(),
        });
        await context.SaveChangesAsync();
    }

    private sealed class AccessLog : IAccessChangeHandler
    {
        public List<AccessChangedEvent> Changes { get; } = [];

        public Task HandleAsync(AccessChangedEvent change, CancellationToken cancellationToken = default)
        {
            Changes.Add(change);
            return Task.CompletedTask;
        }
    }
}
