using AwesomeAssertions;
using WoD.Sdk.Beta.Be.Identity.Claims;

namespace WoD.Sdk.Beta.Be.Identity.Tests.OAuth;

/// <summary>The built-in claim specs cover the four kept upstream providers and no removed one.</summary>
public sealed class ClaimProviderSpecFactoryTests
{
    [Fact]
    public void BuiltIn_ShouldHoldASpecForEachKeptProviderOnly()
        => ClaimProviderSpecFactory.BuiltIn().Select(spec => spec.Scheme).Should().BeEquivalentTo("GitHub", "Google", "Microsoft", "Apple");

    [Fact]
    public void CreateDefault_ShouldKeyTheKeptSpecsByTheirSchemeIgnoringCase_AndHoldNoRemovedProvider()
    {
        var specs = ClaimProviderSpecFactory.CreateDefault();

        specs.Keys.Should().BeEquivalentTo("GitHub", "Google", "Microsoft", "Apple");
        specs["github"].Scheme.Should().Be("GitHub");
        specs.ContainsKey("Facebook").Should().BeFalse();
    }
}
