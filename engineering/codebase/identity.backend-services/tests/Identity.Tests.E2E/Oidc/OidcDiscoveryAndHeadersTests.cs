using System.Net;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.AspNetCore.WebUtilities;

namespace Identity.Tests.E2E.Oidc;

/// <summary>What discovery advertises and what the identity host's pages and endpoints send back in their headers.</summary>
[Collection(OidcHostCollection.Name)]
public sealed class OidcDiscoveryAndHeadersTests(OidcHostFixture fixture)
{
    [Fact]
    public async Task Discovery_ShouldListThePictureAndOrganizationClaims()
    {
        using var client = fixture.Server.CreateClient();

        var discovery = await client.DiscoverAsync();

        Strings(discovery, "claims_supported").Should().Contain(["picture", "org_name", "org_slug", "org_id", "org_role", "org_permission", "sid"]);
    }

    [Fact]
    public async Task Discovery_ShouldNotAdvertiseFormPost()
    {
        using var client = fixture.Server.CreateClient();

        var discovery = await client.DiscoverAsync();

        Strings(discovery, "response_modes_supported").Should().Contain("query").And.NotContain("form_post");
    }

    [Fact]
    public async Task Authorize_ShouldRefuseTheFormPostResponseMode()
    {
        using var client = fixture.Server.CreateClient();
        var (_, challenge) = OidcTestClient.CreatePkce();
        var url = QueryHelpers.AddQueryString("/connect/authorize", new Dictionary<string, string?>
        {
            ["client_id"] = OidcHost.ClientId,
            ["redirect_uri"] = OidcHost.RedirectUri,
            ["response_type"] = "code",
            ["response_mode"] = "form_post",
            ["scope"] = OidcTestClient.Scopes,
            ["state"] = "af0ifjsldkj",
            ["code_challenge"] = challenge,
            ["code_challenge_method"] = "S256",
        });

        using var response = await client.Http.GetAsync(url);

        // A refused request carries the error; an accepted one only redirects to sign in.
        var error = response.StatusCode == HttpStatusCode.Redirect && !OidcTestClient.QueryOf(response).ContainsKey("error")
            ? null
            : await OidcTestClient.ErrorOfAsync(response);
        error.Should().Be("invalid_request", "the default content policy would block the auto-posted form, so the mode is not served");
    }

    [Fact]
    public async Task AuthorizeAndPages_ShouldSendNoCrossOriginEmbedderPolicy()
    {
        using var client = fixture.Server.CreateClient();
        var (_, challenge) = OidcTestClient.CreatePkce();

        foreach (var path in new[] { "/sign-in", "/.well-known/openid-configuration", $"/connect/authorize?client_id={OidcHost.ClientId}&redirect_uri={Uri.EscapeDataString(OidcHost.RedirectUri)}&response_type=code&scope=openid&code_challenge={challenge}&code_challenge_method=S256" })
        {
            using var response = await client.Http.GetAsync(path);

            response.Headers.Contains("X-Content-Type-Options").Should().BeTrue($"{path} passes the secure-headers middleware, so the missing policy below is not a missing middleware");
            response.Headers.Contains("Cross-Origin-Embedder-Policy").Should().BeFalse($"{path} may show a cross-origin HTTPS background, which require-corp blocks");
        }
    }

    [Fact]
    public async Task AuthorizeAndPages_ShouldKeepTheOpenerAndResourcePolicies()
    {
        using var client = fixture.Server.CreateClient();
        var (_, challenge) = OidcTestClient.CreatePkce();

        // Turning the embedder policy off must leave every other policy of the secure-headers middleware on these paths.
        foreach (var path in new[] { "/sign-in", "/sign-up", "/reset-password", $"/connect/authorize?client_id={OidcHost.ClientId}&redirect_uri={Uri.EscapeDataString(OidcHost.RedirectUri)}&response_type=code&scope=openid&code_challenge={challenge}&code_challenge_method=S256" })
        {
            using var response = await client.Http.GetAsync(path);

            HeaderOf(response, "Cross-Origin-Opener-Policy").Should().Be("same-origin", $"{path} must not share a browsing context group with a cross-origin opener");
            HeaderOf(response, "Cross-Origin-Resource-Policy").Should().Be("same-origin", $"{path} must not load into another origin's page");
            HeaderOf(response, "X-Frame-Options").Should().Be("DENY", $"{path} must not be framed");
            HeaderOf(response, "X-Content-Type-Options").Should().Be("nosniff", path);
            HeaderOf(response, "Referrer-Policy").Should().Be("strict-origin-when-cross-origin", path);
            HeaderOf(response, "Content-Security-Policy").Should().Contain("object-src 'none'").And.Contain("form-action 'self'").And.Contain("frame-ancestors 'none'", path);
            response.Headers.Contains("Cross-Origin-Embedder-Policy").Should().BeFalse($"{path} is the one policy left off");
        }
    }

    private static string? HeaderOf(HttpResponseMessage response, string name)
        => response.Headers.TryGetValues(name, out var values) ? string.Join(", ", values) : null;

    private static string[] Strings(JsonElement document, string name) => [.. document.GetProperty(name).EnumerateArray().Select(value => value.GetString()!)];
}
