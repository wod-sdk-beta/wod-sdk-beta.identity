using System.Collections.Concurrent;
using WoD.Sdk.Beta.Be.Jobs.Core.PersonOperations;

namespace WoD.Sdk.Beta.Be.Identity.Tests.Signals;

/// <summary>Keeps the signals the tracker handed to the relay, in place of the one that reaches the other replicas.</summary>
internal sealed class RecordingRelay : IPersonOperationSignalRelay
{
    public ConcurrentQueue<PersonOperationSignal> Signals { get; } = new();

    public ValueTask SendAsync(PersonOperationSignal signal, CancellationToken cancellationToken = default)
    {
        Signals.Enqueue(signal);
        return ValueTask.CompletedTask;
    }
}
