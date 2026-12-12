using WoD.Sdk.Beta.Be.Identity.Core.Signals;
using WoD.Sdk.Beta.Be.Messaging;
using WoD.Sdk.Beta.Be.Messaging.Buses;
using WoD.Sdk.Beta.Be.Messaging.Models;

namespace WoD.Sdk.Beta.Be.Identity.Tests.Signals;

/// <summary>Builds the context the bus hands a handler, to call a handler without the bus and the receiver route.</summary>
internal static class SignalContexts
{
    public static EventContext<SessionEndedEvent> SessionEnded(string sessionId, string subject)
        => Of(new SessionEndedEvent { SessionId = sessionId, Subject = subject, At = DateTimeOffset.UtcNow });

    public static EventContext<AccessChangedEvent> AccessChanged(string subject, string organizationId, AccessChangeKind kind)
        => Of(new AccessChangedEvent { Subject = subject, OrganizationId = organizationId, Kind = kind, At = DateTimeOffset.UtcNow });

    private static EventContext<TEvent> Of<TEvent>(TEvent signal)
        where TEvent : class, IEvent
        => new(signal, new EventEnvelopeModel { MessageId = Guid.NewGuid().ToString("N"), Body = signal, BodyType = typeof(TEvent) }, new IdleBus());

    /// <summary>A bus that takes nothing: the handlers under test publish nothing.</summary>
    private sealed class IdleBus : IEventBus
    {
        public ValueTask PublishAsync<TEvent>(TEvent @event, PublishOptions? options = null, CancellationToken cancellationToken = default)
            where TEvent : class, IEvent
            => ValueTask.CompletedTask;

        public ValueTask SendAsync<TEvent>(string destination, TEvent @event, SendOptions? options = null, CancellationToken cancellationToken = default)
            where TEvent : class, IEvent
            => ValueTask.CompletedTask;
    }
}
