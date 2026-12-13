using AwesomeAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Time.Testing;
using WoD.Sdk.Beta.Be.Foundation.Errors;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.PasswordHashing;
using WoD.Sdk.Beta.Be.Identity.PasswordHashing.Argon2;

namespace WoD.Sdk.Beta.Be.Identity.Tests.PasswordHashing;

/// <summary>The gate in front of Argon2: a few hashes at once, the rest wait without a thread, then a 429 with its code.</summary>
public sealed class PasswordHashGateTests
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task EnterAsync_ShouldQueueWithoutBlocking_WhenEverySlotIsHeld()
    {
        var gate = new PasswordHashGate(1, 4, TimeSpan.FromSeconds(30));
        using var held = await HoldInAnotherFlowAsync(gate);

        ValueTask<IDisposable> queued = default;
        var call = Task.Run(() => queued = gate.EnterAsync());
        await call.WaitAsync(Bound);

        queued.IsCompleted.Should().BeFalse("the caller is awaiting the slot");
        gate.Queued.Should().Be(1);
        held.Dispose();
        using var lease = await queued.AsTask().WaitAsync(Bound);
        gate.Queued.Should().Be(0);
    }

    [Fact]
    public async Task EnterAsync_ShouldHoldNoPoolThread_WhenManyCallersQueue()
    {
        ThreadPool.GetMinThreads(out var minThreads, out _);
        var callers = minThreads + 64;
        var gate = new PasswordHashGate(1, callers, TimeSpan.FromSeconds(15));
        var held = await HoldInAnotherFlowAsync(gate);

        var calls = Enumerable.Range(0, callers).Select(_ => Task.Run(() => gate.EnterAsync())).ToArray();
        var queued = await Task.WhenAll(calls).WaitAsync(TimeSpan.FromSeconds(10));

        queued.Should().OnlyContain(entry => !entry.IsCompleted, "more callers wait than the pool has threads, and none holds one");
        gate.Queued.Should().Be(callers);
        (await Task.Run(() => 42).WaitAsync(Bound)).Should().Be(42, "the pool still runs other work");
        held.Dispose();
        await Task.WhenAll(queued.Select(async entry =>
        {
            using var lease = await entry;
        })).WaitAsync(TimeSpan.FromSeconds(30));
        gate.Queued.Should().Be(0);
    }

    [Fact]
    public async Task EnterAsync_ShouldRefuseWith429_AfterTheQueueTimeout()
    {
        var time = new FakeTimeProvider();
        var gate = new PasswordHashGate(1, 4, TimeSpan.FromSeconds(5), time);
        using var held = await HoldInAnotherFlowAsync(gate);
        var queued = Task.Run(() => gate.EnterAsync().AsTask());
        await WaitForQueueAsync(gate, 1);

        time.Advance(TimeSpan.FromSeconds(4.9));
        queued.IsCompleted.Should().BeFalse("the wait has not run out yet");
        time.Advance(TimeSpan.FromSeconds(0.2));

        await AssertBusyAsync(() => queued);
        gate.Queued.Should().Be(0, "the refused caller leaves the queue");
    }

    [Fact]
    public async Task EnterAsync_ShouldRefuseAtOnce_WhenTheQueueIsFull()
    {
        var gate = new PasswordHashGate(1, 1, TimeSpan.FromSeconds(30));
        using var held = await HoldInAnotherFlowAsync(gate);
        var waiting = Task.Run(() => gate.EnterAsync().AsTask());
        await WaitForQueueAsync(gate, 1);

        var refused = Task.Run(() => gate.EnterAsync().AsTask());

        await AssertBusyAsync(() => refused.WaitAsync(Bound));
        waiting.IsCompleted.Should().BeFalse("the caller already queued keeps waiting");
        held.Dispose();
        using var lease = await waiting.WaitAsync(Bound);
    }

    [Fact]
    public async Task EnterAsync_ShouldRefuseAtOnce_WhenTheTimeoutIsZero()
    {
        var gate = new PasswordHashGate(1, 4, TimeSpan.Zero);
        using var held = await HoldInAnotherFlowAsync(gate);

        await AssertBusyAsync(() => Task.Run(() => gate.EnterAsync().AsTask()).WaitAsync(Bound));
    }

    [Fact]
    public async Task Lease_ShouldFreeItsSlotOnce_WhenDisposedTwice()
    {
        var gate = new PasswordHashGate(1, 4, TimeSpan.FromSeconds(30));
        var first = await HoldInAnotherFlowAsync(gate);
        first.Dispose();
        first.Dispose();

        using var second = await HoldInAnotherFlowAsync(gate);
        var third = Task.Run(() => gate.EnterAsync().AsTask());
        await WaitForQueueAsync(gate, 1);

        third.IsCompleted.Should().BeFalse("a second dispose must not free a slot that is held again");
        second.Dispose();
        using var lease = await third.WaitAsync(Bound);
    }

    [Fact]
    public async Task SyncFallback_ShouldRefuseWith429_WhenEverySlotIsHeld()
    {
        var gate = new PasswordHashGate(1, 4, TimeSpan.Zero);
        using var held = await HoldInAnotherFlowAsync(gate);

        var refused = Assert.Throws<AppException>(() => gate.Enter());

        refused.Error.Type.Should().Be(AppErrorType.TooManyRequests);
        refused.Error.Metadata![IdentityErrorCodeConstants.ProblemCodeKey].Should().Be(IdentityErrorCodeConstants.PasswordChecksBusy);
    }

    [Fact]
    public async Task Hasher_ShouldNotWaitAgain_WhenTheFlowHoldsASlot()
    {
        var gate = new PasswordHashGate(1, 0, TimeSpan.FromSeconds(30));
        var hasher = new Argon2PasswordHasher<object>(gate);

        using (await gate.EnterAsync())
        {
            var hash = hasher.HashPassword(new object(), "correct horse battery");
            hasher.VerifyHashedPassword(new object(), hash, "correct horse battery").Should().Be(PasswordVerificationResult.Success);
        }

        using var again = await gate.EnterAsync();
    }

    [Fact]
    public async Task Hasher_ShouldNotWaitAgain_WhenTheFlowWaitedForItsSlot()
    {
        var gate = new PasswordHashGate(1, 4, TimeSpan.FromSeconds(30));
        var hasher = new Argon2PasswordHasher<object>(gate);
        var held = await HoldInAnotherFlowAsync(gate);
        var flow = Task.Run(async () =>
        {
            using (await gate.EnterAsync())
                return hasher.HashPassword(new object(), "correct horse battery");
        });
        await WaitForQueueAsync(gate, 1);

        held.Dispose();

        (await flow.WaitAsync(TimeSpan.FromSeconds(20))).Should().StartWith("$argon2id$", "the slot it waited for covers the hash, which asks for no second slot");
    }

    [Fact]
    public async Task EnterAsync_ShouldThrowOperationCanceled_AndLeaveTheQueue_WhenTheCallerCancels()
    {
        var gate = new PasswordHashGate(1, 4, TimeSpan.FromSeconds(30));
        var held = await HoldInAnotherFlowAsync(gate);
        using var cancel = new CancellationTokenSource();
        var waiting = Task.Run(() => gate.EnterAsync(cancel.Token).AsTask());
        await WaitForQueueAsync(gate, 1);

        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting.WaitAsync(Bound));
        gate.Queued.Should().Be(0, "the cancelled caller leaves the queue");
        held.Dispose();
        using var free = await HoldInAnotherFlowAsync(gate).WaitAsync(Bound);
    }

    [Fact]
    public async Task EnterAsync_ShouldFreeItsQueuePlace_WhenAQueuedCallerCancels()
    {
        var gate = new PasswordHashGate(1, 1, TimeSpan.FromSeconds(30));
        var held = await HoldInAnotherFlowAsync(gate);
        using var cancel = new CancellationTokenSource();
        var cancelled = Task.Run(() => gate.EnterAsync(cancel.Token).AsTask());
        await WaitForQueueAsync(gate, 1);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled.WaitAsync(Bound));

        var next = Task.Run(() => gate.EnterAsync().AsTask());
        await Task.WhenAny(next, Task.Delay(500));

        next.IsCompleted.Should().BeFalse("the place the cancelled caller left is free for the next one, which waits instead of a 429");
        gate.Queued.Should().Be(1);
        held.Dispose();
        using var lease = await next.WaitAsync(Bound);
    }

    [Fact]
    public async Task EnterAsync_ShouldTakeNoSlot_WhenTheTokenIsAlreadyCancelled()
    {
        var gate = new PasswordHashGate(1, 0, TimeSpan.FromSeconds(30));
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Task.Run(() => gate.EnterAsync(cancel.Token).AsTask()).WaitAsync(Bound));

        gate.Queued.Should().Be(0);
        using var free = await HoldInAnotherFlowAsync(gate).WaitAsync(Bound);
    }

    [Fact]
    public async Task EnterAsync_ShouldPassAtOnceWithoutASecondSlot_WhenTheFlowHoldsASlot()
    {
        var gate = new PasswordHashGate(1, 0, TimeSpan.FromSeconds(30));

        using (await gate.EnterAsync())
        {
            using (await gate.EnterAsync().AsTask().WaitAsync(Bound))
                PasswordHashGate.IsHeld.Should().BeTrue();

            PasswordHashGate.IsHeld.Should().BeTrue("the nested lease frees nothing: the outer one still holds the slot");
        }

        using var free = await HoldInAnotherFlowAsync(gate).WaitAsync(Bound);
    }

    [Fact]
    public async Task Lease_ShouldClearTheFlowMark_WhenDisposed()
    {
        var gate = new PasswordHashGate(1, 4, TimeSpan.FromSeconds(30));
        using (await gate.EnterAsync())
            PasswordHashGate.IsHeld.Should().BeTrue();

        PasswordHashGate.IsHeld.Should().BeFalse("the slot is freed, so the flow no longer holds one");
        var held = await HoldInAnotherFlowAsync(gate);
        var next = gate.EnterAsync();

        next.IsCompleted.Should().BeFalse("the next unrelated hash of the same flow waits for a slot again");
        gate.Queued.Should().Be(1);
        held.Dispose();
        using var lease = await next.AsTask().WaitAsync(Bound);
    }

    [Fact]
    public async Task SyncFallback_ShouldRefuseAtOnce_WhenTheQueueIsFull()
    {
        var gate = new PasswordHashGate(1, 1, TimeSpan.FromSeconds(10));
        var held = await HoldInAnotherFlowAsync(gate);
        var waiting = Task.Run(() => gate.Enter());
        await WaitForQueueAsync(gate, 1);

        var refused = await Assert.ThrowsAsync<AppException>(() => Task.Run(() => gate.Enter()).WaitAsync(Bound));

        refused.Error.Type.Should().Be(AppErrorType.TooManyRequests);
        refused.Error.Metadata![IdentityErrorCodeConstants.ProblemCodeKey].Should().Be(IdentityErrorCodeConstants.PasswordChecksBusy);
        waiting.IsCompleted.Should().BeFalse("the caller already queued keeps waiting");
        held.Dispose();
        using var lease = await waiting.WaitAsync(Bound);
        gate.Queued.Should().Be(0);
    }

    [Fact]
    public void PasswordChecksBusy_ShouldHaveRussianAndUzbekTexts()
    {
        foreach (var culture in new[] { "ru", "uz" })
            IdentityErrorTextConstants.Messages[culture].Should().ContainKey(IdentityErrorCodeConstants.PasswordChecksBusy);
    }

    /// <summary>Takes a slot in a flow of its own: the gate lets a flow that holds a slot through, so the test's own calls would pass.</summary>
    private static async Task<IDisposable> HoldInAnotherFlowAsync(PasswordHashGate gate)
        => await Task.Run(() => gate.EnterAsync().AsTask());

    private static async Task WaitForQueueAsync(PasswordHashGate gate, int queued)
    {
        var limit = DateTime.UtcNow + Bound;
        while (gate.Queued != queued && DateTime.UtcNow < limit)
            await Task.Delay(5);

        gate.Queued.Should().Be(queued);
    }

    private static async Task AssertBusyAsync(Func<Task> act)
    {
        var refused = await Assert.ThrowsAsync<AppException>(act);

        refused.Error.Type.Should().Be(AppErrorType.TooManyRequests);
        refused.Error.Metadata![IdentityErrorCodeConstants.ProblemCodeKey].Should().Be(IdentityErrorCodeConstants.PasswordChecksBusy);
        refused.Error.Metadata["retryAfter"].Should().Be("5");
    }
}
