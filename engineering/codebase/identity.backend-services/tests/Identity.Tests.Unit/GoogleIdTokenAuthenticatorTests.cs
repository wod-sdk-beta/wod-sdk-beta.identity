using AwesomeAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using WoD.Sdk.Beta.Be.Identity.OAuth.Google;
using WoD.Sdk.Beta.Be.Identity.OAuth.Google.Authenticators;

namespace WoD.Sdk.Beta.Be.Identity.Tests;

/// <summary>Covers caller cancellation at the Google ID-token authentication boundary.</summary>
public sealed class GoogleIdTokenAuthenticatorTests
{
    [Fact]
    public async Task AuthenticateAsync_ShouldObservePreCanceledToken()
    {
        var options = new GoogleIdTokenAuthenticatorOptions().WithClientId("client-id");
        var authenticator = new GoogleIdTokenAuthenticator(options, NullLogger<GoogleIdTokenAuthenticator>.Instance);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        var act = () => authenticator.AuthenticateAsync("token", cancellation.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }
}
