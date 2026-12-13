using System.Data.Common;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Telegram.Bot;
using WoD.Sdk.Beta.Be.Data.EntityFrameworkCore.Interceptors;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Core.AccessChanges;
using WoD.Sdk.Beta.Be.Identity.Core.Organizations;
using WoD.Sdk.Beta.Be.Identity.Core.PersonalData;
using WoD.Sdk.Beta.Be.Identity.Core.ProfilePictures;
using WoD.Sdk.Beta.Be.Identity.Core.Sessions;
using WoD.Sdk.Beta.Be.Identity.Core.Signals;
using WoD.Sdk.Beta.Be.Identity.Otp;
using WoD.Sdk.Beta.Be.Identity.Telegram;
using WoD.Sdk.Beta.Be.Identity.Tests.PhoneSignIn;

namespace WoD.Sdk.Beta.Be.Identity.Tests.Accounts;

/// <summary>
/// The one account deletion pipeline, <c>UserPersonalDataService.DeleteAsync</c>, over PostgreSQL: the product's handlers see the
/// account whole, a failing handler changes nothing and the next run finishes, the row deletes and the scrub are one transaction,
/// the sessions stay ended whatever becomes of the rest, and the access changes are told only after the commit. The built-in handlers
/// of the Telegram link and the profile picture run through it too, so their wiring and their effect are pinned.
/// </summary>
public sealed class AccountDeletionPipelineTests
{
    private static AccountsHost CreateHost(Probe probe, AccessLog log) => AccountsHost.Create(
        identity => identity
            .AddSessions()
            .AddOrganizations(o => o.Roles[OrganizationRoleConstants.Editor] = ["content:edit"])
            .AddPersonalData(),
        services: services =>
        {
            services.AddSingleton(probe);
            services.AddScoped<IAccountDeletionHandler, ProbeHandler>();
            services.AddScoped<IAccessChangeHandler>(_ => log);
            services.AddEfInterceptor<ScrubFailure>();
        });

    [Fact]
    public async Task Erasure_ShouldRunTheProductsHandlers_WhileTheAccountsRowsStillExist()
    {
        var probe = new Probe();
        await using var host = CreateHost(probe, new AccessLog());
        var person = await SeedAsync(host, "kamran");

        await EraseAsync(host, person.Id);

        probe.Calls.Should().ContainSingle().Which.Should().BeEquivalentTo(new { UserId = person.Id, Passkeys = 1, Memberships = 1, UserName = "kamran" },
            "a handler erases the product's data of an account that is still whole");
    }

    [Fact]
    public async Task Erasure_ShouldChangeNothing_WhenAHandlerFails_AndFinishOnTheNextRun()
    {
        var probe = new Probe { Fail = true };
        var log = new AccessLog();
        await using var host = CreateHost(probe, log);
        var person = await SeedAsync(host, "laylo");
        log.Changes.Clear();

        var failed = () => EraseAsync(host, person.Id);

        await failed.Should().ThrowAsync<InvalidOperationException>().WithMessage("The handler failed.");
        var whole = await StateAsync(host, person.Id);
        whole.Should().BeEquivalentTo(new { UserName = "laylo", DeletedAt = (DateTimeOffset?)null, Passkeys = 1, Memberships = 1 });
        log.Changes.Should().BeEmpty("nobody is told of a removal that did not happen");

        probe.Fail = false;
        await EraseAsync(host, person.Id);

        var erased = await StateAsync(host, person.Id);
        erased.Should().BeEquivalentTo(new { UserName = (string?)null, Passkeys = 0, Memberships = 0 });
        erased.DeletedAt.Should().NotBeNull();
        log.Changes.Should().ContainSingle(change => change.Kind == AccessChangeKind.Removed);
    }

    [Fact]
    public async Task Erasure_ShouldKeepEveryRow_WhenTheScrubFails_AndStillEndTheSessions()
    {
        var probe = new Probe();
        var log = new AccessLog();
        await using var host = CreateHost(probe, log);
        var scrub = host.Provider.GetRequiredService<ScrubFailure>();
        var person = await SeedAsync(host, "madina");
        var session = await StartSessionAsync(host, person.Id);
        log.Changes.Clear();
        scrub.Armed = true;

        var failed = () => EraseAsync(host, person.Id);

        await failed.Should().ThrowAsync<InvalidOperationException>().WithMessage("The scrub failed.");
        var state = await StateAsync(host, person.Id);
        state.Should().BeEquivalentTo(new { UserName = "madina", DeletedAt = (DateTimeOffset?)null, Passkeys = 1, Memberships = 1 }, "the row deletes and the scrub are one transaction");
        log.Changes.Should().BeEmpty("the access change is told after the commit, and there was none");
        await using (var scope = host.Scope())
        {
            var row = await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Sessions.AsNoTracking().SingleAsync(candidate => candidate.Id == session.Id);
            row.RevokedAt.Should().NotBeNull("an ended session stays ended whatever becomes of the rest");
            row.RevokeReason.Should().Be(SessionRevokeReasonConstants.AccountDeleted);
        }

        scrub.Armed = false;
        await EraseAsync(host, person.Id);

        var erased = await StateAsync(host, person.Id);
        erased.Should().BeEquivalentTo(new { UserName = (string?)null, Passkeys = 0, Memberships = 0 });
        await using var next = host.Scope();
        (await next.ServiceProvider.GetRequiredService<IdentityDbContext>().Sessions.CountAsync(candidate => candidate.UserId == person.Id)).Should().Be(0);
        log.Changes.Should().ContainSingle(change => change.Kind == AccessChangeKind.Removed);
    }

