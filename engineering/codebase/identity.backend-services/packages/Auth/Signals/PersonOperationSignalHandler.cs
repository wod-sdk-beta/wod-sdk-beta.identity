using WoD.Sdk.Beta.Be.Identity.Core.Signals;
using WoD.Sdk.Beta.Be.Jobs.Core.PersonOperations;
using WoD.Sdk.Beta.Be.Messaging;

namespace WoD.Sdk.Beta.Be.Identity.Signals;

/// <summary>
/// Bridges signals to the person operations running here. The kinds carry the meaning: a role change continues, so
/// <see cref="AccessChangeKind.Changed"/> reaches no operation; access loss cancels. A signal is at-least-once, and a repeat cancels nothing new.
/// </summary>
/// <remarks>The tracker cancels here first, then relays to the other replicas; a failed relay throws out of the handler to the bus.</remarks>
/// <param name="tracker">The tracker; null on a host without <c>AddPersonOperations</c>.</param>
internal sealed class PersonOperationSignalHandler(IPersonOperationTracker? tracker = null) : IEventHandler<SessionEndedEvent>, IEventHandler<AccessChangedEvent>
{
    /// <inheritdoc />
    public async ValueTask HandleAsync(EventContext<SessionEndedEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (tracker is not null)
            await tracker.SessionEndedAsync(context.Event.SessionId, context.Event.Subject, cancellationToken);
    }

    /// <inheritdoc />
    public async ValueTask HandleAsync(EventContext<AccessChangedEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (tracker is not null && context.Event.Kind == AccessChangeKind.Removed)
            await tracker.AccessLostAsync(context.Event.Subject, context.Event.OrganizationId, cancellationToken);
    }
}
