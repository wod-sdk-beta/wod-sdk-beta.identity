using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Telegram.Bot;
using WoD.Sdk.Beta.Be.Data.EntityFrameworkCore.Transactions;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Core.Invitations;
using WoD.Sdk.Beta.Be.Identity.Core.Organizations;
using WoD.Sdk.Beta.Be.Identity.Core.PhoneSignIn;
using WoD.Sdk.Beta.Be.Identity.Core.Phones;
using WoD.Sdk.Beta.Be.Identity.Core.SignIn;
using WoD.Sdk.Beta.Be.Identity.Otp;
using WoD.Sdk.Beta.Be.Identity.Tests.PhoneSignIn;

namespace WoD.Sdk.Beta.Be.Identity.Tests.Accounts;

/// <summary>
/// A sign-up redeemed through an invitation is one library data unit (ID1-12): joined to a host's outer unit it is a savepoint,
/// so a refused redemption undoes the step and keeps the outer writes, and a lost phone sign-up race inside it still reads its winner.
/// </summary>
public sealed class InvitationRedemptionUnitTests
{
    private const string Phone = "+998901234567";

    [Fact]
    public async Task RedeemWithAsync_ShouldRollBackTheStep_WhenItsRedemptionFailsInsideAnOuterUnit()
    {
        await using var host = CreateHost();
        var invitation = await InvitationForAsync(host, phone: null, email: "ann@example.test");
        var late = new IdentityUserEntity { UserName = "late", Email = "late@example.test" };
        (IdentityResult Step, IdentityResult? Redemption) outcome;
        await using (var scope = host.Scope())
        {
            var context = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            var invitations = scope.ServiceProvider.GetRequiredService<InvitationService>();
            var accounts = scope.ServiceProvider.GetRequiredService<UserAccountService>();

            outcome = await context.InTransactionAsync(async token =>
                await invitations.RedeemWithAsync(invitation, step => accounts.CreateAsync(late, step), result => result.IsSuccess ? late : null, token));
        }

        outcome.Step.IsSuccess.Should().BeTrue("the step itself succeeded");
        outcome.Redemption!.Errors[0].Code.Should().Be(IdentityErrorCodeConstants.InvitationIdentifierMismatch, "the invitation names another email");
        await using var check = host.Scope();
        (await check.ServiceProvider.GetRequiredService<IdentityDbContext>().Users.AnyAsync(user => user.UserName == "late"))
            .Should().BeFalse("a refused redemption undoes the step even when an outer unit commits");
    }

    [Fact]
    public async Task RedeemWithAsync_ShouldKeepTheOuterWrites_WhenItsRedemptionFails()
    {
        await using var host = CreateHost();
        var invitation = await InvitationForAsync(host, phone: null, email: "ann@example.test");
        var outer = new IdentityUserEntity { UserName = "outer", Email = "outer@example.test" };
        var late = new IdentityUserEntity { UserName = "late", Email = "late@example.test" };
        (IdentityResult Step, IdentityResult? Redemption) outcome;
        await using (var scope = host.Scope())
        {
            var context = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            var invitations = scope.ServiceProvider.GetRequiredService<InvitationService>();
            var accounts = scope.ServiceProvider.GetRequiredService<UserAccountService>();

            outcome = await context.InTransactionAsync(async token =>
            {
                (await accounts.CreateAsync(outer, token)).IsSuccess.Should().BeTrue();
                return await invitations.RedeemWithAsync(invitation, step => accounts.CreateAsync(late, step), result => result.IsSuccess ? late : null, token);
            });
        }

        outcome.Redemption!.IsSuccess.Should().BeFalse();
        await using var check = host.Scope();
        var db = check.ServiceProvider.GetRequiredService<IdentityDbContext>();
        (await db.Users.AnyAsync(user => user.UserName == "outer")).Should().BeTrue("the outer unit's own row commits");
        (await db.Set<IdentityInvitationEntity>().SingleAsync(row => row.Id == invitation.Id)).AcceptedAt.Should().BeNull("a refused redemption spends nothing");
    }

    [Fact]
    public async Task RedeemWithAsync_ShouldKeepTheStepsWrites_WhenTheStepSignsNobodyUp()
    {
        await using var host = CreateHost();
        var invitation = await InvitationForAsync(host, Phone, email: null);
        await using var scope = host.Scope();
        var invitations = scope.ServiceProvider.GetRequiredService<InvitationService>();
        var signIn = scope.ServiceProvider.GetRequiredService<UserPhoneSignInService>();
        var code = (await scope.ServiceProvider.GetRequiredService<IOtpService>().CreateAsync(Phone, UserPhoneSignInService.CodeScope)).Code!;
        var wrong = new string(code[0] == '0' ? '1' : '0', code.Length);

        var (step, redemption) = await invitations.RedeemWithAsync(
            invitation,
            token => signIn.VerifyAsync(Phone, wrong, isSignUpAllowed: true, token),
            result => result.User);

        step.Status.Should().Be(PhoneSignInStatus.InvalidCode);
        redemption.Should().BeNull("nobody signed in, so nothing was redeemed");
        await using var check = host.Scope();
        var db = check.ServiceProvider.GetRequiredService<IdentityDbContext>();
        (await db.Set<IdentityOtpCodeEntity>().SingleAsync()).Attempts.Should().Be(1, "the step's own write, a wrong code counted, is kept: a step that signed nobody up is not a failed redemption");
        (await db.Set<IdentityInvitationEntity>().SingleAsync(row => row.Id == invitation.Id)).AcceptedAt.Should().BeNull();
    }

