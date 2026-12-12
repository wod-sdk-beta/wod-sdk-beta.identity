using System.Net;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;
using WoD.Sdk.Beta.Be.Identity.Core.Signals;
using WoD.Sdk.Beta.Be.Identity.Jwt;
using WoD.Sdk.Beta.Be.Identity.Signals;
using WoD.Sdk.Beta.Be.Identity.Tests.Jwt;
using WoD.Sdk.Beta.Be.Jobs.Core.PersonOperations;
using WoD.Sdk.Beta.Be.Messaging;

namespace WoD.Sdk.Beta.Be.Identity.Tests.Signals;

/// <summary>
/// Long operations hearing signals: a role change and a sign-out let background work continue, access loss cancels it. The handler calls the
/// tracker's async methods, which cancel here and then hand the signal to the relay that reaches the other replicas; it awaits them, so a
/// late relay holds the handler and a failed one throws out of it with the local cancel standing.
/// </summary>
public sealed class PersonOperationBridgeTests
{
    private const string Issuer = "https://id.example.test/";
    private const string Target = "https://jobs.example.test/signals/identity";
    private const string Route = "/signals/identity";

    private readonly RsaSecurityKey _key = SignedTokens.NewKey();
    private readonly SignalCapture _capture = new();
    private readonly RecordingRelay _relay = new();
    private IServiceProvider _provider = null!;

    private SignalRequests Signals => new(_key, Issuer, Target, Route);

    private IPersonOperationTracker Tracker => _provider.GetRequiredService<IPersonOperationTracker>();

    [Fact]
    public async Task SignOut_ShouldLetBackgroundWorkContinue_AndCancelWorkTiedToTheSession()
    {
        await using var host = await StartAsync(tracked: true);
        using var background = Tracker.Begin(new PersonOperationDeclaration { Name = "export", Subject = "person-1" });
        using var live = Tracker.Begin(new PersonOperationDeclaration { Name = "stream", Subject = "person-1", SessionId = "sid-1" });

        await SendAsync(host, Signals.SessionEnded("sid-1", "person-1"));

        background.CancellationToken.IsCancellationRequested.Should().BeFalse();
        live.CancellationToken.IsCancellationRequested.Should().BeTrue();
        live.CancelReason.Should().Be(PersonOperationCancelReasonConstants.SessionEnded);
    }

    [Fact]
    public async Task Removed_ShouldCancelThePersonsWorkInThatOrganization_AndNoOthers()
    {
        await using var host = await StartAsync(tracked: true);
        using var inOrganization = Tracker.Begin(new PersonOperationDeclaration { Name = "export", Subject = "person-1", OrganizationId = "org-1" });
        using var elsewhere = Tracker.Begin(new PersonOperationDeclaration { Name = "export", Subject = "person-1", OrganizationId = "org-2" });
        using var someoneElse = Tracker.Begin(new PersonOperationDeclaration { Name = "export", Subject = "person-2", OrganizationId = "org-1" });

        await SendAsync(host, Signals.AccessChanged("person-1", "org-1", AccessChangeKind.Removed));

        inOrganization.CancellationToken.IsCancellationRequested.Should().BeTrue();
        inOrganization.CancelReason.Should().Be(PersonOperationCancelReasonConstants.AccessLost);
        elsewhere.CancellationToken.IsCancellationRequested.Should().BeFalse();
        someoneElse.CancellationToken.IsCancellationRequested.Should().BeFalse();
    }

    [Fact]
    public async Task Changed_ShouldLetTheWorkContinue()
    {
        await using var host = await StartAsync(tracked: true);
        using var work = Tracker.Begin(new PersonOperationDeclaration { Name = "export", Subject = "person-1", OrganizationId = "org-1" });

        await SendAsync(host, Signals.AccessChanged("person-1", "org-1", AccessChangeKind.Changed));

        work.CancellationToken.IsCancellationRequested.Should().BeFalse("a role change continues");
    }

    [Fact]
    public async Task SignOut_ShouldCancelThroughTheAsyncTracker_AndRelayTheSignalOnce()
    {
        await using var host = await StartAsync(tracked: true);
        using var live = Tracker.Begin(new PersonOperationDeclaration { Name = "stream", Subject = "person-1", SessionId = "sid-1" });

        await SendAsync(host, Signals.SessionEnded("sid-1", "person-1"));

        live.CancelReason.Should().Be(PersonOperationCancelReasonConstants.SessionEnded);
        var relayed = _relay.Signals.Should().ContainSingle("the tracker relays what it applied here, after the cancel").Subject;
        relayed.Reason.Should().Be(PersonOperationCancelReasonConstants.SessionEnded);
        relayed.Subject.Should().Be("person-1");
        relayed.SessionId.Should().Be("sid-1");
    }

    [Fact]
    public async Task AccessSignals_ShouldRelayOnlyRemoval()
    {
        await using var host = await StartAsync(tracked: true);

        await SendAsync(host, Signals.AccessChanged("person-1", "org-1", AccessChangeKind.Changed));
        _relay.Signals.Should().BeEmpty("a role change reaches no operation, so nothing is relayed");

        await SendAsync(host, Signals.AccessChanged("person-1", "org-1", AccessChangeKind.Removed));
        var relayed = _relay.Signals.Should().ContainSingle().Subject;
        relayed.Reason.Should().Be(PersonOperationCancelReasonConstants.AccessLost);
        relayed.Subject.Should().Be("person-1");
        relayed.OrganizationId.Should().Be("org-1");
    }

