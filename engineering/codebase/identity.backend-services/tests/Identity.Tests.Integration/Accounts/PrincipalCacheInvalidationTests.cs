using System.Security.Claims;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using WoD.Sdk.Beta.Be.Caching.Core;
using WoD.Sdk.Beta.Be.Caching.Hybrid;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Core.AccessChanges;
using WoD.Sdk.Beta.Be.Identity.Core.Organizations;
using WoD.Sdk.Beta.Be.Identity.Core.PersonalData;
using WoD.Sdk.Beta.Be.Identity.Core.Roles;
using WoD.Sdk.Beta.Be.Identity.Core.UserClaims;

namespace WoD.Sdk.Beta.Be.Identity.Tests.Accounts;

/// <summary>
/// Every writer that changes what a cookie's claims say evicts the right tag, and only it: a sentinel entry stored under the
/// tags of two people and two roles goes when its tag is evicted, whichever writer ran, and stays otherwise. A user writer
/// evicts the person's tag; a role writer evicts the role's tag and no holder's, since the role tag already reaches them.
/// </summary>
public sealed class PrincipalCacheInvalidationTests
{
    [Theory]
    [InlineData("UserRoleService.AddToRoleAsync")]
    [InlineData("UserRoleService.RemoveFromRoleAsync")]
    [InlineData("UserClaimService.AddClaimsAsync")]
    [InlineData("UserClaimService.RemoveClaimAsync")]
    [InlineData("UserClaimService.ReplaceClaimAsync")]
    [InlineData("OrganizationService.CreateAsync")]
    [InlineData("OrganizationService.AddMemberAsync")]
    [InlineData("OrganizationService.ChangeRoleAsync")]
    [InlineData("OrganizationService.RemoveMemberAsync")]
    [InlineData("OrganizationService.DeleteAsync")]
    [InlineData("UserPersonalDataService.DeleteAsync")]
    [InlineData("UserPersonalDataService.DeleteAsync.NoOrganization")]
    [InlineData("RoleService.AddClaimAsync")]
    [InlineData("RoleService.RemoveClaimAsync")]
    [InlineData("RoleService.RenameAsync")]
    [InlineData("RoleService.DeleteAsync")]
    public async Task Writer_ShouldEvictItsTag_AndNoOther(string writer)
    {
        await using var host = AccountsHost.Create(
            slices => slices.AddRoles().AddUserClaims().AddOrganizations().AddPersonalData(),
            services: services => services.AddHybridCaching());
        var subject = await host.CreateUserAsync("subject");
        var owner = await host.CreateUserAsync("owner");
        var joiner = await host.CreateUserAsync("joiner");
        var bystander = await host.CreateUserAsync("bystander");
        await PrepareAsync(host, subject, owner);
        // The cache reads the host's clock, which stands still: an entry stored in the same instant as an eviction counts as older than it.
        host.Time.Advance(TimeSpan.FromSeconds(1));
        var cache = host.Provider.GetRequiredService<ICacheRepository>();
        var sentinels = new Dictionary<string, string>
        {
            ["subject"] = PrincipalCache.UserTag(subject.Id),
            ["owner"] = PrincipalCache.UserTag(owner.Id),
            ["joiner"] = PrincipalCache.UserTag(joiner.Id),
            ["bystander"] = PrincipalCache.UserTag(bystander.Id),
            ["role editor"] = PrincipalCache.RoleTag("editor"),
            ["role auditor"] = PrincipalCache.RoleTag("auditor"),
        };
        foreach (var (name, tag) in sentinels)
            await cache.SetAsync($"sentinel:{name}", "seed", new CacheEntryOptions { Expiration = TimeSpan.FromMinutes(10), Tags = [tag] });

        await using (var scope = host.Scope())
        {
            await RunAsync(writer, scope.ServiceProvider, subject, joiner);
        }

        var evicted = new List<string>();
        foreach (var name in sentinels.Keys)
        {
            if (await cache.GetOrCreateAsync($"sentinel:{name}", _ => ValueTask.FromResult("rebuilt")) == "rebuilt")
                evicted.Add(name);
        }

        evicted.Should().BeEquivalentTo(Expected(writer), $"{writer} evicts exactly the entries of the people and roles it changed");
    }

    private static string[] Expected(string writer) => writer switch
    {
        "UserRoleService.AddToRoleAsync" or "UserRoleService.RemoveFromRoleAsync" => ["subject"],
        "UserClaimService.AddClaimsAsync" or "UserClaimService.RemoveClaimAsync" or "UserClaimService.ReplaceClaimAsync" => ["subject"],
        "OrganizationService.CreateAsync" => ["joiner"],
        "OrganizationService.AddMemberAsync" => ["joiner"],
        "OrganizationService.ChangeRoleAsync" or "OrganizationService.RemoveMemberAsync" => ["subject"],
        "OrganizationService.DeleteAsync" => ["subject", "owner"],
        "UserPersonalDataService.DeleteAsync" => ["subject"],
        "UserPersonalDataService.DeleteAsync.NoOrganization" => ["joiner"],
        _ => ["role editor"],
    };

