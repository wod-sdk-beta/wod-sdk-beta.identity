using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Telegram;

namespace WoD.Sdk.Beta.Be.Identity.Tests.TelegramDispatch;

/// <summary>The dispatcher's registration (ID1-13): one instance for the process, however often the slice is added.</summary>
public sealed class TelegramDispatcherRegistrationTests
{
    [Fact]
    public void AddTelegramLinks_ShouldRegisterTheDispatcherAsASingleton()
    {
        var services = new ServiceCollection();

        services.AddUserAccounts().AddTelegramLinks().AddTelegramLinks();

        services.Where(descriptor => descriptor.ServiceType == typeof(TelegramUpdateDispatcher))
            .Should().ContainSingle("a second call adds nothing")
            .Which.Lifetime.Should().Be(ServiceLifetime.Singleton, "it holds no scope of its own: it opens one per update");
    }
}
