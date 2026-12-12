using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace WoD.Sdk.Beta.Be.Identity.Core.Tokens;

/// <summary>Accesses stored user tokens through <see cref="IdentityDbContext"/>.</summary>
/// <param name="context">The identity context.</param>
public sealed class EfUserTokenRepository(IdentityDbContext context) : IUserTokenRepository
{
    private DbSet<IdentityUserTokenEntity> Tokens => context.Set<IdentityUserTokenEntity>();

    /// <inheritdoc />
    public async Task<string?> GetAsync(Guid userId, string provider, string name, CancellationToken cancellationToken = default)
        => (await FindAsync(userId, provider, name, cancellationToken))?.Value;

    /// <inheritdoc />
    public async Task SetAsync(Guid userId, string provider, string name, string value, CancellationToken cancellationToken = default)
    {
        var token = await FindAsync(userId, provider, name, cancellationToken);
        if (token is null)
            Tokens.Add(new IdentityUserTokenEntity { UserId = userId, Provider = provider, Name = name, Value = value });
        else
            token.Value = value;

        await context.SaveChangesAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task RemoveAsync(Guid userId, string provider, string name, CancellationToken cancellationToken = default)
    {
        if (await FindAsync(userId, provider, name, cancellationToken) is not { } token)
            return;

        Tokens.Remove(token);
        await context.SaveChangesAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<bool> TryReplaceAsync(Guid userId, string provider, string name, string? expected, string value, CancellationToken cancellationToken = default)
    {
        if (expected is null)
        {
            Tokens.Add(new IdentityUserTokenEntity { UserId = userId, Provider = provider, Name = name, Value = value });
            try
            {
                await context.SaveChangesAsync(cancellationToken);
                return true;
            }
            catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                context.ChangeTracker.Clear();
                return false;
            }
        }

        var replaced = await Tokens
            .Where(token => token.UserId == userId && token.Provider == provider && token.Name == name && token.Value == expected)
            .ExecuteUpdateAsync(set => set.SetProperty(token => token.Value, value), cancellationToken);

        // The bulk update bypasses the tracker, so a tracked copy would keep the old value.
        foreach (var entry in context.ChangeTracker.Entries<IdentityUserTokenEntity>().Where(entry => entry.Entity.UserId == userId && entry.Entity.Provider == provider && entry.Entity.Name == name).ToList())
            entry.State = EntityState.Detached;

        return replaced == 1;
    }

    private async Task<IdentityUserTokenEntity?> FindAsync(Guid userId, string provider, string name, CancellationToken cancellationToken)
        => await Tokens.FindAsync([userId, provider, name], cancellationToken);
}
