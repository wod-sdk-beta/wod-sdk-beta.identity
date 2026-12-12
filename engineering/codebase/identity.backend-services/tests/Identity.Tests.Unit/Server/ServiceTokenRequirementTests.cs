using System.Security.Claims;
using AwesomeAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.OidcServer;

namespace WoD.Sdk.Beta.Be.Identity.Tests.Server;

/// <summary>A service route admits only a service's own client-credentials token for its scope and audience.</summary>
public sealed class ServiceTokenRequirementTests
{
    private const string Scope = "identity.notices.send";
    private static readonly Uri Audience = new("https://identity.example/api/notices");

    private static ClaimsPrincipal Token(Action<List<Claim>>? claims = null, string scope = Scope, string audience = "https://identity.example/api/notices")
    {
        var list = new List<Claim> { new(ServiceClaimTypeConstants.ClientId, "svc"), new(OpenIddictConstants.Claims.Subject, "svc") };
        claims?.Invoke(list);
        return new ClaimsPrincipal(new ClaimsIdentity(list, "test")).SetScopes(scope).SetAudiences(audience);
    }

    private static async Task<bool> SucceedsAsync(ClaimsPrincipal principal, Uri? audience = null)
    {
        var requirement = new ServiceTokenRequirement(Scope, audience ?? Audience);
        var context = new AuthorizationHandlerContext([requirement], principal, null);
        await new ServiceTokenAuthorizationHandler().HandleAsync(context);
        return context.HasSucceeded;
    }

    [Fact]
    public async Task Handler_ShouldAdmitAServicesOwnToken() => (await SucceedsAsync(Token())).Should().BeTrue();

    [Fact]
    public async Task Handler_ShouldRefuseAPersonsToken_ThatCarriesASession()
        => (await SucceedsAsync(Token(claims => claims.Add(new Claim(SessionClaimTypeConstants.SessionId, Guid.NewGuid().ToString("D")))))).Should().BeFalse();

    [Fact]
    public async Task Handler_ShouldRefuseATokenActingForAPerson()
        => (await SucceedsAsync(Token(claims => claims.Add(new Claim(ServiceClaimTypeConstants.Actor, "{\"sub\":\"x\"}"))))).Should().BeFalse();

    [Fact]
    public async Task Handler_ShouldRefuseATokenWhoseSubjectIsNotItsClient()
        => (await SucceedsAsync(Token(claims => claims[1] = new Claim(OpenIddictConstants.Claims.Subject, "someone")))).Should().BeFalse();

    [Fact]
    public async Task Handler_ShouldRefuseAnotherScope() => (await SucceedsAsync(Token(scope: "other.scope"))).Should().BeFalse();

    [Fact]
    public async Task Handler_ShouldRefuseAnotherAudience() => (await SucceedsAsync(Token(audience: "https://other.example/"))).Should().BeFalse();

    [Fact]
    public async Task AddServiceTokenRoute_ShouldMakeAPolicyThatAdmitsNoToken_WhenTheSectionNamesNoAudience()
    {
        var configuration = new ConfigurationBuilder().Build();
        var services = new ServiceCollection().AddLogging().AddSingleton<IConfiguration>(configuration).AddAuthorization();
        services.AddServiceTokenRoute("Identity:Notices", Scope, "notices");
        await using var provider = services.BuildServiceProvider();

        var policy = await provider.GetRequiredService<IAuthorizationPolicyProvider>().GetPolicyAsync("notices");
        var result = await provider.GetRequiredService<IAuthorizationService>().AuthorizeAsync(Token(), policy!);

        policy!.Requirements.OfType<ServiceTokenRequirement>().Should().BeEmpty();
        result.Succeeded.Should().BeFalse();
    }

    [Fact]
    public async Task AddServiceTokenRoute_ShouldRegisterEachRoutesPolicyWithItsOwnAudience_AndOneHandler()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Identity:Notices:Audience"] = "https://identity.example/api/notices",
            ["Identity:Members:Audience"] = "https://identity.example/api/members",
        }).Build();
        var services = new ServiceCollection().AddLogging().AddSingleton<IConfiguration>(configuration).AddAuthorization();
        services.AddServiceTokenRoute("Identity:Notices", Scope, "notices").AddServiceTokenRoute("Identity:Members", "identity.members.read", "members");
        await using var provider = services.BuildServiceProvider();

        var policies = provider.GetRequiredService<IAuthorizationPolicyProvider>();
        var notices = await policies.GetPolicyAsync("notices");
        var members = await policies.GetPolicyAsync("members");

        notices!.Requirements.OfType<ServiceTokenRequirement>().Single().Should().Match<ServiceTokenRequirement>(r => r.Scope == Scope && r.Audience == Audience);
        members!.Requirements.OfType<ServiceTokenRequirement>().Single().Audience.Should().Be(new Uri("https://identity.example/api/members"));
        provider.GetServices<IAuthorizationHandler>().OfType<ServiceTokenAuthorizationHandler>().Should().ContainSingle();
    }
}
