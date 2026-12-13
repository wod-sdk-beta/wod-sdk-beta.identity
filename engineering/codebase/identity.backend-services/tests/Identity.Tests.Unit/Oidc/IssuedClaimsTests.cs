using System.Security.Claims;
using AwesomeAssertions;
using OpenIddict.Abstractions;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Core.Organizations;
using WoD.Sdk.Beta.Be.Identity.OidcServer;

namespace WoD.Sdk.Beta.Be.Identity.Tests.Oidc;

// The Providers package's Identity.Claims namespace would shadow OpenIddict's claim names here.
using Claims = OpenIddict.Abstractions.OpenIddictConstants.Claims;
using Scopes = OpenIddict.Abstractions.OpenIddictConstants.Scopes;

/// <summary>The claims discovery lists are the claims the server issues, and a grant without a stamp is not current.</summary>
public sealed class IssuedClaimsTests
{
    private const string StampType = "AspNet.Identity.SecurityStamp";
    private static readonly OidcClientProfile Client = new("wheelhouse", "wheelhouse-api", PermissionNamespace: null);

    [Fact]
    public void IssuedClaimTypes_ShouldHoldEveryClaimTheMapperWrites()
    {
        var user = new IdentityUserEntity
        {
            Id = Guid.CreateVersion7(), UserName = "alice", DisplayName = "Alice", Email = "alice@example.test", IsEmailConfirmed = true,
            PhoneNumber = "+998901234567", IsPhoneNumberConfirmed = true, SecurityStamp = "stamp-1",
        };
        var identity = OidcClaimMapper.CreateIdentity(Client, [Scopes.OpenId, Scopes.Profile], ["pwd"], DateTimeOffset.UnixEpoch, Guid.CreateVersion7());
        OidcClaimMapper.SetPersonClaims(identity, user, StampType);
        OidcClaimMapper.SetOrganizationClaims(
            identity,
            [new OrganizationMembershipModel { OrganizationId = Guid.CreateVersion7(), Name = "Org", Slug = "org", Role = "owner", JoinedAt = DateTimeOffset.UnixEpoch }],
            _ => ["wheelhouse:deploy"],
            permissionNamespace: null,
            preferred: null);

        // ApplyAsync adds picture from the picture store; the link itself is not under test.
        identity.SetClaim(Claims.Picture, "https://identity.example.test/api/account/picture/1");

        // The stamp stays inside codes and refresh tokens, and OpenIddict's own oi_* claims never reach a token.
        var written = identity.Claims.Select(claim => claim.Type).Where(type => type != StampType && !type.StartsWith("oi_", StringComparison.Ordinal)).Distinct().ToArray();

        OidcClaimMapper.IssuedClaimTypes.Should().Contain(written, "discovery lists what the tokens carry");
        OidcClaimMapper.IssuedClaimTypes.Should().BeEquivalentTo(
        [
            "sub", "sid", "name", "picture", "email", "email_verified", "phone_number", "phone_number_verified", "amr", "auth_time",
            "org_id", "org_name", "org_slug", "org_role", "org_permission", "act",
        ]);
    }

    [Fact]
    public void IsStampCurrent_ShouldRefuseAMissingStamp_WhenTheAccountHasOne()
        => OidcServerEndpointRouteBuilderExtensions.IsStampCurrent(grantStamp: null, accountStamp: "stamp-1", requiresStamp: true).Should().BeFalse();

    [Fact]
    public void IsStampCurrent_ShouldPassAMissingStamp_WhenTheAccountHasNone()
    {
        OidcServerEndpointRouteBuilderExtensions.IsStampCurrent(grantStamp: null, accountStamp: null, requiresStamp: true).Should().BeTrue();
        OidcServerEndpointRouteBuilderExtensions.IsStampCurrent(grantStamp: null, accountStamp: "", requiresStamp: true).Should().BeTrue();
    }

    [Fact]
    public void IsStampCurrent_ShouldPassAMissingStamp_WhenTheTokenNeverCarriesOne()
        => OidcServerEndpointRouteBuilderExtensions.IsStampCurrent(grantStamp: null, accountStamp: "stamp-1", requiresStamp: false).Should().BeTrue(
            "an access token holds no stamp, so userinfo and token exchange cannot demand one");

    [Fact]
    public void IsStampCurrent_ShouldCompareAPresentStamp()
    {
        OidcServerEndpointRouteBuilderExtensions.IsStampCurrent(grantStamp: "stamp-1", accountStamp: "stamp-1", requiresStamp: true).Should().BeTrue();
        OidcServerEndpointRouteBuilderExtensions.IsStampCurrent(grantStamp: "stamp-1", accountStamp: "stamp-2", requiresStamp: true).Should().BeFalse();
        OidcServerEndpointRouteBuilderExtensions.IsStampCurrent(grantStamp: "stamp-1", accountStamp: null, requiresStamp: false).Should().BeFalse();
    }
}
