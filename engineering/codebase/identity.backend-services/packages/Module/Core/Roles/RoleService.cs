using System.Security.Claims;
using WoD.Sdk.Beta.Be.Foundation.Naming;
using WoD.Sdk.Beta.Be.Identity.Core.AccessChanges;

namespace WoD.Sdk.Beta.Be.Identity.Core.Roles;

/// <summary>Provides role administration: create, rename, delete and find roles, and manage the claims a role grants.</summary>
/// <param name="repository">The role repository.</param>
/// <param name="time">The clock new ids take their instant from.</param>
/// <param name="invalidator">Evicts the cached principals of a role's holders after a change; required, since a writer built without it would skip every eviction in silence.</param>
public sealed class RoleService(IRoleRepository repository, TimeProvider time, PrincipalCacheInvalidator invalidator)
{
    /// <summary>Create a role with a unique case-insensitive name, assigning a uuid v7 id when it has none.</summary>
    /// <param name="role">The role.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<IdentityResult> CreateAsync(IdentityRoleEntity role, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(role);
        var check = await CheckNameAsync(role, role.Name, cancellationToken);
        if (!check.IsSuccess)
            return check;

        if (role.Id == Guid.Empty)
            role.Id = Guid.CreateVersion7(time.GetUtcNow());
        role.NormalizedName = role.Name.ToCanonical();
        await repository.CreateAsync(role, cancellationToken);
        return IdentityResult.Success;
    }

    /// <summary>Rename a role, keeping names unique.</summary>
    /// <param name="role">The role.</param>
    /// <param name="name">The new name.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<IdentityResult> RenameAsync(IdentityRoleEntity role, string name, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(role);
        var check = await CheckNameAsync(role, name, cancellationToken);
        if (!check.IsSuccess)
            return check;

        var previous = role.Name;
        role.Name = name;
        role.NormalizedName = name.ToCanonical();
        await repository.UpdateAsync(role, cancellationToken);

        // The holders' entries carry the old name's tag.
        await InvalidateAsync(previous, cancellationToken);
        return IdentityResult.Success;
    }

    /// <summary>Delete a role with its claims and memberships.</summary>
    /// <param name="role">The role.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<IdentityResult> DeleteAsync(IdentityRoleEntity role, CancellationToken cancellationToken = default)
    {
        await repository.DeleteAsync(role, cancellationToken);
        await InvalidateAsync(role.Name, cancellationToken);
        return IdentityResult.Success;
    }

    /// <summary>Find a role by id, or null.</summary>
    /// <param name="roleId">The role id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task<IdentityRoleEntity?> FindByIdAsync(Guid roleId, CancellationToken cancellationToken = default)
        => repository.FindByIdAsync(roleId, cancellationToken);

    /// <summary>Find a role by name (case-insensitive), or null.</summary>
    /// <param name="name">The role name.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task<IdentityRoleEntity?> FindByNameAsync(string name, CancellationToken cancellationToken = default)
        => repository.FindByNormalizedNameAsync(name.ToCanonical() ?? string.Empty, cancellationToken);

    /// <summary>The claims the role grants its members.</summary>
    /// <param name="role">The role.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task<IReadOnlyList<Claim>> GetClaimsAsync(IdentityRoleEntity role, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(role);
        return repository.GetClaimsAsync(role.Id, cancellationToken);
    }

    /// <summary>Grant a claim to every member of the role, from their next sign-in.</summary>
    /// <param name="role">The role.</param>
    /// <param name="claim">The claim.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<IdentityResult> AddClaimAsync(IdentityRoleEntity role, Claim claim, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(role);
        await repository.AddClaimAsync(role.Id, claim, cancellationToken);
        await InvalidateAsync(role.Name, cancellationToken);
        return IdentityResult.Success;
    }

    /// <summary>Withdraw a claim from the role; principals issued earlier keep it until they expire.</summary>
    /// <param name="role">The role.</param>
    /// <param name="claim">The claim.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<IdentityResult> RemoveClaimAsync(IdentityRoleEntity role, Claim claim, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(role);
        await repository.RemoveClaimAsync(role.Id, claim, cancellationToken);
        await InvalidateAsync(role.Name, cancellationToken);
        return IdentityResult.Success;
    }

    private Task InvalidateAsync(string? roleName, CancellationToken cancellationToken)
        => !string.IsNullOrWhiteSpace(roleName) ? invalidator.InvalidateRoleAsync(roleName, cancellationToken) : Task.CompletedTask;

    private async Task<IdentityResult> CheckNameAsync(IdentityRoleEntity role, string? name, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(name))
            return IdentityUserExtensions.Failure(IdentityErrorCodeConstants.RoleNameRequired, "A role name is required.");

        var holder = await repository.FindByNormalizedNameAsync(name.ToCanonical()!, cancellationToken);
        return holder is not null && holder.Id != role.Id
            ? IdentityUserExtensions.Failure(IdentityErrorCodeConstants.DuplicateRoleName, $"Role name '{name}' is already taken.", IdentityUserExtensions.Param("RoleName", name))
            : IdentityResult.Success;
    }
}
