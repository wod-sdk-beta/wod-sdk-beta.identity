using Microsoft.Extensions.Hosting;

namespace WoD.Sdk.Beta.Be.Identity.PasswordHashing;

/// <summary>Makes the <see cref="PasswordDecoy"/> hash once the host has started, on a pool thread and under a gate slot, so boot never waits for it.</summary>
/// <param name="decoy">The decoy to warm.</param>
internal sealed class PasswordDecoyWarmup(PasswordDecoy decoy) : IHostedLifecycleService
{
    /// <summary>The warm-up that <see cref="StartedAsync"/> began; completed before it.</summary>
    internal Task Warming { get; private set; } = Task.CompletedTask;

    public Task StartedAsync(CancellationToken cancellationToken)
    {
        Warming = Task.Run(() => decoy.WarmAsync(CancellationToken.None), CancellationToken.None);
        return Task.CompletedTask;
    }

    public Task StartingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
