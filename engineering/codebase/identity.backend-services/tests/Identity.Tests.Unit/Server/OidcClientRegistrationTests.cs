using AwesomeAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using OpenIddict.Server.AspNetCore;
using WoW.Two.Sdk.Beta.Be.Identity.OidcServer;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace WoW.Two.Sdk.Beta.Be.Identity.Tests.Server;

/// <summary>Configured web and native registrants use the right credentials, grants and callback URIs.</summary>
public sealed class OidcClientRegistrationTests
{
    private static OidcClientOptions Wheelhouse() => new()
    {
        ClientId = "wheelhouse",
        ClientSecret = "test-only-secret",
        RedirectUris = ["https://wheelhouse.example.test/signin-oidc"],
        PostSignOutRedirectUris = ["https://wheelhouse.example.test/signed-out"],
        Audience = "wheelhouse-api",
        PermissionNamespace = "wheelhouse",
    };

    private static OidcClientOptions Native() => new()
    {
        ClientId = "test-native",
        Type = OidcClientType.Native,
        RedirectUris = ["com.example.app:/signin"],
    };

    [Fact]
    public void Descriptor_ShouldAllowOnlyTheCodeFlowWithPkceAndRefresh()
    {
        var descriptor = OidcClientSeeder.CreateDescriptor(Wheelhouse());

        descriptor.ApplicationType.Should().Be(ApplicationTypes.Web);
        descriptor.ClientType.Should().Be(ClientTypes.Confidential);
        descriptor.ConsentType.Should().Be(ConsentTypes.Implicit, "first-party apps skip consent");
        descriptor.Permissions.Should().BeEquivalentTo(
            Permissions.Endpoints.Authorization, Permissions.Endpoints.Token, Permissions.Endpoints.EndSession,
            Permissions.GrantTypes.AuthorizationCode, Permissions.GrantTypes.RefreshToken, Permissions.ResponseTypes.Code,
            Permissions.Scopes.Email, Permissions.Scopes.Phone, Permissions.Scopes.Profile);
        descriptor.Requirements.Should().Equal(Requirements.Features.ProofKeyForCodeExchange);
        descriptor.RedirectUris.Should().Equal(new Uri("https://wheelhouse.example.test/signin-oidc"));
        descriptor.PostLogoutRedirectUris.Should().Equal(new Uri("https://wheelhouse.example.test/signed-out"));
        descriptor.Properties[OidcClientProfile.AudienceProperty].GetString().Should().Be("wheelhouse-api");
        descriptor.Properties[OidcClientProfile.PermissionNamespaceProperty].GetString().Should().Be("wheelhouse");
        descriptor.Properties[OidcClientProfile.SourceProperty].GetString().Should().Be(OidcClientProfile.ConfigurationSource);
    }

    [Fact]
    public void Descriptor_ShouldRegisterANativeClientAsPublic_WithCodePkceAndRefresh()
    {
        var descriptor = OidcClientSeeder.CreateDescriptor(Native());

        descriptor.ApplicationType.Should().Be(ApplicationTypes.Native);
        descriptor.ClientType.Should().Be(ClientTypes.Public);
        descriptor.ClientSecret.Should().BeNull();
        descriptor.JsonWebKeySet.Should().BeNull();
        descriptor.Permissions.Should().BeEquivalentTo(
            Permissions.Endpoints.Authorization, Permissions.Endpoints.Token, Permissions.Endpoints.EndSession,
            Permissions.GrantTypes.AuthorizationCode, Permissions.GrantTypes.RefreshToken, Permissions.ResponseTypes.Code,
            Permissions.Scopes.Email, Permissions.Scopes.Phone, Permissions.Scopes.Profile);
        descriptor.Requirements.Should().Equal(Requirements.Features.ProofKeyForCodeExchange);
        descriptor.RedirectUris.Should().Equal(new Uri("com.example.app:/signin"));
    }

    [Fact]
    public void Registration_ShouldCompareEverythingButTheSecret()
    {
        var current = OidcClientSeeder.CreateDescriptor(Wheelhouse());
        var sameButSecret = OidcClientSeeder.CreateDescriptor(Wheelhouse() with { ClientSecret = "another" });
        var movedRedirect = OidcClientSeeder.CreateDescriptor(Wheelhouse() with { RedirectUris = ["https://wheelhouse.example.test/callback"] });
        var otherAudience = OidcClientSeeder.CreateDescriptor(Wheelhouse() with { Audience = "other" });

        OidcClientSeeder.IsSameRegistration(current, sameButSecret).Should().BeTrue();
        OidcClientSeeder.IsSameRegistration(current, movedRedirect).Should().BeFalse();
        OidcClientSeeder.IsSameRegistration(current, otherAudience).Should().BeFalse();
    }

