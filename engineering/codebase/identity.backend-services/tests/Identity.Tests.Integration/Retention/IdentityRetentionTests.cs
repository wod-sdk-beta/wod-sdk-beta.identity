using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Core.Retention;
using WoD.Sdk.Beta.Be.Identity.Otp;
using WoD.Sdk.Beta.Be.Identity.Tests.Accounts;

namespace WoD.Sdk.Beta.Be.Identity.Tests.Retention;

/// <summary>Retention (ID1-16): each growing table loses the rows past its window in batches, and saving a code prunes nothing.</summary>
public sealed class IdentityRetentionTests
{
    private static AccountsHost CreateHost(Action<IdentityRetentionOptions>? configure = null)
        => AccountsHost.Create(identity => identity.AddIdentityRetention(configure));

    [Fact]
    public async Task DeleteRefreshTokensAsync_ShouldDeleteRowsPastTheWindow_AndKeepTheRest()
    {
        await using var host = CreateHost();
        var horizon = host.Time.GetUtcNow() - new IdentityRetentionOptions().RefreshTokenGrace;
        var due = Guid.CreateVersion7();
        var kept = new[] { Guid.CreateVersion7(), Guid.CreateVersion7() };
        await SeedAsync(host, context => context.RefreshTokens.AddRange(
            RefreshToken(due, horizon.AddMinutes(-1)),
            RefreshToken(kept[0], horizon.AddMinutes(1)),
            RefreshToken(kept[1], host.Time.GetUtcNow().AddDays(7))));

        var deleted = await RunAsync(host, sweeper => sweeper.DeleteRefreshTokensAsync(CancellationToken.None));

        deleted.Should().Be(1);
        (await IdsAsync(host, context => context.RefreshTokens.Select(r => r.Id))).Should().BeEquivalentTo(kept);
    }

    [Fact]
    public async Task DeleteOtpCodesAsync_ShouldDeleteRowsPastTheWindow_AndKeepTheRest()
    {
        await using var host = CreateHost();
        var horizon = host.Time.GetUtcNow() - TimeSpan.FromHours(1);
        var due = Guid.CreateVersion7();
        var kept = new[] { Guid.CreateVersion7(), Guid.CreateVersion7() };
        await SeedAsync(host, context => context.Set<IdentityOtpCodeEntity>().AddRange(
            OtpCode(due, horizon.AddMinutes(-1)),
            OtpCode(kept[0], horizon.AddMinutes(1)),
            OtpCode(kept[1], host.Time.GetUtcNow().AddMinutes(5))));

        var deleted = await RunAsync(host, sweeper => sweeper.DeleteOtpCodesAsync(CancellationToken.None));

        deleted.Should().Be(1);
        (await IdsAsync(host, context => context.Set<IdentityOtpCodeEntity>().Select(c => c.Id))).Should().BeEquivalentTo(kept);
    }

    [Fact]
    public async Task DeleteSessionsAsync_ShouldDeleteRowsPastTheWindow_AndKeepTheRest()
    {
        await using var host = CreateHost();
        var now = host.Time.GetUtcNow();
        var horizon = now - new IdentityRetentionOptions().EndedSessionRetention;
        var expired = Guid.CreateVersion7();
        var revoked = Guid.CreateVersion7();
        var kept = new[] { Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7() };
        await SeedAsync(host, context => context.Sessions.AddRange(
            Session(expired, horizon.AddMinutes(-1), revokedAt: null),
            Session(revoked, now.AddDays(1), revokedAt: horizon.AddMinutes(-1)),
            Session(kept[0], horizon.AddMinutes(1), revokedAt: null),
            Session(kept[1], now.AddDays(1), revokedAt: horizon.AddMinutes(1)),
            Session(kept[2], now.AddDays(1), revokedAt: null)));

        var deleted = await RunAsync(host, sweeper => sweeper.DeleteSessionsAsync(CancellationToken.None));

        deleted.Should().Be(2);
        (await IdsAsync(host, context => context.Sessions.Select(s => s.Id))).Should().BeEquivalentTo(kept);
    }

