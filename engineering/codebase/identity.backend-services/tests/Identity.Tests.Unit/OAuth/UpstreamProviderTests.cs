using AspNet.Security.OAuth.GitHub;
using AwesomeAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using WoD.Sdk.Beta.Be.Identity.OAuth.Upstream;

namespace WoD.Sdk.Beta.Be.Identity.Tests.OAuth;

/// <summary>Registers upstream providers from configuration: only the ones with a client id, each with the baseline.</summary>
public sealed class UpstreamProviderTests
{
    private static ServiceProvider Build(Dictionary<string, string?> settings, Action<AuthenticationBuilder>? extra = null)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection().AddLogging().AddDataProtection().Services;
        var auth = services.AddAuthentication();
        auth.AddUpstreamProviders(configuration);
        extra?.Invoke(auth);
        return services.BuildServiceProvider();
    }

    private static async Task<string[]> SchemesAsync(ServiceProvider provider)
        => [.. (await provider.GetRequiredService<IAuthenticationSchemeProvider>().GetAllSchemesAsync()).Select(scheme => scheme.Name).Order(StringComparer.Ordinal)];

    [Fact]
    public async Task AddUpstreamProviders_ShouldRegisterOnlyTheProvidersWithAClientId()
    {
        await using var provider = Build(new()
        {
            ["Identity:Providers:GitHub:ClientId"] = "gh-id",
            ["Identity:Providers:GitHub:ClientSecret"] = "gh-secret",
            ["Identity:Providers:Google:ClientId"] = "g-id",
            ["Identity:Providers:Google:ClientSecret"] = "g-secret",
            ["Identity:Providers:Microsoft:ClientId"] = "",
            ["Identity:Providers:Microsoft:ClientSecret"] = "ignored",
        });

        (await SchemesAsync(provider)).Should().Equal("GitHub", "Google");
    }

    [Fact]
    public async Task AddUpstreamProviders_ShouldRegisterNothing_WhenTheSectionIsAbsent()
    {
        await using var provider = Build([]);

        (await SchemesAsync(provider)).Should().BeEmpty();
    }

    [Fact]
    public void AddUpstreamProviders_ShouldApplyTheBaseline_ToTheConfiguredProvider()
    {
        using var provider = Build(new()
        {
            ["Identity:Providers:GitHub:ClientId"] = "gh-id",
            ["Identity:Providers:GitHub:ClientSecret"] = "gh-secret",
            ["Identity:Providers:GitHub:Scopes:0"] = "read:org",
        });

        var options = provider.GetRequiredService<IOptionsMonitor<GitHubAuthenticationOptions>>().Get("GitHub");

        options.ClientId.Should().Be("gh-id");
        options.ClientSecret.Should().Be("gh-secret");
        options.SaveTokens.Should().BeTrue();
        options.Scope.Should().Contain("read:org");
    }

    [Fact]
    public async Task AddOAuthProvider_ShouldRegisterAnyHandlerUnderTheSchemeGiven()
    {
        await using var provider = Build([], auth => auth.AddOAuthProvider<GitHubAuthenticationOptions, GitHubAuthenticationHandler>(
            "github-work", "id", "secret", options => options.Scope.Add("custom"), "extra"));

        (await SchemesAsync(provider)).Should().Equal("github-work");
        var options = provider.GetRequiredService<IOptionsMonitor<GitHubAuthenticationOptions>>().Get("github-work");
        options.Scope.Should().Contain(["extra", "custom"]);
    }

    [Fact]
    public void AddUpstreamProviders_ShouldRefuseAClientIdWithoutItsSecret_NamingTheKey()
    {
        var act = () => Build(new() { ["Identity:Providers:Google:ClientId"] = "g-id" });

        act.Should().Throw<InvalidOperationException>().WithMessage("*Identity:Providers:Google:ClientSecret is required*");
    }

    [Fact]
    public void AddUpstreamProviders_ShouldRefuseAnUnknownProvider_ListingTheKnownOnes()
    {
        var act = () => Build(new() { ["Identity:Providers:Discord:ClientId"] = "d-id", ["Identity:Providers:Discord:ClientSecret"] = "d" });

        act.Should().Throw<InvalidOperationException>().WithMessage("*'Discord'*Known providers: Apple, GitHub, Google, Microsoft*");
    }

    [Fact]
    public async Task AddUpstreamProviders_ShouldRegisterApple_WithItsExtraKeys()
    {
        await using var provider = Build(new()
        {
            ["Identity:Providers:Apple:ClientId"] = "a-id",
            ["Identity:Providers:Apple:TeamId"] = "team",
            ["Identity:Providers:Apple:KeyId"] = "key",
            ["Identity:Providers:Apple:PrivateKeyPath"] = "/keys/apple.p8",
        });

        (await SchemesAsync(provider)).Should().Equal("Apple");
    }
}
