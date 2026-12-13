using WoD.Sdk.Beta.Be.Foundation.Errors;
using WoD.Sdk.Beta.Be.Identity.Core;

namespace WoD.Sdk.Beta.Be.Identity.PasswordHashing;

/// <summary>Admits at most a few password hashes at once per process; the rest wait without holding a thread, then fail with a 429.</summary>
/// <remarks>
///   - one singleton per process: every hash holds about 19 MiB while it runs, so the slots bound the memory a burst of
///     sign-ins can take, whichever path hashes
///   - <see cref="EnterAsync"/> is the path of the password flows: a caller beyond the slots awaits one, up to the queue
///     timeout, and holds no thread; a full queue (<see cref="DefaultMaxQueuedHashes"/> waiters) or a wait that runs out is
///     refused with a <c>429</c> application error carrying the <c>PasswordChecksBusy</c> identity code
///   - the flow that holds a slot is remembered (an <see cref="AsyncLocal{T}"/> reference the call plants before it
///     awaits), so the hasher, entered synchronously by the same flow, does not wait for a second slot; a nested
///     <see cref="EnterAsync"/> of such a flow passes at once; work the flow starts while it holds the slot is covered by it
///   - a direct caller of the synchronous hasher takes a slot through <c>Enter</c>, which blocks its own thread up to the
///     same timeout
/// </remarks>
public sealed class PasswordHashGate
{
    /// <summary>The hashes that run at once by default; four hold about 76 MiB.</summary>
    public const int DefaultMaxConcurrentHashes = 4;

    /// <summary>The callers that wait for a slot at once by default; the next one is refused.</summary>
    public const int DefaultMaxQueuedHashes = 64;

    /// <summary>How long a caller waits for a slot by default before it is refused.</summary>
    public static readonly TimeSpan DefaultQueueTimeout = TimeSpan.FromSeconds(5);

    /// <summary>What the 429 tells a client to wait, in seconds: about one queue timeout.</summary>
    private const string RetryAfterSeconds = "5";

    private static readonly AsyncLocal<Hold?> s_flow = new();
    private static readonly IDisposable Nested = new NestedLease();

    private readonly SemaphoreSlim _slots;
    private readonly int _maxQueued;
    private readonly TimeSpan _queueTimeout;
    private readonly TimeProvider _time;
    private int _queued;

    /// <summary>Create the gate with <see cref="DefaultMaxConcurrentHashes"/> slots, <see cref="DefaultMaxQueuedHashes"/> waiters and <see cref="DefaultQueueTimeout"/>.</summary>
    public PasswordHashGate()
        : this(DefaultMaxConcurrentHashes, DefaultMaxQueuedHashes, DefaultQueueTimeout)
    {
    }

    /// <summary>Create the gate with its own limits.</summary>
    /// <param name="maxConcurrentHashes">The hashes that run at once; at least 1.</param>
    /// <param name="maxQueuedHashes">The callers that wait for a slot at once; the next is refused; zero refuses whenever every slot is held.</param>
    /// <param name="queueTimeout">How long a caller waits for a slot; zero refuses whenever every slot is held.</param>
    /// <param name="time">The clock the wait runs on; the system clock when null.</param>
    public PasswordHashGate(int maxConcurrentHashes, int maxQueuedHashes, TimeSpan queueTimeout, TimeProvider? time = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxConcurrentHashes, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxQueuedHashes, 0);
        ArgumentOutOfRangeException.ThrowIfLessThan(queueTimeout, TimeSpan.Zero);
        _slots = new SemaphoreSlim(maxConcurrentHashes, maxConcurrentHashes);
        _maxQueued = maxQueuedHashes;
        _queueTimeout = queueTimeout;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>Whether the current flow already holds a slot, so the hasher does not wait again.</summary>
    internal static bool IsHeld => s_flow.Value is { IsHeld: true };

    /// <summary>The callers waiting for a slot now.</summary>
    internal int Queued => Volatile.Read(ref _queued);

    /// <summary>Wait for a slot; dispose the lease to free it.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <exception cref="AppException">429 <c>PasswordChecksBusy</c>: the queue is full or the wait ran out.</exception>
    public ValueTask<IDisposable> EnterAsync(CancellationToken cancellationToken = default)
    {
        // Not async: the flow's reference is planted in the caller's own context, so it survives the caller's await.
        if (IsHeld)
            return new ValueTask<IDisposable>(Nested);

        var hold = new Hold();
        s_flow.Value = hold;
        return AcquireAsync(hold, cancellationToken);
    }

    /// <summary>The synchronous fallback for direct hasher callers; same slots, same refusals.</summary>
    internal IDisposable Enter()
    {
        if (_slots.Wait(TimeSpan.Zero))
            return new Lease(this, null);

        if (_queueTimeout <= TimeSpan.Zero || Interlocked.Increment(ref _queued) > _maxQueued)
        {
            if (_queueTimeout > TimeSpan.Zero)
                Interlocked.Decrement(ref _queued);

            throw Busy();
        }

        try
        {
            // The one blocking wait: a direct caller of the synchronous hasher has no async path to use.
            if (!_slots.Wait(_queueTimeout))
                throw Busy();
        }
        finally
        {
            Interlocked.Decrement(ref _queued);
        }

        return new Lease(this, null);
    }

    private async ValueTask<IDisposable> AcquireAsync(Hold hold, CancellationToken cancellationToken)
    {
        if (await _slots.WaitAsync(TimeSpan.Zero, cancellationToken).ConfigureAwait(false))
            return Take(hold);

        if (_queueTimeout <= TimeSpan.Zero || Interlocked.Increment(ref _queued) > _maxQueued)
        {
            if (_queueTimeout > TimeSpan.Zero)
                Interlocked.Decrement(ref _queued);

            throw Busy();
        }

        try
        {
            using var timeout = new CancellationTokenSource(_queueTimeout, _time);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
            try
            {
                await _slots.WaitAsync(linked.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                throw Busy();
            }
        }
        finally
        {
            Interlocked.Decrement(ref _queued);
        }

        return Take(hold);
    }

    private Lease Take(Hold hold)
    {
        hold.IsHeld = true;
        return new Lease(this, hold);
    }

    private AppException Busy()
        => IdentityErrors.Of(
            AppErrorType.TooManyRequests,
            "Too many passwords are being checked at once; try again in a moment.",
            IdentityErrorCodeConstants.PasswordChecksBusy,
            metadata: new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["retryAfter"] = RetryAfterSeconds,
            }).ToException();

    /// <summary>The flow's mark: shared by reference through every context the flow runs in, set once the slot is taken.</summary>
    private sealed class Hold
    {
        public volatile bool IsHeld;
    }

    private sealed class Lease(PasswordHashGate gate, Hold? hold) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) != 0)
                return;

            if (hold is not null)
                hold.IsHeld = false;

            gate._slots.Release();
        }
    }

    private sealed class NestedLease : IDisposable
    {
        public void Dispose()
        {
        }
    }
}