    [Fact]
    public async Task Erasure_ShouldRemoveEveryRelationRow_OfTheAccountAndNoOthers()
    {
        var probe = new Probe();
        await using var host = CreateHost(probe, new AccessLog());
        var person = await SeedAsync(host, "nigora");
        var bystander = await SeedAsync(host, "orif");
        await StartSessionAsync(host, person.Id);
        await StartSessionAsync(host, bystander.Id);

        await EraseAsync(host, person.Id);

        (await StateAsync(host, person.Id)).Should().BeEquivalentTo(new { Passkeys = 0, Memberships = 0, Sessions = 0 });
        (await StateAsync(host, bystander.Id)).Should().BeEquivalentTo(new { UserName = "orif", Passkeys = 1, Memberships = 1, Sessions = 1 });
    }

    [Fact]
    public async Task Erasure_ShouldScrubThePhoneNumber_OfAnAccountThatHeldOne_AndNoOthers()
    {
        await using var host = CreateHost(new Probe(), new AccessLog());
        var person = await SeedAsync(host, "olim");
        var bystander = await SeedAsync(host, "pulat");
        await GivePhoneAsync(host, person.Id, "+998901000011");
        await GivePhoneAsync(host, bystander.Id, "+998901000012");

        await EraseAsync(host, person.Id);

        var erased = await RowAsync(host, person.Id);
        erased.PhoneNumber.Should().BeNull("a phone number is personal data");
        erased.IsPhoneNumberConfirmed.Should().BeFalse();
        var kept = await RowAsync(host, bystander.Id);
        kept.PhoneNumber.Should().Be("+998901000012");
        kept.IsPhoneNumberConfirmed.Should().BeTrue();
    }

    [Fact]
    public async Task Erasure_ShouldRemoveTheTelegramLinkOfTheAccountsPhone_ThroughTheBuiltInHandler_AndNoOthers()
    {
        await using var host = CreateBuiltInHandlersHost();
        var person = await host.CreateUserAsync("qobil");
        var bystander = await host.CreateUserAsync("rustam");
        await GivePhoneAsync(host, person.Id, "+998901000021");
        await GivePhoneAsync(host, bystander.Id, "+998901000022");
        await LinkAsync(host, "+998901000021", 7021);
        await LinkAsync(host, "+998901000022", 7022);

        await EraseAsync(host, person.Id);

        (await LinksOfAsync(host, "+998901000021")).Should().Be(0, "the bot sends no more codes to an erased person's chat");
        (await LinksOfAsync(host, "+998901000022")).Should().Be(1, "another person's link stays");
    }

    [Fact]
    public async Task Erasure_ShouldRemoveTheProfilePicture_ThroughTheBuiltInHandler_AndNoOthers()
    {
        await using var host = CreateBuiltInHandlersHost();
        var person = await host.CreateUserAsync("sardor");
        var bystander = await host.CreateUserAsync("temur");
        await using (var scope = host.Scope())
        {
            var pictures = scope.ServiceProvider.GetRequiredService<IProfilePictureStore>();
            await pictures.SaveAsync(person.Id, [1, 2, 3]);
            await pictures.SaveAsync(bystander.Id, [4, 5, 6]);
        }

        await EraseAsync(host, person.Id);

        await using var next = host.Scope();
        var store = next.ServiceProvider.GetRequiredService<IProfilePictureStore>();
        (await store.FindAsync(person.Id)).Should().BeNull("an erased person's picture is gone with the account");
        (await store.FindAsync(bystander.Id)).Should().NotBeNull("another person's picture stays");
    }

    /// <summary>No probe: only the handlers the Telegram link and the profile picture slices register themselves.</summary>
    private static AccountsHost CreateBuiltInHandlersHost() => AccountsHost.Create(
        identity => identity
            .AddPersonalData()
            .AddProfilePictures()
            .AddTelegramLinks(telegram =>
            {
                telegram.IsEnabled = true;
                telegram.BotToken = "123456:TEST-token";
                telegram.BotUserName = "Ocharo_Bot";
                telegram.WebhookSecret = "hook-secret";
            }),
        services: services =>
        {
            services.AddOtpService(o => o.HashKey = AccountsHost.SigningKey);
            services.RemoveAll<ITelegramBotClient>();
            services.AddSingleton<ITelegramBotClient>(new FakeTelegramBotClient());
        });

