using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using WoD.Sdk.Beta.Be.Foundation.Options;
using WoD.Sdk.Beta.Be.Identity.Core.PersonalData;
using WoD.Sdk.Beta.Be.Identity.Members;

namespace WoD.Sdk.Beta.Be.Identity.Core.Organizations;

/// <summary>Opts the organizations slice into an identity registration.</summary>
public static class OrganizationIdentityBuilderExtensions
{
    /// <summary>
    /// Registers <see cref="OrganizationService"/> and the repository over <c>identity_organizations</c> and
    /// <c>identity_memberships</c>. Roles and their permissions come from <paramref name="configure"/>, then the host section
    /// <c>Identity:Organizations</c>. Principals then carry organization role and permission claims, and services read the
    /// members through the in-process <see cref="IMemberBroker"/> (<see cref="IdentityCoreMemberBroker"/>).
    /// </summary>
    /// <param name="builder">The identity builder.</param>
    /// <param name="configure">The owner role and the other roles with their permissions.</param>
    public static IdentityBuilder AddOrganizations(this IdentityBuilder builder, Action<OrganizationOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.AddModuleOptions(
            OrganizationOptions.SectionName,
            configure,
            options => options
                .Validate(
                    o => o.Roles.Keys.All(name => OrganizationRoleConstants.Find(name) is not null),
                    "Identity:Organizations:Roles names a role outside the catalog (owner, admin, editor, viewer, billing); an app adds permissions to these roles, never a role of its own."));
        builder.Services.TryAddScoped<IOrganizationRepository, EfOrganizationRepository>();
        builder.Services.TryAddSingleton(TimeProvider.System);
        builder.Services.TryAddScoped<OrganizationService>();
        builder.Services.TryAddScoped<IMemberBroker, IdentityCoreMemberBroker>();
        builder.Services.TryAddEnumerable(ServiceDescriptor.Scoped<IPersonalDataExporter, OrganizationPersonalDataExporter>());
        return builder;
    }
}
