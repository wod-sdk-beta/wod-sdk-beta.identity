using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using WoD.Sdk.Beta.Be.Foundation.Errors;
using WoD.Sdk.Beta.Be.Identity.Cookies;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Core.Endpoints;
using WoD.Sdk.Beta.Be.Identity.Core.Passwords;
using WoD.Sdk.Beta.Be.Identity.Core.SignIn;
using WoD.Sdk.Beta.Be.Identity.Core.Tokens;
using WoD.Sdk.Beta.Be.Identity.PasswordHashing;
using WoD.Sdk.Beta.Be.Identity.PasswordHashing.Argon2;
using WoD.Sdk.Beta.Be.Meta;

namespace WoD.Sdk.Beta.Be.Identity.Tests.Accounts;

/// <summary>
/// Password sign-in under load and at startup: the decoy hash of an unknown identifier is made when the host starts, so the
/// first such request costs one hash like a known account; a burst waits for a hash slot without holding a thread; a full
/// queue answers at once, as a <c>429</c> with its code.
/// </summary>
public sealed class SignInHardeningTests
{
    [Fact]
    public async Task UnknownIdentifier_ShouldCostOneHash_AfterStartup()
    {
        await using var host = AccountsHost.Create(identity =>
        {
            identity.Services.AddSingleton<IPasswordHasher<IdentityUserEntity>>(_ => new CountingHasher(new Argon2PasswordHasher<IdentityUserEntity>()));
            identity.AddArgon2Passwords()
                .AddUserTokens(o => o.SigningKey = AccountsHost.SigningKey)
                .AddSignIn();
        });
        var counting = (CountingHasher)host.Provider.GetRequiredService<IPasswordHasher<IdentityUserEntity>>();
        var started = await StartHostedServicesAsync(host.Provider);
        try
        {
            await WaitUntilAsync(() => counting.Hashes > 0, TimeSpan.FromSeconds(15));
            counting.Hashes.Should().Be(1, "the decoy hash is made as the host starts, off the request path");
            var verifiesBefore = counting.Verifies;

            await using var scope = host.Scope();
            var answer = await scope.ServiceProvider.GetRequiredService<SignInService>().PasswordSignInAsync("nobody", "guess");

            answer.Status.Should().Be(SignInStatus.Failed);
            counting.Hashes.Should().Be(1, "the first unknown identifier makes no hash of its own");
            (counting.Verifies - verifiesBefore).Should().Be(1, "it pays one verification, like a known account");
        }
        finally
        {
            await StopHostedServicesAsync(started);
        }
    }

    [Fact]
    public async Task PasswordSignIn_ShouldSpendOneVerification_ForAnAccountWithoutAPassword()
    {
        await using var host = AccountsHost.Create(identity =>
        {
            identity.Services.AddSingleton<IPasswordHasher<IdentityUserEntity>>(_ => new CountingHasher(new Argon2PasswordHasher<IdentityUserEntity>()));
            identity.AddArgon2Passwords()
                .AddUserTokens(o => o.SigningKey = AccountsHost.SigningKey)
                .AddSignIn();
        });
        var counting = (CountingHasher)host.Provider.GetRequiredService<IPasswordHasher<IdentityUserEntity>>();
        await host.CreateUserAsync("passwordless");
        var started = await StartHostedServicesAsync(host.Provider);
        try
        {
            await WaitUntilAsync(() => counting.Hashes > 0, TimeSpan.FromSeconds(15));
            var verifiesBefore = counting.Verifies;

            await using var scope = host.Scope();
            var answer = await scope.ServiceProvider.GetRequiredService<SignInService>().PasswordSignInAsync("passwordless", "guess");

            answer.Status.Should().Be(SignInStatus.Failed);
            (counting.Verifies - verifiesBefore).Should().Be(1, "an account without a password costs one decoy verification, like an unknown identifier");
            counting.Hashes.Should().Be(1, "the decoy is the only hash");
        }
        finally
        {
            await StopHostedServicesAsync(started);
        }
    }

    [Fact]
    public async Task ChangePassword_ShouldWaitAtTheGate_WhenEverySlotIsHeld()
    {
        const string Current = "a long current passphrase";
        var gate = new PasswordHashGate(maxConcurrentHashes: 1, maxQueuedHashes: 4, queueTimeout: TimeSpan.FromSeconds(30));
        await using var host = AccountsHost.Create(identity =>
        {
            identity.Services.AddSingleton(gate);
            identity.AddArgon2Passwords()
                .AddUserTokens(o => o.SigningKey = AccountsHost.SigningKey);
        });
        await using var scope = host.Scope();
        var passwords = scope.ServiceProvider.GetRequiredService<UserPasswordService>();
        var user = new IdentityUserEntity { UserName = "changer", Email = "changer@example.test" };
        (await passwords.CreateWithPasswordAsync(user, Current)).IsSuccess.Should().BeTrue();
        var held = await HoldInAnotherFlowAsync(gate);

        // The call must return a pending task: a verification outside the gate would block this thread at the hasher's own wait.
        Task<Core.IdentityResult>? change = null;
        await Task.Run(() => { change = passwords.ChangePasswordAsync(user, Current, "a long replacement passphrase"); }).WaitAsync(TimeSpan.FromSeconds(10));
        await WaitUntilAsync(() => gate.Queued == 1, TimeSpan.FromSeconds(10));

        gate.Queued.Should().Be(1, "the password change waits in the gate");
        change!.IsCompleted.Should().BeFalse();
        held.Dispose();
        (await change.WaitAsync(TimeSpan.FromSeconds(60))).IsSuccess.Should().BeTrue();
        gate.Queued.Should().Be(0);
    }