    [Fact]
    public async Task SignOut_ShouldWaitForALateRelay_AfterTheLocalCancel()
    {
        var relay = new GatedRelay();
        await using var provider = ProviderWith(relay);
        var tracker = provider.GetRequiredService<IPersonOperationTracker>();
        using var live = tracker.Begin(new PersonOperationDeclaration { Name = "stream", Subject = "person-1", SessionId = "sid-1" });

        var handling = new PersonOperationSignalHandler(tracker).HandleAsync(SignalContexts.SessionEnded("sid-1", "person-1"), CancellationToken.None).AsTask();

        live.CancelReason.Should().Be(PersonOperationCancelReasonConstants.SessionEnded, "the tracker cancels here before it relays");
        relay.Signals.Should().ContainSingle("the handler reached the relay");
        handling.IsCompleted.Should().BeFalse("the handler awaits the relay, so a relay that fails late still reaches the bus");

        relay.Release();
        await handling.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Removed_ShouldWaitForALateRelay_AfterTheLocalCancel()
    {
        var relay = new GatedRelay();
        await using var provider = ProviderWith(relay);
        var tracker = provider.GetRequiredService<IPersonOperationTracker>();
        using var work = tracker.Begin(new PersonOperationDeclaration { Name = "export", Subject = "person-1", OrganizationId = "org-1" });

        var handling = new PersonOperationSignalHandler(tracker).HandleAsync(SignalContexts.AccessChanged("person-1", "org-1", AccessChangeKind.Removed), CancellationToken.None).AsTask();

        work.CancelReason.Should().Be(PersonOperationCancelReasonConstants.AccessLost, "the tracker cancels here before it relays");
        relay.Signals.Should().ContainSingle("the handler reached the relay");
        handling.IsCompleted.Should().BeFalse("the handler awaits the relay, so a relay that fails late still reaches the bus");

        relay.Release();
        await handling.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task SignOut_ShouldThrowToTheBus_WhenTheRelayFails_AndKeepTheLocalCancel()
    {
        var relay = new FailingRelay();
        await using var provider = ProviderWith(relay);
        var tracker = provider.GetRequiredService<IPersonOperationTracker>();
        using var live = tracker.Begin(new PersonOperationDeclaration { Name = "stream", Subject = "person-1", SessionId = "sid-1" });
        var handler = new PersonOperationSignalHandler(tracker);

        var handling = async () => await handler.HandleAsync(SignalContexts.SessionEnded("sid-1", "person-1"), CancellationToken.None);

        await handling.Should().ThrowAsync<InvalidOperationException>().WithMessage(FailingRelay.Failure);
        relay.Signals.Should().ContainSingle("the relay was tried once");
        live.CancellationToken.IsCancellationRequested.Should().BeTrue("a failed relay leaves the work here cancelled");
        live.CancelReason.Should().Be(PersonOperationCancelReasonConstants.SessionEnded);
    }

    [Fact]
    public async Task Removed_ShouldThrowToTheBus_WhenTheRelayFails_AndKeepTheLocalCancel()
    {
        var relay = new FailingRelay();
        await using var provider = ProviderWith(relay);
        var tracker = provider.GetRequiredService<IPersonOperationTracker>();
        using var work = tracker.Begin(new PersonOperationDeclaration { Name = "export", Subject = "person-1", OrganizationId = "org-1" });
        var handler = new PersonOperationSignalHandler(tracker);

        var handling = async () => await handler.HandleAsync(SignalContexts.AccessChanged("person-1", "org-1", AccessChangeKind.Removed), CancellationToken.None);

        await handling.Should().ThrowAsync<InvalidOperationException>().WithMessage(FailingRelay.Failure);
        relay.Signals.Should().ContainSingle("the relay was tried once");
        work.CancellationToken.IsCancellationRequested.Should().BeTrue("a failed relay leaves the work here cancelled");
        work.CancelReason.Should().Be(PersonOperationCancelReasonConstants.AccessLost);
    }

    [Fact]
    public async Task NoTracker_ShouldStillBootAndHandle()
    {
        await using var host = await StartAsync(tracked: false);

        await SendAsync(host, Signals.SessionEnded("sid-1", "person-1"));
        await SendAsync(host, Signals.AccessChanged("person-1", "org-1", AccessChangeKind.Removed));

        _provider.GetService<IPersonOperationTracker>().Should().BeNull();
        _capture.Sessions.Should().ContainSingle();
        _capture.Accesses.Should().ContainSingle();
    }

    private static ServiceProvider ProviderWith(IPersonOperationSignalRelay relay)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddPersonOperations();
        services.Replace(ServiceDescriptor.Singleton(relay));
        return services.BuildServiceProvider();
    }

    private async Task SendAsync<TEvent>(ResourceHost host, TEvent signal)
        where TEvent : class
    {
        var before = _capture.Sessions.Count + _capture.Accesses.Count;
        using var response = await host.Client.SendAsync(Signals.Post(signal));
        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        await SignalCapture.UntilAsync(() => _capture.Sessions.Count + _capture.Accesses.Count > before, "the handlers ran, in registration order, the capture last");
    }

    private Task<ResourceHost> StartAsync(bool tracked)
        => ResourceHost.StartAsync(
            services =>
            {
                services.AddAuthentication();
                if (tracked)
                {
                    services.AddPersonOperations();
                    services.Replace(ServiceDescriptor.Singleton<IPersonOperationSignalRelay>(_relay));
                }

                services.AddIdentitySignalReceiver(options =>
                {
                    options.Audience = Target;
                    options.TrustedIssuers.Add(new TrustedIssuer { Issuer = Issuer, SigningKeys = [SignedTokens.PublicOf(_key)] });
                });
                services.AddSingleton<IEventHandler<SessionEndedEvent>>(_capture);
                services.AddSingleton<IEventHandler<AccessChangedEvent>>(_capture);
            },
            endpoints =>
            {
                _provider = endpoints.ServiceProvider;
                endpoints.MapIdentitySignals(Route);
            });
}