    [Fact]
    public void Options_ShouldRefuseWebClientsWithoutCredentials_LooseUris_AndDuplicates()
    {
        var options = new OidcServerOptions
        {
            SignInPath = "sign-in",
            AccessTokenLifetime = TimeSpan.Zero,
            Clients =
            [
                Wheelhouse() with { ClientSecret = null },
                Wheelhouse() with { RedirectUris = ["http://wheelhouse.example.test/cb", "https://wheelhouse.example.test/cb#x", "/relative"] },
            ],
        };

        var result = new OidcServerOptionsValidator().Validate(null, options);

        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(f => f.Contains("SignInPath", StringComparison.Ordinal));
        result.Failures.Should().Contain(f => f.Contains("AccessTokenLifetime must be positive", StringComparison.Ordinal));
        result.Failures.Should().Contain(f => f.Contains("registered 2 times", StringComparison.Ordinal));
        result.Failures.Should().Contain(f => f.Contains("has no ClientSecret", StringComparison.Ordinal));
        result.Failures.Where(f => f.Contains("is not an absolute HTTPS URI", StringComparison.Ordinal)).Should().HaveCount(3);
    }

    [Theory]
    [InlineData("com.example.app:/signin")]
    [InlineData("com.example.app:/")]
    [InlineData("https://app.example.test/signin")]
    public void Options_ShouldAcceptNativeCallbacks(string redirect)
    {
        var client = Native() with { RedirectUris = [redirect], PostSignOutRedirectUris = [redirect] };

        new OidcServerOptionsValidator().Validate(null, new OidcServerOptions { Clients = [client] })
            .Should().Be(ValidateOptionsResult.Success);
    }

    [Theory]
    [InlineData("app:/signin")]
    [InlineData("com.example.app:signin")]
    [InlineData("com.example.app://signin")]
    [InlineData("com.example.app:///signin")]
    [InlineData("com.example.app:/signin#fragment")]
    [InlineData("com.example.app:/sign in")]
    [InlineData("http://localhost:1234/signin")]
    [InlineData("https://user@app.example.test/signin")]
    public void Options_ShouldRefuseInvalidNativeCallbacks(string redirect)
    {
        var client = Native() with { PostSignOutRedirectUris = [redirect] };
        var result = new OidcServerOptionsValidator().Validate(null, new OidcServerOptions { Clients = [client] });

        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(f => f.Contains("private-use redirect", StringComparison.Ordinal));
    }

    [Fact]
    public void Options_ShouldRefuseNativeCredentialsAndServiceGrants_WithoutPrintingCredentialValues()
    {
        const string rejectedCredential = "test-credential-not-for-native-clients";
        var client = Native() with
        {
            ClientSecret = rejectedCredential,
            JsonWebKeySet = rejectedCredential,
            Grants = [OidcClientGrantConstants.AuthorizationCode, OidcClientGrantConstants.ClientCredentials, OidcClientGrantConstants.TokenExchange],
            CanIntrospect = true,
        };
        var result = new OidcServerOptionsValidator().Validate(null, new OidcServerOptions { Clients = [client] });

        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(f => f.Contains("must omit ClientSecret and JsonWebKeySet", StringComparison.Ordinal));
        result.Failures.Should().Contain(f => f.Contains("may use only the authorization_code grant", StringComparison.Ordinal));
        result.Failures.Should().Contain(f => f.Contains("cannot use token introspection", StringComparison.Ordinal));
        result.Failures.Should().NotContain(f => f.Contains(rejectedCredential, StringComparison.Ordinal));
    }

    [Fact]
    public void Options_ShouldRefuseUnknownClientType()
    {
        var result = new OidcServerOptionsValidator().Validate(null,
            new OidcServerOptions { Clients = [Wheelhouse() with { Type = (OidcClientType)99 }] });

        result.Failures.Should().Contain(f => f.Contains("must set Type to Web or Native", StringComparison.Ordinal));
    }

    [Fact]
    public void Options_ShouldAcceptLoopbackHttpForLocalApps()
    {
        var options = new OidcServerOptions { Clients = [Wheelhouse() with { RedirectUris = ["http://localhost:5173/signin-oidc"], PostSignOutRedirectUris = ["http://127.0.0.1:5173/"] }] };

        new OidcServerOptionsValidator().Validate(null, options).Should().Be(ValidateOptionsResult.Success);
    }

