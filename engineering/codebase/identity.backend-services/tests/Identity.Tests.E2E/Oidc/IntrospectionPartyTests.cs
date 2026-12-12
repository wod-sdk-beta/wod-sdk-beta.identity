using System.Text.Json;
using AwesomeAssertions;

namespace Identity.Tests.E2E.Oidc;

/// <summary>
/// The two rules of who may read an introspection answer, each isolated: the app client may introspect (it is the one that holds
/// the tokens), so a refusal can only come from the token's type, and an answer can only come from the client presenting the token.
/// </summary>
public sealed class IntrospectionPartyTests : IAsyncLifetime
{
    private const string Password = "e2e-correct-horse-battery";
    private const string Files = "https://files.example.test/";

    private OidcHost _server = null!;

    /// <inheritdoc />
    public Task InitializeAsync()
    {
        // The app client's Audience is e2e-api and it has no Resources, so a token for Files matches it by presenter alone.
        _server = new OidcHost(new Dictionary<string, string?>
        {
            ["Identity:Server:Resources:0:Name"] = "files",
            ["Identity:Server:Resources:0:Uri"] = Files,
            ["Identity:Server:Resources:0:Scopes:0"] = "files.read",
            ["Identity:Server:Clients:0:Grants:0"] = "authorization_code",
            ["Identity:Server:Clients:0:Grants:1"] = "token_exchange",
            ["Identity:Server:Clients:0:ExchangeResources:0"] = "files",
            ["Identity:Server:Clients:0:Scopes:0"] = "files.read",
            ["Identity:Server:Clients:0:CanIntrospect"] = "true",
        });
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task DisposeAsync() => await _server.DisposeAsync();

    [Fact]
    public async Task Introspection_ShouldRefuseARefreshToken_EvenToTheClientThatPresentedIt()
    {
        using var client = _server.CreateClient();
        await client.SignUpAndSignInAsync($"type-{Guid.NewGuid():N}@example.test", Password);
        var tokens = await client.SignInToAppAsync();

        (await ActiveAsync(client, tokens.AccessToken)).Should().BeTrue("the control: this client reads its own access token");
        (await ActiveAsync(client, tokens.RefreshToken, "refresh_token")).Should().BeFalse("only an access token is ever introspected, whoever asks");
    }

    [Fact]
    public async Task Introspection_ShouldAnswerThePresentingClient_WithNoAudienceOrResourcesMatch()
    {
        using var client = _server.CreateClient();
        await client.SignUpAndSignInAsync($"party-{Guid.NewGuid():N}@example.test", Password);
        var tokens = await client.SignInToAppAsync();
        var exchanged = await ExchangeAsync(client, tokens.AccessToken);

        (await ActiveAsync(client, exchanged)).Should().BeTrue("this client presented the exchanged token, though it names Files and not e2e-api");
    }

    private static async Task<string> ExchangeAsync(OidcTestClient client, string subject)
    {
        using var response = await client.TokenAsync(new()
        {
            ["grant_type"] = "urn:ietf:params:oauth:grant-type:token-exchange",
            ["subject_token"] = subject,
            ["subject_token_type"] = "urn:ietf:params:oauth:token-type:access_token",
            ["resource"] = Files,
        });
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.GetProperty("access_token").GetString()!;
    }

    private static async Task<bool> ActiveAsync(OidcTestClient client, string token, string hint = "access_token")
    {
        using var response = await client.Http.PostAsync("/connect/introspect", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["token"] = token,
            ["token_type_hint"] = hint,
            ["client_id"] = OidcHost.ClientId,
            ["client_secret"] = OidcHost.ClientSecret,
        }));
        response.IsSuccessStatusCode.Should().BeTrue();
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.GetProperty("active").GetBoolean();
    }
}
