using System.Collections.Immutable;
using System.Reflection;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using OpenIddict.Core;
using WoD.Sdk.Beta.Be.Identity.OidcServer;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace WoD.Sdk.Beta.Be.Identity.Tests.Server;

/// <summary>
/// The secret overlap in the application manager: a confidential client's secret is valid against its current hash or the hash in
/// <see cref="OidcClientProfile.PreviousSecretProperty"/>, a public client's never, and the property is compared as a hash, so a raw
/// secret in it opens nothing.
/// </summary>
public sealed class OidcApplicationManagerTests
{
    private const string Current = "test-only-current-secret";
    private const string Previous = "test-only-previous-secret";
    private const string Stranger = "test-only-never-configured-secret";

    [Fact]
    public async Task ValidateClientSecret_ShouldAcceptTheCurrentAndThePreviousSecret_ForAConfidentialClient()
    {
        var manager = CreateManager();
        var application = await RegisterAsync(manager, ClientTypes.Confidential, current: Current, previous: await manager.HashSecretAsync(Previous, CancellationToken.None));

        (await manager.ValidateClientSecretAsync(application, Current)).Should().BeTrue();
        (await manager.ValidateClientSecretAsync(application, Previous)).Should().BeTrue("the previous hash is the overlap");
        (await manager.ValidateClientSecretAsync(application, Stranger)).Should().BeFalse();
    }

    [Fact]
    public async Task ValidateClientSecret_ShouldRefuseThePreviousHash_ForAPublicClient()
    {
        var manager = CreateManager();
        var application = await RegisterAsync(manager, ClientTypes.Public, current: null, previous: await manager.HashSecretAsync(Previous, CancellationToken.None));

        (await manager.ValidateClientSecretAsync(application, Previous)).Should().BeFalse("a public client authenticates with no secret, whatever its properties hold");
        (await manager.ValidateClientSecretAsync(application, Stranger)).Should().BeFalse();
    }

    [Fact]
    public async Task ValidateClientSecret_ShouldRefusePlaintextInThePreviousProperty()
    {
        var manager = CreateManager();
        var application = await RegisterAsync(manager, ClientTypes.Confidential, current: Current, previous: Previous);

        (await manager.ValidateClientSecretAsync(application, Previous)).Should().BeFalse("the property holds a hash; a raw value is no secret to match by text");
        (await manager.ValidateClientSecretAsync(application, Current)).Should().BeTrue();
    }

    private static OidcApplicationManager<Registration> CreateManager()
        => new(
            DispatchProxy.Create<IOpenIddictApplicationCache<Registration>, RefusingProxy>(),
            NullLogger<OpenIddictApplicationManager<Registration>>.Instance,
            new CoreOptions(),
            DispatchProxy.Create<IOpenIddictApplicationStore<Registration>, StoreProxy>());

    /// <summary>An application as the store holds it: the client type, the stored secret hash and the properties.</summary>
    private static async Task<Registration> RegisterAsync(OidcApplicationManager<Registration> manager, string clientType, string? current, string? previous)
    {
        var registration = new Registration
        {
            ClientType = clientType,
            ClientSecret = current is null ? null : await manager.HashSecretAsync(current, CancellationToken.None),
        };
        if (previous is not null)
            registration.Properties[OidcClientProfile.PreviousSecretProperty] = JsonSerializer.SerializeToElement(previous);

        return registration;
    }

    /// <summary>One stored application.</summary>
    public sealed class Registration
    {
        /// <summary>Gets or sets the client type.</summary>
        public string? ClientType { get; set; }

        /// <summary>Gets or sets the stored secret hash.</summary>
        public string? ClientSecret { get; set; }

        /// <summary>Gets the properties.</summary>
        public Dictionary<string, JsonElement> Properties { get; } = [];
    }

    /// <summary>A store that answers the four reads a secret check makes, and refuses anything else.</summary>
    public class StoreProxy : DispatchProxy
    {
        /// <inheritdoc />
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            var application = (Registration)args![0]!;
            return targetMethod!.Name switch
            {
                nameof(IOpenIddictApplicationStore<Registration>.GetClientTypeAsync) => ValueTask.FromResult(application.ClientType),
                nameof(IOpenIddictApplicationStore<Registration>.GetClientSecretAsync) => ValueTask.FromResult(application.ClientSecret),
                nameof(IOpenIddictApplicationStore<Registration>.GetClientIdAsync) => ValueTask.FromResult<string?>("test-client"),
                nameof(IOpenIddictApplicationStore<Registration>.GetPropertiesAsync) => ValueTask.FromResult(application.Properties.ToImmutableDictionary()),
                _ => throw new NotSupportedException(targetMethod.Name),
            };
        }
    }

    /// <summary>A cache the secret check never reaches.</summary>
    public class RefusingProxy : DispatchProxy
    {
        /// <inheritdoc />
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => throw new NotSupportedException(targetMethod?.Name);
    }

    private sealed class CoreOptions : IOptionsMonitor<OpenIddictCoreOptions>
    {
        public OpenIddictCoreOptions CurrentValue { get; } = new();

        public OpenIddictCoreOptions Get(string? name) => CurrentValue;

        public IDisposable? OnChange(Action<OpenIddictCoreOptions, string?> listener) => null;
    }
}