    [Theory]
    [InlineData("Production", null, false)]
    [InlineData("Development", "dev", false)]
    [InlineData("Development", null, true)]
    public void Options_ShouldRequireAPinnedIssuer_OnADeployedBoot(string environment, string? deployEnvironment, bool passesWithoutIssuer)
    {
        using var services = new ServiceCollection()
            .AddSingleton<IHostEnvironment>(new TestHostEnvironment { EnvironmentName = environment })
            .AddSingleton<IConfiguration>(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["DEPLOY_ENVIRONMENT"] = deployEnvironment })
                .Build())
            .BuildServiceProvider();
        var validator = new OidcServerOptionsValidator(services);

        validator.Validate(null, new OidcServerOptions { Clients = [Wheelhouse()] }).Succeeded.Should().Be(passesWithoutIssuer);
        validator.Validate(null, new OidcServerOptions { Issuer = new Uri("https://id.example.test/"), Clients = [Wheelhouse()] })
            .Succeeded.Should().BeTrue();
    }

    [Theory]
    [InlineData("Development", null, true)]
    [InlineData("Development", "dev", false)]
    [InlineData("Production", null, false)]
    public void Options_ShouldAcceptHttpOnALocalhostName_OnlyOnALocalRun(string environment, string? deployEnvironment, bool isAccepted)
    {
        using var services = LocalRunServices(environment, deployEnvironment);
        var options = new OidcServerOptions
        {
            Issuer = new Uri("http://identity.localhost:8389/"),
            Clients = [Wheelhouse() with { RedirectUris = ["http://crm.localhost:7530/signin-oidc"], PostSignOutRedirectUris = ["http://crm.localhost:7530/"] }],
        };

        var result = new OidcServerOptionsValidator(services).Validate(null, options);

        result.Succeeded.Should().Be(isAccepted);
        if (!isAccepted)
        {
            result.Failures.Should().Contain(f => f.Contains("Issuer must be an absolute HTTPS URI", StringComparison.Ordinal));
            result.Failures.Where(f => f.Contains("is not an absolute HTTPS URI", StringComparison.Ordinal)).Should().HaveCount(2);
        }
    }

    [Fact]
    public void Options_ShouldRefuseHttpOnALocalhostName_WhenTheRunIsUnknown()
    {
        var options = new OidcServerOptions
        {
            Issuer = new Uri("http://identity.localhost:8389/"),
            Clients = [Wheelhouse() with { RedirectUris = ["http://crm.localhost:7530/signin-oidc"] }],
        };

        new OidcServerOptionsValidator().Validate(null, options).Failed.Should().BeTrue();
    }

    [Theory]
    [InlineData("http://localhost.example.test/signin-oidc")]
    [InlineData("http://crm.localhost.example.test/signin-oidc")]
    [InlineData("http://notlocalhost:7530/signin-oidc")]
    [InlineData("http://crm.example.test/signin-oidc")]
    public void Options_ShouldRefuseHttpOnLookalikeHosts_EvenOnALocalRun(string redirect)
    {
        using var services = LocalRunServices("Development", null);
        var options = new OidcServerOptions { Clients = [Wheelhouse() with { RedirectUris = [redirect] }] };

        new OidcServerOptionsValidator(services).Validate(null, options).Failed.Should().BeTrue();
    }

    [Theory]
    [InlineData("Development", null, "http://identity.localhost:8389/", true)]
    [InlineData("Development", null, "https://id.example.test/", false)]
    [InlineData("Development", null, null, false)]
    [InlineData("Development", "dev", "http://identity.localhost:8389/", false)]
    [InlineData("Production", null, "http://identity.localhost:8389/", false)]
    [InlineData("Production", null, "http://localhost:8389/", false)]
    public void Endpoints_ShouldLiftTheHttpsRequirement_OnlyOnALocalRunWithAnHttpIssuer(string environment, string? deployEnvironment, string? issuer, bool isLifted)
    {
        var services = new ServiceCollection()
            .AddSingleton<IHostEnvironment>(new TestHostEnvironment { EnvironmentName = environment })
            .AddSingleton<IConfiguration>(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["DEPLOY_ENVIRONMENT"] = deployEnvironment })
                .Build())
            .AddSingleton(new OidcServerOptions { Issuer = issuer is null ? null : new Uri(issuer) });
        OidcServerIdentityBuilderExtensions.AddTransportSecurity(services);
        using var provider = services.BuildServiceProvider();

        provider.GetRequiredService<IOptions<OpenIddictServerAspNetCoreOptions>>().Value.DisableTransportSecurityRequirement.Should().Be(isLifted);
    }

    private static ServiceProvider LocalRunServices(string environment, string? deployEnvironment)
        => new ServiceCollection()
            .AddSingleton<IHostEnvironment>(new TestHostEnvironment { EnvironmentName = environment })
            .AddSingleton<IConfiguration>(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["DEPLOY_ENVIRONMENT"] = deployEnvironment })
                .Build())
            .BuildServiceProvider();
}