    [Fact]
    public Task PhoneVerify_ShouldSignInAsTheWinner_WhenALostRaceCameWithAnInvitation()
        => VerifyAsTheWinnerAsync(isAutoSavepointsEnabled: true);

    [Fact]
    public Task PhoneVerify_ShouldSignInAsTheWinner_WhenAHostDisabledAutoSavepoints()
        => VerifyAsTheWinnerAsync(isAutoSavepointsEnabled: false);

    /// <summary>A first phone sign-up that loses the race to another sign-up of the number, inside the redemption's unit, reads its winner.</summary>
    private static async Task VerifyAsTheWinnerAsync(bool isAutoSavepointsEnabled)
    {
        var winnerId = Guid.Empty;
        var race = new PhoneAndOtpHardeningTests.Race(PhoneAndOtpHardeningTests.RaceAt.ConfirmedPhoneLookup, async services =>
        {
            var winner = new IdentityUserEntity { UserName = "winner", PhoneNumber = Phone, IsPhoneNumberConfirmed = true };
            (await services.GetRequiredService<UserAccountService>().CreateAsync(winner)).IsSuccess.Should().BeTrue();
            winnerId = winner.Id;
        });
        await using var host = CreateHost(race);
        var invitation = await InvitationForAsync(host, Phone, email: null);
        await using var scope = host.Scope();
        // Without EF's own savepoint per save, only the repository's savepoint keeps the transaction usable after the refused insert.
        scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Database.AutoSavepointsEnabled = isAutoSavepointsEnabled;
        var invitations = scope.ServiceProvider.GetRequiredService<InvitationService>();
        var signIn = scope.ServiceProvider.GetRequiredService<UserPhoneSignInService>();
        var code = (await scope.ServiceProvider.GetRequiredService<IOtpService>().CreateAsync(Phone, UserPhoneSignInService.CodeScope)).Code;

        var (verified, redemption) = await invitations.RedeemWithAsync(
            invitation,
            token => signIn.VerifyAsync(Phone, code, isSignUpAllowed: true, token),
            result => result.User);

        verified.Status.Should().Be(PhoneSignInStatus.Verified);
        verified.User!.Id.Should().Be(winnerId, "the loser's code was valid and the number has one confirmed holder");
        redemption!.IsSuccess.Should().BeTrue("the winner holds the number the invitation names");
        await using var check = host.Scope();
        var membership = await check.ServiceProvider.GetRequiredService<IdentityDbContext>().Set<IdentityMembershipEntity>()
            .SingleOrDefaultAsync(row => row.OrganizationId == invitation.OrganizationId && row.UserId == winnerId);
        membership.Should().NotBeNull("the winner joined the organization");
        membership!.Role.Should().Be("editor");
    }

    private static AccountsHost CreateHost(PhoneAndOtpHardeningTests.Race? race = null) => AccountsHost.Create(
        identity => identity
            .AddSignIn()
            .AddOrganizations(o => o.Roles["editor"] = ["content:edit"])
            .AddInvitations(o => o.LinkTemplate = "https://id.example.test/sign-up?invitation={token}")
            .AddPhoneSignIn(
                telegram =>
                {
                    telegram.IsEnabled = true;
                    telegram.BotToken = "123456:TEST-token";
                    telegram.BotUserName = "Ocharo_Bot";
                    telegram.WebhookSecret = "hook-secret";
                },
                phones => phones.AllowedCountries = ["UZ"]),
        services: services =>
        {
            services.AddOtpService(o => o.HashKey = "MDEyMzQ1Njc4OWFiY2RlZjAxMjM0NTY3ODlhYmNkZWY=");
            services.RemoveAll<ITelegramBotClient>();
            services.AddSingleton<ITelegramBotClient>(new FakeTelegramBotClient());
            if (race is not null)
                PhoneAndOtpHardeningTests.UseRacingRepository(services, race);
        });

    /// <summary>A pending invitation of a new organization, naming <paramref name="phone"/> or <paramref name="email"/>.</summary>
    internal static async Task<IdentityInvitationEntity> InvitationForAsync(AccountsHost host, string? phone, string? email)
    {
        var owner = await host.CreateUserAsync("owner");
        await using var scope = host.Scope();
        var organization = new IdentityOrganizationEntity { Name = "Ocharo", Slug = "ocharo" };
        (await scope.ServiceProvider.GetRequiredService<OrganizationService>().CreateAsync(organization, owner)).IsSuccess.Should().BeTrue();
        var invitations = scope.ServiceProvider.GetRequiredService<InvitationService>();
        var created = await invitations.CreateAsync(organization, owner, "editor", phone, email);
        created.IsSuccess.Should().BeTrue();
        return (await invitations.FindAsync(created.Token))!.Invitation;
    }
}