    [Fact]
    public async Task DeleteDeviceConfirmationsAsync_ShouldDeleteRowsPastTheWindow_AndKeepTheRest()
    {
        await using var host = CreateHost();
        var horizon = host.Time.GetUtcNow() - new IdentityRetentionOptions().DeviceConfirmationRetention;
        var due = Guid.CreateVersion7();
        var kept = new[] { Guid.CreateVersion7(), Guid.CreateVersion7() };
        await SeedAsync(host, context => context.DeviceConfirmations.AddRange(
            DeviceConfirmation(due, horizon.AddMinutes(-1)),
            DeviceConfirmation(kept[0], horizon.AddMinutes(1)),
            DeviceConfirmation(kept[1], host.Time.GetUtcNow().AddMinutes(10))));

        var deleted = await RunAsync(host, sweeper => sweeper.DeleteDeviceConfirmationsAsync(CancellationToken.None));

        deleted.Should().Be(1);
        (await IdsAsync(host, context => context.DeviceConfirmations.Select(c => c.Id))).Should().BeEquivalentTo(kept);
    }

    [Fact]
    public async Task DeleteSignUpRequestsAsync_ShouldDeleteRowsPastTheWindow_AndKeepTheRest()
    {
        await using var host = CreateHost();
        var horizon = host.Time.GetUtcNow() - new IdentityRetentionOptions().SignUpRequestRetention;
        var due = Guid.CreateVersion7();
        var kept = new[] { Guid.CreateVersion7(), Guid.CreateVersion7() };
        await SeedAsync(host, context => context.SignUpRequests.AddRange(
            SignUpRequest(due, horizon.AddMinutes(-1)),
            SignUpRequest(kept[0], horizon.AddMinutes(1)),
            SignUpRequest(kept[1], host.Time.GetUtcNow().AddMinutes(30))));

        var deleted = await RunAsync(host, sweeper => sweeper.DeleteSignUpRequestsAsync(CancellationToken.None));

        deleted.Should().Be(1);
        (await IdsAsync(host, context => context.SignUpRequests.Select(r => r.Id))).Should().BeEquivalentTo(kept);
    }

    [Fact]
    public async Task DeleteTelegramLinkRequestsAsync_ShouldDeleteRowsPastTheWindow_AndKeepTheRest()
    {
        await using var host = CreateHost();
        var horizon = host.Time.GetUtcNow() - new IdentityRetentionOptions().TelegramLinkRequestRetention;
        var due = Guid.CreateVersion7();
        var kept = new[] { Guid.CreateVersion7(), Guid.CreateVersion7() };
        await SeedAsync(host, context => context.TelegramLinkRequests.AddRange(
            TelegramLinkRequest(due, horizon.AddMinutes(-1)),
            TelegramLinkRequest(kept[0], horizon.AddMinutes(1)),
            TelegramLinkRequest(kept[1], host.Time.GetUtcNow().AddMinutes(10))));

        var deleted = await RunAsync(host, sweeper => sweeper.DeleteTelegramLinkRequestsAsync(CancellationToken.None));

        deleted.Should().Be(1);
        (await IdsAsync(host, context => context.TelegramLinkRequests.Select(r => r.Id))).Should().BeEquivalentTo(kept);
    }

    [Fact]
    public async Task DeleteSessionsAsync_ShouldStopAtMaxBatchesPerPass()
    {
        await using var host = CreateHost(options =>
        {
            options.BatchSize = 2;
            options.MaxBatchesPerPass = 1;
        });
        await SeedDueSessionsAsync(host, 5);

        var deleted = await RunAsync(host, sweeper => sweeper.DeleteSessionsAsync(CancellationToken.None));

        deleted.Should().Be(2, "one batch of two ran, and the next pass takes the rest");
        (await IdsAsync(host, context => context.Sessions.Select(s => s.Id))).Should().HaveCount(3);
    }

