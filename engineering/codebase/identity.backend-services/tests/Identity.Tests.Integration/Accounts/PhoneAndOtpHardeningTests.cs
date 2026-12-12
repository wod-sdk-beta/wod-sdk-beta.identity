using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Telegram.Bot;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Core.PhoneSignIn;
using WoD.Sdk.Beta.Be.Identity.Core.Phones;
using WoD.Sdk.Beta.Be.Identity.Core.SignIn;
using WoD.Sdk.Beta.Be.Identity.Otp;
using WoD.Sdk.Beta.Be.Identity.Tests.PhoneSignIn;

namespace WoD.Sdk.Beta.Be.Identity.Tests.Accounts;

/// <summary>
/// Two audit fixes that live in the database: one live account per confirmed phone number (ID1-06), and exactly one
/// pending code per subject and scope however many sends run at once (ID1-23), and a first phone sign-up that loses a
/// parallel race signs in as the winner.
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


    [Fact]
    public async Task VerifyAsync_ShouldSignInAsTheWinner_WhenAParallelFirstSignUpCreatedThePersonFirst()
    {
        var winnerId = Guid.Empty;
        var race = new Race(RaceAt.ConfirmedPhoneLookup, async services =>
        {
            var winner = new IdentityUserEntity { UserName = "winner", PhoneNumber = Phone, IsPhoneNumberConfirmed = true };
            (await services.GetRequiredService<UserAccountService>().CreateAsync(winner)).IsSuccess.Should().BeTrue();
            winnerId = winner.Id;
        });
        await using var host = CreateRacingPhoneHost(race);
        await using var scope = host.Scope();

        var result = await VerifyFirstSignInAsync(scope.ServiceProvider);

        result.Status.Should().Be(PhoneSignInStatus.Verified);
        result.User!.Id.Should().Be(winnerId, "the loser's code was valid and the number has one confirmed holder");
        result.IsUserCreated.Should().BeFalse();
        await using var check = host.Scope();
        (await check.ServiceProvider.GetRequiredService<IdentityDbContext>().Set<IdentityUserEntity>().CountAsync(user => user.IsPhoneNumberConfirmed && user.PhoneNumber == Phone)).Should().Be(1);
    }

    [Fact]
    public async Task VerifyAsync_ShouldSignInAsTheWinner_WhenTheWinnerTookTheUserNameAfterThePreCheck()
    {
        var winnerId = Guid.Empty;
        var race = new Race(RaceAt.UserNameLookup, async services =>
        {
            var winner = new IdentityUserEntity { UserName = Phone, PhoneNumber = Phone, IsPhoneNumberConfirmed = true };
            (await services.GetRequiredService<UserAccountService>().CreateAsync(winner)).IsSuccess.Should().BeTrue();
            winnerId = winner.Id;
        });
        await using var host = CreateRacingPhoneHost(race);
        await using var scope = host.Scope();

        var result = await VerifyFirstSignInAsync(scope.ServiceProvider);

        result.Status.Should().Be(PhoneSignInStatus.Verified);
        result.User!.Id.Should().Be(winnerId);
        result.IsUserCreated.Should().BeFalse();
        await using var check = host.Scope();
        (await check.ServiceProvider.GetRequiredService<IdentityDbContext>().Set<IdentityUserEntity>().CountAsync(user => user.IsPhoneNumberConfirmed && user.PhoneNumber == Phone)).Should().Be(1);
    }

    [Fact]
    public async Task CreateAsync_ShouldAnswerDuplicateUserName_WhenTheIndexRefusesAParallelCreate()
    {
        var race = new Race(RaceAt.UserNameLookup, async services =>
            (await services.GetRequiredService<UserAccountService>().CreateAsync(new IdentityUserEntity { UserName = "latecomer", Email = "winner@example.test" })).IsSuccess.Should().BeTrue());
        await using var host = AccountsHost.Create(identity => identity.AddSignIn(), services: services => UseRacingRepository(services, race));
        await using var scope = host.Scope();
        var accounts = scope.ServiceProvider.GetRequiredService<UserAccountService>();

        // The winner commits between the pre-check and the write, so only the unique index on the user name can refuse the loser.
        var result = await accounts.CreateAsync(new IdentityUserEntity { UserName = "latecomer", Email = "loser@example.test" });

        result.Errors.Should().ContainSingle(error => error.Code == IdentityErrorCodeConstants.DuplicateUserName);
        (await accounts.FindByNameAsync("latecomer"))!.Email.Should().Be("winner@example.test", "nothing of the refused account persists");
    }

    /// <summary>A phone sign-in host whose person store runs <paramref name="race"/>, with a fake bot and the code store.</summary>
    private static AccountsHost CreateRacingPhoneHost(Race race) => AccountsHost.Create(
        identity => identity
            .AddSignIn()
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
            UseRacingRepository(services, race);
        });

    private static void UseRacingRepository(IServiceCollection services, Race race)
        => services.Replace(ServiceDescriptor.Scoped<IUserRepository>(provider => new RacingUserRepository(
            new EfUserRepository(provider.GetRequiredService<IdentityDbContext>(), provider.GetRequiredService<TimeProvider>()),
            race,
            provider.GetRequiredService<IServiceScopeFactory>())));

    /// <summary>Spends a fresh sign-in code of <see cref="Phone"/> as the first sign-in of a number nobody holds yet.</summary>
    private static async Task<PhoneSignInResult> VerifyFirstSignInAsync(IServiceProvider services)
    {
        var created = await services.GetRequiredService<IOtpService>().CreateAsync(Phone, UserPhoneSignInService.CodeScope);
        return await services.GetRequiredService<UserPhoneSignInService>().VerifyAsync(Phone, created.Code, isSignUpAllowed: true);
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

    /// <summary>Which person-store lookup of the loser the winner commits right after.</summary>
    private enum RaceAt
    {
        ConfirmedPhoneLookup,
        UserNameLookup,
    }

    /// <summary>One competing create, run in a second scope after the loser's first lookup of <paramref name="at"/> and never twice.</summary>
    private sealed class Race(RaceAt at, Func<IServiceProvider, Task> winner)
    {
        private int _isRun;

        public async Task RunAfterAsync(RaceAt lookup, IServiceScopeFactory scopes)
        {
            if (lookup != at || Interlocked.Exchange(ref _isRun, 1) == 1)
                return;

            await using var scope = scopes.CreateAsyncScope();
            await winner(scope.ServiceProvider);
        }
    }

    /// <summary>The Postgres store with a <see cref="Race"/> hooked after one lookup: the lookup answers what it saw before the winner committed.</summary>
    private sealed class RacingUserRepository(IUserRepository inner, Race race, IServiceScopeFactory scopes) : IUserRepository
    {
        public Task CreateAsync(IdentityUserEntity user, CancellationToken cancellationToken = default) => inner.CreateAsync(user, cancellationToken);

        public Task UpdateAsync(IdentityUserEntity user, CancellationToken cancellationToken = default) => inner.UpdateAsync(user, cancellationToken);

        public Task DeleteAsync(IdentityUserEntity user, CancellationToken cancellationToken = default) => inner.DeleteAsync(user, cancellationToken);

        public Task<IdentityUserEntity?> FindByIdAsync(Guid userId, CancellationToken cancellationToken = default) => inner.FindByIdAsync(userId, cancellationToken);

        public async Task<IdentityUserEntity?> FindByNormalizedUserNameAsync(string normalizedUserName, CancellationToken cancellationToken = default)
        {
            var found = await inner.FindByNormalizedUserNameAsync(normalizedUserName, cancellationToken);
            await race.RunAfterAsync(RaceAt.UserNameLookup, scopes);
            return found;
        }

        public Task<IdentityUserEntity?> FindByNormalizedEmailAsync(string normalizedEmail, CancellationToken cancellationToken = default) => inner.FindByNormalizedEmailAsync(normalizedEmail, cancellationToken);

        public async Task<IdentityUserEntity?> FindByConfirmedPhoneNumberAsync(string phoneNumber, CancellationToken cancellationToken = default)
        {
            var found = await inner.FindByConfirmedPhoneNumberAsync(phoneNumber, cancellationToken);
            await race.RunAfterAsync(RaceAt.ConfirmedPhoneLookup, scopes);
            return found;
        }

        public Task<bool> CountFailedAttemptAsync(IdentityUserEntity user, int maxFailedAttempts, DateTimeOffset lockoutEnd, CancellationToken cancellationToken = default)
            => inner.CountFailedAttemptAsync(user, maxFailedAttempts, lockoutEnd, cancellationToken);

        public Task ResetFailedAttemptsAsync(IdentityUserEntity user, CancellationToken cancellationToken = default) => inner.ResetFailedAttemptsAsync(user, cancellationToken);
    }
}
