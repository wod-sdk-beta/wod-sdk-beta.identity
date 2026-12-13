using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Core.AccessChanges;
using WoD.Sdk.Beta.Be.Identity.Core.Organizations;
using WoD.Sdk.Beta.Be.Identity.Core.PersonalData;
using WoD.Sdk.Beta.Be.Identity.Core.Roles;
using WoD.Sdk.Beta.Be.Identity.Core.UserClaims;

namespace WoD.Sdk.Beta.Be.Identity.Tests.AccessChanges;

/// <summary>A writer of roles, claims, memberships or erasure cannot be built without the invalidator, so none skips an eviction in silence.</summary>
public sealed class WriterInvalidatorTests
{
    [Theory]
    [InlineData(typeof(RoleService))]
    [InlineData(typeof(UserRoleService))]
    [InlineData(typeof(UserClaimService))]
    [InlineData(typeof(OrganizationService))]
    [InlineData(typeof(UserPersonalDataService))]
    public void Writer_ShouldFailToBuild_WhenThePrincipalCacheInvalidatorIsNotRegistered(Type writer)
    {
        var services = new ServiceCollection();
        services.AddUserAccounts().AddRoles().AddUserClaims().AddOrganizations().AddPersonalData();
        services.RemoveAll<PrincipalCacheInvalidator>();

        // The container names the first service it cannot build in a chain: take away the other services that need the invalidator, so it names the writer.
        services.RemoveAll<IAccessChangeHandler>();
        services.RemoveAll<IPersonalDataExporter>();
        services.RemoveAll<IAccountDeletionHandler>();
        if (writer == typeof(UserRoleService))
            services.Replace(ServiceDescriptor.Scoped<RoleService>(_ => throw new NotSupportedException()));

        var thrown = Record.Exception(() => services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true }).Dispose());

        thrown.Should().NotBeNull("the container refuses a writer it cannot give an invalidator");
        thrown!.ToString().Should().Contain($"Unable to resolve service for type '{typeof(PrincipalCacheInvalidator).FullName}' while attempting to activate '{writer.FullName}'");
    }
}
