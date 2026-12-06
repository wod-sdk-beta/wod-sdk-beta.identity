using Microsoft.EntityFrameworkCore;

namespace WoW.Two.Sdk.Beta.Be.Identity.Core.Organizations;

/// <summary>Accesses organizations and memberships through <see cref="IdentityDbContext"/>.</summary>
/// <param name="context">The identity context.</param>
public sealed class EfOrganizationRepository(IdentityDbContext context) : IOrganizationRepository
{
    private DbSet<IdentityOrganizationEntity> Organizations => context.Set<IdentityOrganizationEntity>();

    private DbSet<IdentityMembershipEntity> Memberships => context.Set<IdentityMembershipEntity>();

    /// <inheritdoc />
    public async Task CreateAsync(IdentityOrganizationEntity organization, IdentityMembershipEntity owner, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(organization);
        ArgumentNullException.ThrowIfNull(owner);
        Organizations.Add(organization);
        Memberships.Add(owner);
        await context.SaveChangesAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task UpdateAsync(IdentityOrganizationEntity organization, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(organization);
        if (context.Entry(organization).State == EntityState.Detached)
            Organizations.Update(organization);
        await context.SaveChangesAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task DeleteAsync(Guid organizationId, CancellationToken cancellationToken = default)
    {
        await using var transaction = context.Database.CurrentTransaction is null && context.Database.IsRelational()
            ? await context.Database.BeginTransactionAsync(cancellationToken)
            : null;
        await Memberships.Where(m => m.OrganizationId == organizationId).ExecuteDeleteAsync(cancellationToken);
        await Organizations.Where(o => o.Id == organizationId).ExecuteDeleteAsync(cancellationToken);
        if (transaction is not null)
            await transaction.CommitAsync(cancellationToken);
    }

    /// <inheritdoc />
    public Task<IdentityOrganizationEntity?> FindByIdAsync(Guid organizationId, CancellationToken cancellationToken = default)
        => Organizations.FirstOrDefaultAsync(o => o.Id == organizationId, cancellationToken);

    /// <inheritdoc />
    public Task<IdentityOrganizationEntity?> FindBySlugAsync(string slug, CancellationToken cancellationToken = default)
        => Organizations.FirstOrDefaultAsync(o => o.Slug == slug, cancellationToken);

    /// <inheritdoc />
    public async Task AddMembershipAsync(IdentityMembershipEntity membership, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(membership);
        Memberships.Add(membership);
        await context.SaveChangesAsync(cancellationToken);
    }

    /// <inheritdoc />
    public Task<IdentityMembershipEntity?> FindMembershipAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken = default)
        => Memberships.AsNoTracking().FirstOrDefaultAsync(m => m.OrganizationId == organizationId && m.UserId == userId, cancellationToken);

    /// <inheritdoc />
    public async Task<bool> ChangeRoleAsync(Guid organizationId, Guid userId, string role, CancellationToken cancellationToken = default)
        => await Memberships.Where(m => m.OrganizationId == organizationId && m.UserId == userId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(m => m.Role, role), cancellationToken) == 1;

    /// <inheritdoc />
    public async Task<bool> RemoveMembershipAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken = default)
        => await Memberships.Where(m => m.OrganizationId == organizationId && m.UserId == userId).ExecuteDeleteAsync(cancellationToken) == 1;

    /// <inheritdoc />
    public async Task<IReadOnlyList<IdentityMembershipEntity>> ListMembersAsync(Guid organizationId, CancellationToken cancellationToken = default)
        => await Memberships.AsNoTracking().Where(m => m.OrganizationId == organizationId).OrderBy(m => m.CreatedAt).ToListAsync(cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<OrganizationMembershipModel>> ListForUserAsync(Guid userId, CancellationToken cancellationToken = default)
        => await (from membership in Memberships.AsNoTracking()
                  join organization in Organizations.AsNoTracking() on membership.OrganizationId equals organization.Id
                  where membership.UserId == userId
                  orderby membership.CreatedAt
                  select new OrganizationMembershipModel
                  {
                      OrganizationId = organization.Id,
                      Name = organization.Name,
                      Slug = organization.Slug,
                      Role = membership.Role,
                      JoinedAt = membership.CreatedAt,
                  }).ToListAsync(cancellationToken);
}