    [Fact]
    public async Task DeleteSessionsAsync_ShouldDeleteEveryDueRow_AcrossBatches()
    {
        await using var host = CreateHost(options =>
        {
            options.BatchSize = 2;
            options.MaxBatchesPerPass = 50;
        });
        await SeedDueSessionsAsync(host, 5);

        var deleted = await RunAsync(host, sweeper => sweeper.DeleteSessionsAsync(CancellationToken.None));

        deleted.Should().Be(5);
        (await IdsAsync(host, context => context.Sessions.Select(s => s.Id))).Should().BeEmpty();
    }

    [Fact]
    public async Task DeleteSessionsAsync_ShouldStopAfterAShortBatch()
    {
        var statements = new DeleteCounter();
        await using var host = AccountsHost.Create(
            identity => identity.AddIdentityRetention(options =>
            {
                options.BatchSize = 3;
                options.MaxBatchesPerPass = 10;
            }),
            services: services => services.AddLogging(logging => logging.AddProvider(statements)));
        await SeedDueSessionsAsync(host, 4);

        var deleted = await RunAsync(host, sweeper => sweeper.DeleteSessionsAsync(CancellationToken.None));

        deleted.Should().Be(4);
        statements.Count.Should().Be(2, "a full batch of three, then a short batch of one ends the loop with no empty delete after it");
    }

    [Fact]
    public async Task DeleteOtpCodesAsync_ShouldKeepCodesForTheSubjectFailureWindow_WhenItIsLongerThanAnHour()
    {
        await using var host = AccountsHost.Create(
            identity => identity.AddIdentityRetention(),
            services: services => services.AddOtpService(otp => otp.SubjectFailureWindow = TimeSpan.FromHours(6)));
        var now = host.Time.GetUtcNow();
        var due = Guid.CreateVersion7();
        var kept = Guid.CreateVersion7();
        await SeedAsync(host, context => context.Set<IdentityOtpCodeEntity>().AddRange(
            OtpCode(due, now - TimeSpan.FromHours(6) - TimeSpan.FromMinutes(1)),
            OtpCode(kept, now - TimeSpan.FromHours(5))));

        var deleted = await RunAsync(host, sweeper => sweeper.DeleteOtpCodesAsync(CancellationToken.None));

        deleted.Should().Be(1, "a code two hours past its expiry still counts toward the six-hour failure budget");
        (await IdsAsync(host, context => context.Set<IdentityOtpCodeEntity>().Select(c => c.Id))).Should().BeEquivalentTo([kept]);
    }

