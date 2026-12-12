using System.Collections.Concurrent;
using WoD.Sdk.Beta.Be.Jobs.Core.PersonOperations;

namespace WoD.Sdk.Beta.Be.Identity.Tests.Signals;

/// <summary>A relay that fails late, after the tracker has applied the signal here.</summary>
internal sealed class FailingRelay : IPersonOperationSignalRelay
{
    public const string Failure = "The relay is down.";

    public ConcurrentQueue<PersonOperationSignal> Signals { get; } = new();

    public async ValueTask SendAsync(PersonOperationSignal signal, CancellationToken cancellationToken = default)
    {
        Signals.Enqueue(signal);
        await Task.Yield();
        throw new InvalidOperationException(Failure);
    }
}
