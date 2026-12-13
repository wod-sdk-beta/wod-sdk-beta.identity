using AwesomeAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Core.Passwords;
using WoD.Sdk.Beta.Be.Identity.PasswordHashing;
using WoD.Sdk.Beta.Be.Identity.PasswordHashing.Argon2;

namespace WoD.Sdk.Beta.Be.Identity.Tests.PasswordHashing;

/// <summary>What the registration helpers add: the one gate every hasher shares, and the decoy with its warm-up.</summary>
public sealed class PasswordRegistrationTests
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task UseArgon2PasswordHasher_ShouldRegisterTheGateTheHasherShares()
    {
        await using var provider = new ServiceCollection().UseArgon2PasswordHasher<object>().BuildServiceProvider();

        var gate = provider.GetRequiredService<PasswordHashGate>();

        provider.GetRequiredService<PasswordHashGate>().Should().BeSameAs(gate, "one gate per process");
        var hasher = provider.GetRequiredService<IPasswordHasher<object>>();
        var held = new List<IDisposable>();
        for (var slot = 0; slot < PasswordHashGate.DefaultMaxConcurrentHashes; slot++)
            held.Add(await Task.Run(() => gate.EnterAsync().AsTask()));

        var hash = Task.Run(() => hasher.HashPassword(new object(), "correct horse battery"));
        var limit = DateTime.UtcNow + Bound;
        while (gate.Queued < 1 && DateTime.UtcNow < limit)
            await Task.Delay(5);

        gate.Queued.Should().Be(1, "the hasher waits at the registered gate, not at one of its own");
        hash.IsCompleted.Should().BeFalse();
        held[0].Dispose();
        (await hash.WaitAsync(Bound)).Should().StartWith("$argon2id$");
        held.ForEach(lease => lease.Dispose());
    }

    [Fact]
    public void UseArgon2PasswordHasher_ShouldKeepAGateTheHostRegisteredFirst()
    {
        var own = new PasswordHashGate(1, 0, TimeSpan.Zero);
        var services = new ServiceCollection().AddSingleton(own).UseArgon2PasswordHasher<object>();

        using var provider = services.BuildServiceProvider();

        provider.GetRequiredService<PasswordHashGate>().Should().BeSameAs(own);
    }

    [Fact]
    public void AddArgon2Passwords_ShouldRegisterTheGateTheDecoyAndItsWarmup()
    {
        var services = new ServiceCollection();

        new Core.IdentityBuilder(services).AddArgon2Passwords();

        services.Should().ContainSingle(d => d.ServiceType == typeof(PasswordHashGate));
        services.Should().ContainSingle(d => d.ServiceType == typeof(PasswordDecoy));
        services.Should().ContainSingle(d => d.ServiceType == typeof(IHostedService) && d.ImplementationType == typeof(PasswordDecoyWarmup));
        services.Should().ContainSingle(d => d.ServiceType == typeof(IPasswordHasher<IdentityUserEntity>));
    }

    [Fact]
    public void AddArgon2Passwords_ShouldRegisterTheWarmupOnce_WhenCalledTwice()
    {
        var services = new ServiceCollection();
        var builder = new Core.IdentityBuilder(services);

        builder.AddArgon2Passwords().AddArgon2Passwords();

        services.Where(d => d.ServiceType == typeof(IHostedService) && d.ImplementationType == typeof(PasswordDecoyWarmup)).Should().ContainSingle();
    }
}