    private static async Task GivePhoneAsync(AccountsHost host, Guid userId, string phone)
    {
        await using var scope = host.Scope();
        await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Users
            .Where(row => row.Id == userId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.PhoneNumber, phone).SetProperty(row => row.IsPhoneNumberConfirmed, true));
    }

    private static async Task LinkAsync(AccountsHost host, string phone, long chatId)
    {
        await using var scope = host.Scope();
        await scope.ServiceProvider.GetRequiredService<ITelegramLinkRepository>().SaveLinkAsync(new IdentityTelegramLinkEntity
        {
            Id = Guid.CreateVersion7(),
            BotUserName = "ocharo_bot",
            PhoneNumber = phone,
            ChatId = chatId,
            TelegramUserId = chatId,
            LinkedAt = host.Time.GetUtcNow(),
        });
    }

    private static async Task<int> LinksOfAsync(AccountsHost host, string phone)
    {
        await using var scope = host.Scope();
        return await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Set<IdentityTelegramLinkEntity>().CountAsync(link => link.PhoneNumber == phone);
    }

    private static async Task<IdentityUserEntity> RowAsync(AccountsHost host, Guid userId)
    {
        await using var scope = host.Scope();
        return await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Users.IgnoreQueryFilters().AsNoTracking().SingleAsync(row => row.Id == userId);
    }

    private static async Task<IdentityUserEntity> SeedAsync(AccountsHost host, string userName)
    {
        var user = await host.CreateUserAsync(userName);
        await using var scope = host.Scope();
        var organization = new IdentityOrganizationEntity { Name = userName, Slug = userName };
        (await scope.ServiceProvider.GetRequiredService<OrganizationService>().CreateAsync(organization, user)).IsSuccess.Should().BeTrue();
        var context = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        context.Set<IdentityPasskeyEntity>().Add(new IdentityPasskeyEntity
        {
            Id = Guid.CreateVersion7(),
            UserId = user.Id,
            CredentialId = user.Id.ToByteArray(),
            PublicKey = [1],
            UserHandle = user.Id.ToByteArray(),
            Name = "MacBook",
            CreatedAt = host.Time.GetUtcNow(),
        });
        await context.SaveChangesAsync();
        return user;
    }

    private static async Task EraseAsync(AccountsHost host, Guid userId)
    {
        await using var scope = host.Scope();
        var user = await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Users.IgnoreQueryFilters().AsNoTracking().SingleAsync(candidate => candidate.Id == userId);
        await scope.ServiceProvider.GetRequiredService<UserPersonalDataService>().DeleteAsync(user);
    }

    private static async Task<IdentitySessionEntity> StartSessionAsync(AccountsHost host, Guid userId)
    {
        await using var scope = host.Scope();
        return await scope.ServiceProvider.GetRequiredService<UserSessionService>().StartAsync(await host.ReloadAsync(userId), ["pwd"]);
    }

    private static async Task<State> StateAsync(AccountsHost host, Guid userId)
    {
        await using var scope = host.Scope();
        var context = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var row = await context.Users.IgnoreQueryFilters().AsNoTracking().SingleAsync(candidate => candidate.Id == userId);
        return new State(
            row.UserName,
            row.DeletedAt,
            await context.Set<IdentityPasskeyEntity>().CountAsync(candidate => candidate.UserId == userId),
            await context.Set<IdentityMembershipEntity>().CountAsync(candidate => candidate.UserId == userId),
            await context.Sessions.CountAsync(candidate => candidate.UserId == userId));
    }

    private sealed record State(string? UserName, DateTimeOffset? DeletedAt, int Passkeys, int Memberships, int Sessions);

    private sealed record Call(Guid UserId, int Passkeys, int Memberships, string? UserName);

    private sealed class Probe
    {
        public bool Fail { get; set; }

        public List<Call> Calls { get; } = [];
    }

    private sealed class ProbeHandler(Probe probe, IdentityDbContext context) : IAccountDeletionHandler
    {
        public async Task HandleAsync(IdentityUserEntity user, CancellationToken cancellationToken = default)
        {
            if (probe.Fail)
                throw new InvalidOperationException("The handler failed.");

            var name = await context.Users.IgnoreQueryFilters().AsNoTracking().Where(row => row.Id == user.Id).Select(row => row.UserName).SingleAsync(cancellationToken);
            probe.Calls.Add(new Call(
                user.Id,
                await context.Set<IdentityPasskeyEntity>().CountAsync(row => row.UserId == user.Id, cancellationToken),
                await context.Set<IdentityMembershipEntity>().CountAsync(row => row.UserId == user.Id, cancellationToken),
                name));
        }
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

    /// <summary>Refuses the statement that scrubs <c>identity_users</c> while armed, after the relation rows were deleted in the same transaction.</summary>
    public sealed class ScrubFailure : DbCommandInterceptor
    {
        public bool Armed { get; set; }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Armed && command.CommandText.Contains("UPDATE", StringComparison.Ordinal) && command.CommandText.Contains("identity_users", StringComparison.Ordinal))
                throw new InvalidOperationException("The scrub failed.");

            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
}