    [Fact]
    public async Task Delete_ShouldKeepARowExactlyAtTheHorizon_AndDeleteOneTickOlder()
    {
        await using var host = CreateHost();
        var now = host.Time.GetUtcNow();
        var options = new IdentityRetentionOptions();
        var older = TimeSpan.FromTicks(10); // one microsecond, the finest step PostgreSQL stores
        var refresh = now - options.RefreshTokenGrace;
        var otp = now - TimeSpan.FromHours(1);
        var session = now - options.EndedSessionRetention;
        var device = now - options.DeviceConfirmationRetention;
        var signUp = now - options.SignUpRequestRetention;
        var link = now - options.TelegramLinkRequestRetention;
        var keep = Enumerable.Range(0, 6).Select(_ => Guid.CreateVersion7()).ToArray();
        await SeedAsync(host, context =>
        {
            context.RefreshTokens.AddRange(RefreshToken(keep[0], refresh), RefreshToken(Guid.CreateVersion7(), refresh - older));
            context.Set<IdentityOtpCodeEntity>().AddRange(OtpCode(keep[1], otp), OtpCode(Guid.CreateVersion7(), otp - older));
            context.Sessions.AddRange(Session(keep[2], session, revokedAt: null), Session(Guid.CreateVersion7(), session - older, revokedAt: null));
            context.DeviceConfirmations.AddRange(DeviceConfirmation(keep[3], device), DeviceConfirmation(Guid.CreateVersion7(), device - older));
            context.SignUpRequests.AddRange(SignUpRequest(keep[4], signUp), SignUpRequest(Guid.CreateVersion7(), signUp - older));
            context.TelegramLinkRequests.AddRange(TelegramLinkRequest(keep[5], link), TelegramLinkRequest(Guid.CreateVersion7(), link - older));
        });

        var deleted = new[]
        {
            await RunAsync(host, sweeper => sweeper.DeleteRefreshTokensAsync(CancellationToken.None)),
            await RunAsync(host, sweeper => sweeper.DeleteOtpCodesAsync(CancellationToken.None)),
            await RunAsync(host, sweeper => sweeper.DeleteSessionsAsync(CancellationToken.None)),
            await RunAsync(host, sweeper => sweeper.DeleteDeviceConfirmationsAsync(CancellationToken.None)),
            await RunAsync(host, sweeper => sweeper.DeleteSignUpRequestsAsync(CancellationToken.None)),
            await RunAsync(host, sweeper => sweeper.DeleteTelegramLinkRequestsAsync(CancellationToken.None)),
        };

        deleted.Should().Equal([1, 1, 1, 1, 1, 1], "the older row of each table goes and the one at the horizon stays");
        (await IdsAsync(host, context => context.RefreshTokens.Select(r => r.Id))).Should().BeEquivalentTo([keep[0]]);
        (await IdsAsync(host, context => context.Set<IdentityOtpCodeEntity>().Select(c => c.Id))).Should().BeEquivalentTo([keep[1]]);
        (await IdsAsync(host, context => context.Sessions.Select(s => s.Id))).Should().BeEquivalentTo([keep[2]]);
        (await IdsAsync(host, context => context.DeviceConfirmations.Select(c => c.Id))).Should().BeEquivalentTo([keep[3]]);
        (await IdsAsync(host, context => context.SignUpRequests.Select(r => r.Id))).Should().BeEquivalentTo([keep[4]]);
        (await IdsAsync(host, context => context.TelegramLinkRequests.Select(r => r.Id))).Should().BeEquivalentTo([keep[5]]);
    }

    [Fact]
    public async Task OtpSave_ShouldNotDeleteOldCodes()
    {
        await using var host = CreateHost();
        var now = host.Time.GetUtcNow();
        await using var scope = host.Scope();
        var context = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var old = new IdentityOtpCodeEntity
        {
            Id = Guid.CreateVersion7(),
            SubjectHash = "old",
            Scope = "login",
            CodeHash = "x",
            CreatedAt = now.AddDays(-3),
            ExpiresAt = now.AddDays(-3).AddMinutes(5),
        };
        context.Set<IdentityOtpCodeEntity>().Add(old);
        await context.SaveChangesAsync();

        await scope.ServiceProvider.GetRequiredService<IOtpRepository>().SaveAsync(new OtpRecord
        {
            Id = Guid.CreateVersion7(),
            SubjectHash = "new",
            Scope = "login",
            CodeHash = "y",
            CreatedAt = now,
            ExpiresAt = now.AddMinutes(5),
            Attempts = 0,
            IsConsumed = false,
        });

        (await context.Set<IdentityOtpCodeEntity>().AsNoTracking().Select(c => c.Id).ToListAsync())
            .Should().Contain(old.Id, "the code job prunes, so saving a code stays one insert");
    }

    private static async Task SeedDueSessionsAsync(AccountsHost host, int count)
    {
        var due = host.Time.GetUtcNow() - new IdentityRetentionOptions().EndedSessionRetention - TimeSpan.FromMinutes(1);
        await SeedAsync(host, context => context.Sessions.AddRange(
            Enumerable.Range(0, count).Select(_ => Session(Guid.CreateVersion7(), due, revokedAt: null))));
    }

