using System.Collections.Concurrent;
using WoD.Sdk.Beta.Be.Jobs.Core.PersonOperations;

namespace WoD.Sdk.Beta.Be.Identity.Tests.Signals;

/// <summary>A relay that completes late: <see cref="SendAsync"/> stays pending until the test calls <see cref="Release"/>.</summary>
internal sealed class GatedRelay : IPersonOperationSignalRelay
{
    private readonly TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public ConcurrentQueue<PersonOperationSignal> Signals { get; } = new();

    public ValueTask SendAsync(PersonOperationSignal signal, CancellationToken cancellationToken = default)
    {
        Signals.Enqueue(signal);
        return new ValueTask(_gate.Task);
    }

    /// <summary>Lets every pending and later send complete.</summary>
    public void Release() => _gate.TrySetResult();
}