    [Fact]
    public async Task ChangePassword_ShouldAnswer429AtOnce_WhenTheGateQueueIsFull()
    {
        const string Current = "a long current passphrase";
        var gate = new PasswordHashGate(maxConcurrentHashes: 1, maxQueuedHashes: 0, queueTimeout: TimeSpan.FromSeconds(30));
        await using var host = AccountsHost.Create(identity =>
        {
            identity.Services.AddSingleton(gate);
            identity.AddArgon2Passwords()
                .AddUserTokens(o => o.SigningKey = AccountsHost.SigningKey);
        });
        await using var scope = host.Scope();
        var passwords = scope.ServiceProvider.GetRequiredService<UserPasswordService>();
        var user = new IdentityUserEntity { UserName = "changer", Email = "changer@example.test" };
        (await passwords.CreateWithPasswordAsync(user, Current)).IsSuccess.Should().BeTrue();
        using var held = await HoldInAnotherFlowAsync(gate);

        var refused = await Assert.ThrowsAsync<AppException>(() => passwords.ChangePasswordAsync(user, Current, "a long replacement passphrase"));

        refused.Error.Type.Should().Be(AppErrorType.TooManyRequests);
        refused.Error.Metadata![IdentityErrorCodeConstants.ProblemCodeKey].Should().Be(IdentityErrorCodeConstants.PasswordChecksBusy);
    }