    private static async Task SeedAsync(AccountsHost host, Action<IdentityDbContext> add)
    {
        await using var scope = host.Scope();
        var context = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        add(context);
        await context.SaveChangesAsync();
    }

    private static async Task<List<Guid>> IdsAsync(AccountsHost host, Func<IdentityDbContext, IQueryable<Guid>> ids)
    {
        await using var scope = host.Scope();
        return await ids(scope.ServiceProvider.GetRequiredService<IdentityDbContext>()).ToListAsync();
    }

    private static async Task<int> RunAsync(AccountsHost host, Func<IdentityRetentionSweeper, Task<int>> pass)
    {
        await using var scope = host.Scope();
        return await pass(scope.ServiceProvider.GetRequiredService<IdentityRetentionSweeper>());
    }

    private static IdentityRefreshTokenEntity RefreshToken(Guid id, DateTimeOffset expiresAt) => new()
    {
        Id = id,
        UserId = Guid.CreateVersion7(),
        FamilyId = Guid.CreateVersion7(),
        TokenHash = id.ToString("N"),
        CreatedAt = expiresAt.AddDays(-7),
        ExpiresAt = expiresAt,
    };

    private static IdentityOtpCodeEntity OtpCode(Guid id, DateTimeOffset expiresAt) => new()
    {
        Id = id,
        SubjectHash = id.ToString("N"),
        Scope = "login",
        CodeHash = "x",
        CreatedAt = expiresAt.AddMinutes(-5),
        ExpiresAt = expiresAt,
    };

    private static IdentitySessionEntity Session(Guid id, DateTimeOffset expiresAt, DateTimeOffset? revokedAt) => new()
    {
        Id = id,
        UserId = Guid.CreateVersion7(),
        CreatedAt = expiresAt.AddDays(-30),
        LastSeenAt = expiresAt.AddDays(-30),
        ExpiresAt = expiresAt,
        RevokedAt = revokedAt,
    };

    private static IdentityDeviceConfirmationEntity DeviceConfirmation(Guid id, DateTimeOffset expiresAt) => new()
    {
        Id = id,
        UserId = Guid.CreateVersion7(),
        DeviceHash = id.ToString("N"),
        TokenHash = id.ToString("N"),
        IsCookieClient = true,
        CreatedAt = expiresAt.AddMinutes(-10),
        ExpiresAt = expiresAt,
    };

    private static IdentitySignUpRequestEntity SignUpRequest(Guid id, DateTimeOffset expiresAt) => new()
    {
        Id = id,
        InvitationId = Guid.CreateVersion7(),
        BrowserSecretHash = id.ToString("N"),
        CreatedAt = expiresAt.AddMinutes(-30),
        ExpiresAt = expiresAt,
    };

    private static IdentityTelegramLinkRequestEntity TelegramLinkRequest(Guid id, DateTimeOffset expiresAt) => new()
    {
        Id = id,
        TokenHash = id.ToString("N"),
        Purpose = "phone-sign-in",
        BotUserName = "bot",
        CreatedAt = expiresAt.AddMinutes(-10),
        ExpiresAt = expiresAt,
    };

    /// <summary>Counts the DELETE statements EF runs, from its command log.</summary>
    private sealed class DeleteCounter : ILoggerProvider
    {
        private int _count;

        public int Count => Volatile.Read(ref _count);

        public ILogger CreateLogger(string categoryName) => new Counter(this, categoryName);

        public void Dispose()
        {
        }

        private sealed class Counter(DeleteCounter owner, string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                if (category == "Microsoft.EntityFrameworkCore.Database.Command"
                    && formatter(state, exception).Contains("DELETE FROM", StringComparison.Ordinal))
                    Interlocked.Increment(ref owner._count);
            }
        }
    }
}