    /// <summary>A role <c>editor</c> the subject holds with a claim, a role <c>auditor</c> nobody holds, a user claim, and the organization <c>acme</c> of the owner with the subject in it.</summary>
    private static async Task PrepareAsync(AccountsHost host, IdentityUserEntity subject, IdentityUserEntity owner)
    {
        await using var scope = host.Scope();
        var services = scope.ServiceProvider;
        var roles = services.GetRequiredService<RoleService>();
        (await roles.CreateAsync(new IdentityRoleEntity { Name = "editor" })).IsSuccess.Should().BeTrue();
        (await roles.CreateAsync(new IdentityRoleEntity { Name = "auditor" })).IsSuccess.Should().BeTrue();
        await roles.AddClaimAsync((await roles.FindByNameAsync("editor"))!, new Claim("perm", "publish"));
        (await services.GetRequiredService<UserRoleService>().AddToRoleAsync(subject, "editor")).IsSuccess.Should().BeTrue();
        await services.GetRequiredService<UserClaimService>().AddClaimsAsync(subject, [new Claim("tier", "gold")]);
        var organizations = services.GetRequiredService<OrganizationService>();
        var acme = new IdentityOrganizationEntity { Name = "Acme", Slug = "acme" };
        (await organizations.CreateAsync(acme, owner)).IsSuccess.Should().BeTrue();
        (await organizations.AddMemberAsync(acme, subject, OrganizationRoleConstants.Editor)).IsSuccess.Should().BeTrue();
    }

    private static async Task RunAsync(string writer, IServiceProvider services, IdentityUserEntity subject, IdentityUserEntity joiner)
    {
        var roles = services.GetRequiredService<RoleService>();
        var organizations = services.GetRequiredService<OrganizationService>();
        var acme = (await organizations.FindBySlugAsync("acme"))!;
        var editor = (await roles.FindByNameAsync("editor"))!;
        var result = writer switch
        {
            "UserRoleService.AddToRoleAsync" => await services.GetRequiredService<UserRoleService>().AddToRoleAsync(subject, "auditor"),
            "UserRoleService.RemoveFromRoleAsync" => await services.GetRequiredService<UserRoleService>().RemoveFromRoleAsync(subject, "editor"),
            "UserClaimService.AddClaimsAsync" => await services.GetRequiredService<UserClaimService>().AddClaimsAsync(subject, [new Claim("team", "red")]),
            "UserClaimService.RemoveClaimAsync" => await services.GetRequiredService<UserClaimService>().RemoveClaimAsync(subject, new Claim("tier", "gold")),
            "UserClaimService.ReplaceClaimAsync" => await services.GetRequiredService<UserClaimService>().ReplaceClaimAsync(subject, new Claim("tier", "gold"), new Claim("tier", "silver")),
            "OrganizationService.CreateAsync" => await organizations.CreateAsync(new IdentityOrganizationEntity { Name = "Beta", Slug = "beta" }, joiner),
            "OrganizationService.AddMemberAsync" => await organizations.AddMemberAsync(acme, joiner, OrganizationRoleConstants.Editor),
            "OrganizationService.ChangeRoleAsync" => await organizations.ChangeRoleAsync(acme, subject, OrganizationRoleConstants.Admin),
            "OrganizationService.RemoveMemberAsync" => await organizations.RemoveMemberAsync(acme, subject),
            "OrganizationService.DeleteAsync" => await organizations.DeleteAsync(acme),
            "UserPersonalDataService.DeleteAsync" => await EraseAsync(services, subject),
            "UserPersonalDataService.DeleteAsync.NoOrganization" => await EraseAsync(services, joiner),
            "RoleService.AddClaimAsync" => await roles.AddClaimAsync(editor, new Claim("perm", "review")),
            "RoleService.RemoveClaimAsync" => await roles.RemoveClaimAsync(editor, new Claim("perm", "publish")),
            "RoleService.RenameAsync" => await roles.RenameAsync(editor, "publisher"),
            "RoleService.DeleteAsync" => await roles.DeleteAsync(editor),
            _ => throw new ArgumentOutOfRangeException(nameof(writer), writer, "Unknown writer."),
        };
        result.IsSuccess.Should().BeTrue(string.Join(", ", result.Errors.Select(error => error.Description)));
    }

    private static async Task<IdentityResult> EraseAsync(IServiceProvider services, IdentityUserEntity subject)
    {
        await services.GetRequiredService<UserPersonalDataService>().DeleteAsync(subject);
        return IdentityResult.Success;
    }
}