    [Fact]
    public async Task PasswordSignIn_ShouldAnswer429AtOnce_WhenTheGateQueueIsFull()
    {
        var gate = new PasswordHashGate(maxConcurrentHashes: 1, maxQueuedHashes: 0, queueTimeout: TimeSpan.FromSeconds(30));
        await using var host = AccountsHost.Create(identity =>
        {
            identity.Services.AddSingleton(gate);
            identity.AddArgon2Passwords()
                .AddUserTokens(o => o.SigningKey = AccountsHost.SigningKey)
                .AddSignIn();
        });
        using var held = await HoldInAnotherFlowAsync(gate);
        await using var scope = host.Scope();
        var signIn = scope.ServiceProvider.GetRequiredService<SignInService>();

        var clock = Stopwatch.StartNew();
        var refused = await Assert.ThrowsAsync<AppException>(() => signIn.PasswordSignInAsync("nobody", "guess"));

        clock.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(10), "a full queue refuses at once, not after the 30 s wait");
        refused.Error.Type.Should().Be(AppErrorType.TooManyRequests);
        refused.Error.Metadata![IdentityErrorCodeConstants.ProblemCodeKey].Should().Be(IdentityErrorCodeConstants.PasswordChecksBusy);
    }

    [Fact]
    public async Task PasswordSignIn_ShouldHoldNoPoolThread_WhenManySignInsQueueForASlot()
    {
        ThreadPool.GetMinThreads(out var minThreads, out _);
        var burst = minThreads + 40;
        var gate = new PasswordHashGate(maxConcurrentHashes: 1, maxQueuedHashes: burst, queueTimeout: TimeSpan.FromSeconds(30));
        await using var host = AccountsHost.Create(identity =>
        {
            identity.Services.AddSingleton(gate);
            identity.AddArgon2Passwords()
                .AddUserTokens(o => o.SigningKey = AccountsHost.SigningKey)
                .AddSignIn();
        });
        var held = await HoldInAnotherFlowAsync(gate);

        var signIns = Enumerable.Range(0, burst).Select(index => Task.Run(async () =>
        {
            await using var scope = host.Scope();
            return await scope.ServiceProvider.GetRequiredService<SignInService>().PasswordSignInAsync("nobody-" + index, "guess");
        })).ToList();
        try
        {
            await WaitUntilAsync(() => gate.Queued == burst, TimeSpan.FromSeconds(20));

            gate.Queued.Should().Be(burst, "every sign-in beyond the slot waits in the gate, more of them than the pool has threads");
            signIns.Should().OnlyContain(signIn => !signIn.IsCompleted);
            (await Task.Run(() => 42).WaitAsync(TimeSpan.FromSeconds(5))).Should().Be(42, "the pool still runs other work");
        }
        finally
        {
            held.Dispose();
        }

        var answers = await Task.WhenAll(signIns).WaitAsync(TimeSpan.FromSeconds(120));
        answers.Should().OnlyContain(answer => answer.Status == SignInStatus.Failed);
    }

    [Fact]
    public async Task SignInRoute_ShouldAnswer429WithPasswordChecksBusy_WhenTheGateIsFull()
    {
        var gate = new PasswordHashGate(maxConcurrentHashes: 1, maxQueuedHashes: 0, queueTimeout: TimeSpan.FromSeconds(30));
        var database = new IdentityTestDatabase();
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.AddApiDefaults(options =>
        {
            options.EnableHttpsRedirection = false;
            options.EnableOtlpExporters = false;
            options.ExposeOpenApi = false;
            options.EnableRateLimiting = false;
        });
        database.Register(builder.Services);
        builder.Services.AddSingleton(gate);
        builder.Services.AddUserAccounts()
            .AddArgon2Passwords()
            .AddUserTokens(o => o.SigningKey = AccountsHost.SigningKey)
            .AddSignIn()
            .AddAccountEndpoints(o => o.Mode = SignUpMode.Open);
        builder.Services.AddCookieAuthentication(o => o.Mode = AuthChallengeMode.Api);
        builder.Services.AddAuthorization();
        var web = builder.Build();
        web.UseApiDefaults(pipeline =>
        {
            pipeline.UseAuthentication();
            pipeline.UseAuthorization();
        });
        web.MapGroup("/account").MapUserAccountEndpoints();
        await IdentityTestDatabase.MigrateAsync(web.Services);
        await web.StartAsync();
        try
        {
            // The host's startup warms the decoy through the same one-slot gate; hold the slot only once that hash is done.
            await web.Services.GetServices<IHostedService>().OfType<PasswordDecoyWarmup>().Single().Warming.WaitAsync(TimeSpan.FromSeconds(30));
            using var held = await HoldInAnotherFlowAsync(gate);
            using var client = web.GetTestServer().CreateClient();

            using var refused = await client.PostAsJsonAsync("/account/sign-in?useCookies=true", new { identifier = "nobody@example.test", password = "guess" });

            var body = await refused.Content.ReadAsStringAsync();
            refused.StatusCode.Should().Be(HttpStatusCode.TooManyRequests, body);
            using var problem = JsonDocument.Parse(body);
            problem.RootElement.GetProperty(IdentityErrorCodeConstants.ProblemCodeKey).GetString().Should().Be(IdentityErrorCodeConstants.PasswordChecksBusy);
        }
        finally
        {
            await web.DisposeAsync();
            await database.DisposeAsync();
        }
    }

    /// <summary>Takes a slot in a flow of its own: the gate's "flow already holds a slot" rule would otherwise let the test's own calls through.</summary>
    private static async Task<IDisposable> HoldInAnotherFlowAsync(PasswordHashGate gate)
        => await Task.Run(() => gate.EnterAsync().AsTask());

    /// <summary>Starts every hosted service the way a host does: <c>StartAsync</c>, then <c>StartedAsync</c> where the service has one.</summary>
    private static async Task<IReadOnlyList<IHostedService>> StartHostedServicesAsync(IServiceProvider provider)
    {
        var services = provider.GetServices<IHostedService>().ToList();
        foreach (var service in services)
            await service.StartAsync(CancellationToken.None);

        foreach (var service in services.OfType<IHostedLifecycleService>())
            await service.StartedAsync(CancellationToken.None);

        return services;
    }

    private static async Task StopHostedServicesAsync(IReadOnlyList<IHostedService> services)
    {
        foreach (var service in services)
            await service.StopAsync(CancellationToken.None);
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan limit)
    {
        var clock = Stopwatch.StartNew();
        while (!condition() && clock.Elapsed < limit)
            await Task.Delay(25);
    }

    /// <summary>Counts finished hashes and verifications of the hasher it wraps.</summary>
    private sealed class CountingHasher(IPasswordHasher<IdentityUserEntity> inner) : IPasswordHasher<IdentityUserEntity>
    {
        private int _hashes;
        private int _verifies;

        public int Hashes => Volatile.Read(ref _hashes);

        public int Verifies => Volatile.Read(ref _verifies);

        public string HashPassword(IdentityUserEntity user, string password)
        {
            var hash = inner.HashPassword(user, password);
            Interlocked.Increment(ref _hashes);
            return hash;
        }

        public PasswordVerificationResult VerifyHashedPassword(IdentityUserEntity user, string hashedPassword, string providedPassword)
        {
            var result = inner.VerifyHashedPassword(user, hashedPassword, providedPassword);
            Interlocked.Increment(ref _verifies);
            return result;
        }
    }
}
