using AwesomeAssertions;
using Microsoft.AspNetCore.Identity;
using WoD.Sdk.Beta.Be.Foundation.Errors;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.PasswordHashing;
using WoD.Sdk.Beta.Be.Identity.PasswordHashing.Argon2;

namespace WoD.Sdk.Beta.Be.Identity.Tests.PasswordHashing;

/// <summary>The decoy hash an unknown identifier is verified against: made once at startup, verified through the gate.</summary>
public sealed class PasswordDecoyTests
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task WarmAsync_ShouldHashOnce_AndEveryVerifyShouldReuseIt()
    {
        var hasher = new FakeHasher();
        var decoy = new PasswordDecoy(hasher, new PasswordHashGate());

        await decoy.WarmAsync(CancellationToken.None);
        await decoy.VerifyAsync("one", CancellationToken.None);
        await decoy.VerifyAsync("two", CancellationToken.None);

        hasher.Hashes.Should().Be(1);
        hasher.Verifies.Should().Be(2);
        decoy.IsWarm.Should().BeTrue();
    }

    [Fact]
    public async Task VerifyAsync_ShouldHashOnce_WhenTheDecoyWasNeverWarmed()
    {
        var hasher = new FakeHasher();
        var decoy = new PasswordDecoy(hasher, new PasswordHashGate());

        await Task.WhenAll(Enumerable.Range(0, 8).Select(index => Task.Run(() => decoy.VerifyAsync("pw-" + index, CancellationToken.None))));

        hasher.Hashes.Should().Be(1, "concurrent first requests share one decoy hash");
        hasher.Verifies.Should().Be(8);
    }

    [Fact]
    public async Task WarmAsync_ShouldNotCacheAFailure_SoTheNextCallTriesAgain()
    {
        var hasher = new FakeHasher { FailHashes = 1 };
        var decoy = new PasswordDecoy(hasher, new PasswordHashGate());

        await Assert.ThrowsAsync<InvalidOperationException>(() => decoy.WarmAsync(CancellationToken.None));
        decoy.IsWarm.Should().BeFalse();
        await decoy.WarmAsync(CancellationToken.None);

        decoy.IsWarm.Should().BeTrue();
    }

    [Fact]
    public async Task WarmAsync_ShouldNotCacheARefusal_SoTheNextRequestHashesTheDecoy()
    {
        var gate = new PasswordHashGate(1, 0, TimeSpan.FromSeconds(30));
        var hasher = new FakeHasher();
        var decoy = new PasswordDecoy(hasher, gate);
        var held = await Task.Run(() => gate.EnterAsync().AsTask());

        var refused = await Assert.ThrowsAsync<AppException>(() => decoy.WarmAsync(CancellationToken.None));
        refused.Error.Type.Should().Be(AppErrorType.TooManyRequests);
        decoy.IsWarm.Should().BeFalse("a refused warm-up is not remembered");
        hasher.Hashes.Should().Be(0);
        held.Dispose();

        await decoy.VerifyAsync("pw", CancellationToken.None);

        decoy.IsWarm.Should().BeTrue();
        hasher.Hashes.Should().Be(1, "the next request made the hash");
    }

    [Fact]
    public async Task WarmAsync_ShouldHoldASlot_WhileItHashes()
    {
        var gate = new PasswordHashGate(1, 0, TimeSpan.FromSeconds(30));
        using var release = new ManualResetEventSlim();
        var hasher = new FakeHasher { HashBlock = release, HashEntered = new ManualResetEventSlim() };
        var decoy = new PasswordDecoy(hasher, gate);

        var warm = Task.Run(() => decoy.WarmAsync(CancellationToken.None));
        (await Task.Run(() => hasher.HashEntered.Wait(Bound))).Should().BeTrue("the warm-up reached the hasher");

        var refused = await Assert.ThrowsAsync<AppException>(() => Task.Run(() => gate.EnterAsync().AsTask()).WaitAsync(Bound));
        refused.Error.Type.Should().Be(AppErrorType.TooManyRequests, "the warm-up holds the only slot while it hashes");
        release.Set();
        await warm.WaitAsync(TimeSpan.FromSeconds(20));

        using var free = await Task.Run(() => gate.EnterAsync().AsTask()).WaitAsync(Bound);
        decoy.IsWarm.Should().BeTrue();
    }

    [Fact]
    public async Task VerifyAsync_ShouldReleaseTheSlot_WhenTheHasherThrows()
    {
        var gate = new PasswordHashGate(1, 0, TimeSpan.FromSeconds(30));
        var hasher = new FakeHasher { FailVerifies = 1 };
        var decoy = new PasswordDecoy(hasher, gate);

        await Assert.ThrowsAsync<InvalidOperationException>(() => decoy.VerifyAsync("pw", CancellationToken.None));

        using var free = await Task.Run(() => gate.EnterAsync().AsTask()).WaitAsync(Bound);
    }

    [Fact]
    public async Task StartedAsync_ShouldReturnAtOnce_WhileTheDecoyIsStillHashing()
    {
        using var release = new ManualResetEventSlim();
        var hasher = new FakeHasher { HashBlock = release };
        var decoy = new PasswordDecoy(hasher, new PasswordHashGate());
        var warmup = new PasswordDecoyWarmup(decoy);

        await Task.Run(() => warmup.StartedAsync(CancellationToken.None)).WaitAsync(Bound);

        decoy.IsWarm.Should().BeFalse("the hash runs off the boot path and is still blocked");
        release.Set();
        await warmup.Warming.WaitAsync(TimeSpan.FromSeconds(20));
        decoy.IsWarm.Should().BeTrue();
    }

    [Fact]
    public async Task StartedAsync_ShouldWarmTheDecoy()
    {
        var hasher = new FakeHasher();
        var decoy = new PasswordDecoy(hasher, new PasswordHashGate());
        var warmup = new PasswordDecoyWarmup(decoy);

        await warmup.StartedAsync(CancellationToken.None);
        await warmup.Warming.WaitAsync(Bound);

        hasher.Hashes.Should().Be(1);
        decoy.IsWarm.Should().BeTrue();
    }

    [Fact]
    public async Task Warm_ShouldNotStall_WhenColdStartRequestsHoldEverySlot()
    {
        // A cold decoy, the warm-up inside the (slow) hasher, then requests that take every slot and wait for the decoy.
        // One lock order, slot then decoy lock: the warm-up holds a slot too, so it never waits for one while it holds the
        // decoy lock the slot holders wait for. The gate timeout is the stall the warm-up must not run into.
        var timeout = TimeSpan.FromSeconds(4);
        var gate = new PasswordHashGate(2, 8, timeout);
        var hasher = new SlowGatedHasher(new Argon2PasswordHasher<IdentityUserEntity>(gate));
        var decoy = new PasswordDecoy(hasher, gate);

        var warm = Task.Run(() => decoy.WarmAsync(CancellationToken.None));
        (await Task.Run(() => hasher.Entered.Wait(Bound))).Should().BeTrue("the warm-up reached the hasher");
        var requests = Enumerable.Range(0, 4).Select(index => Task.Run(() => decoy.VerifyAsync("pw-" + index, CancellationToken.None))).ToArray();
        await WaitForQueueAtLeastAsync(gate, 2);
        hasher.Proceed.Set();

        await warm.WaitAsync(TimeSpan.FromSeconds(2));
        await Task.WhenAll(requests).WaitAsync(Bound);
        hasher.Hashes.Should().Be(1);
        decoy.IsWarm.Should().BeTrue();
    }

    [Fact]
    public async Task VerifyAsync_ShouldHashOnce_WhenFirstCallersRaceInsideASlowHasher()
    {
        var gate = new PasswordHashGate(4, 8, TimeSpan.FromSeconds(30));
        using var release = new ManualResetEventSlim();
        var hasher = new FakeHasher { HashBlock = release, HashEntered = new ManualResetEventSlim() };
        var decoy = new PasswordDecoy(hasher, gate);

        var calls = Enumerable.Range(0, 8).Select(index => Task.Run(() => decoy.VerifyAsync("pw-" + index, CancellationToken.None))).ToArray();
        await WaitForQueueAtLeastAsync(gate, 4);
        (await Task.Run(() => hasher.HashEntered.Wait(Bound))).Should().BeTrue();
        await Task.Delay(250);

        hasher.HashEntries.Should().Be(1, "four callers hold a slot and wait for the decoy, one hashes under the lock");
        release.Set();
        await Task.WhenAll(calls).WaitAsync(Bound);
        hasher.Hashes.Should().Be(1);
        hasher.Verifies.Should().Be(8);
    }

    [Fact]
    public async Task VerifyAsync_ShouldWaitAtTheGate_WhenEverySlotIsHeld()
    {
        var gate = new PasswordHashGate(1, 4, TimeSpan.FromSeconds(30));
        var hasher = new FakeHasher();
        var decoy = new PasswordDecoy(hasher, gate);
        await decoy.WarmAsync(CancellationToken.None);
        var held = await Task.Run(() => gate.EnterAsync().AsTask());

        var verify = Task.Run(() => decoy.VerifyAsync("pw", CancellationToken.None));
        await WaitForQueueAtLeastAsync(gate, 1);

        verify.IsCompleted.Should().BeFalse("the verification waits for a slot like a real one");
        hasher.Verifies.Should().Be(0);
        held.Dispose();
        await verify.WaitAsync(Bound);
        hasher.Verifies.Should().Be(1);
    }

    [Fact]
    public async Task VerifyAsync_ShouldAnswer429_WhenTheGateRefusesTheWait()
    {
        var gate = new PasswordHashGate(1, 0, TimeSpan.FromSeconds(30));
        var hasher = new FakeHasher();
        var decoy = new PasswordDecoy(hasher, gate);
        await decoy.WarmAsync(CancellationToken.None);
        using var held = await Task.Run(() => gate.EnterAsync().AsTask());

        var refused = await Assert.ThrowsAsync<AppException>(() => decoy.VerifyAsync("pw", CancellationToken.None));

        refused.Error.Type.Should().Be(AppErrorType.TooManyRequests);
        hasher.Verifies.Should().Be(0);
    }

    private static async Task WaitForQueueAtLeastAsync(PasswordHashGate gate, int queued)
    {
        var limit = DateTime.UtcNow + Bound;
        while (gate.Queued < queued && DateTime.UtcNow < limit)
            await Task.Delay(5);

        gate.Queued.Should().BeGreaterThanOrEqualTo(queued, "every slot is taken once callers queue");
    }

    /// <summary>A real hasher behind a pause before each hash: it asks the gate for a slot the way the production one does, once released.</summary>
    private sealed class SlowGatedHasher(IPasswordHasher<IdentityUserEntity> inner) : IPasswordHasher<IdentityUserEntity>
    {
        private int _hashes;

        public ManualResetEventSlim Entered { get; } = new();

        public ManualResetEventSlim Proceed { get; } = new();

        public int Hashes => Volatile.Read(ref _hashes);

        public string HashPassword(IdentityUserEntity user, string password)
        {
            Entered.Set();
            Proceed.Wait(TimeSpan.FromSeconds(30));
            var hash = inner.HashPassword(user, password);
            Interlocked.Increment(ref _hashes);
            return hash;
        }

        public PasswordVerificationResult VerifyHashedPassword(IdentityUserEntity user, string hashedPassword, string providedPassword)
            => PasswordVerificationResult.Failed;
    }

    private sealed class FakeHasher : IPasswordHasher<IdentityUserEntity>
    {
        private int _hashes;
        private int _hashEntries;
        private int _verifies;

        public int Hashes => Volatile.Read(ref _hashes);

        public int Verifies => Volatile.Read(ref _verifies);

        public int FailHashes;

        public int FailVerifies { get; set; }

        public ManualResetEventSlim? HashBlock { get; init; }

        public ManualResetEventSlim? HashEntered { get; init; }

        public int HashEntries => Volatile.Read(ref _hashEntries);

        public string HashPassword(IdentityUserEntity user, string password)
        {
            Interlocked.Increment(ref _hashEntries);
            HashEntered?.Set();
            HashBlock?.Wait(TimeSpan.FromSeconds(30));
            if (Interlocked.Decrement(ref FailHashes) >= 0)
                throw new InvalidOperationException("hash failed");

            Interlocked.Increment(ref _hashes);
            return "decoy-hash";
        }

        public PasswordVerificationResult VerifyHashedPassword(IdentityUserEntity user, string hashedPassword, string providedPassword)
        {
            if (FailVerifies > 0)
            {
                FailVerifies--;
                throw new InvalidOperationException("verify failed");
            }

            Interlocked.Increment(ref _verifies);
            return PasswordVerificationResult.Failed;
        }
    }
}
