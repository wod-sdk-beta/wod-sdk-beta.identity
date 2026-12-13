using Microsoft.EntityFrameworkCore;
using WoD.Sdk.Beta.Be.Data.EntityFrameworkCore.Uniqueness.Extensions;
using WoD.Sdk.Beta.Be.Identity.Core.Phones;

namespace WoD.Sdk.Beta.Be.Identity.Core;

/// <summary>Accesses user entities through the Module's <see cref="IdentityDbContext"/>.</summary>
/// <remarks>Every lookup sees live accounts only: the context hides rows whose <see cref="IdentityUserEntity.DeletedAt"/> is set.</remarks>
public sealed class EfUserRepository : IUserRepository
{
    private readonly IdentityDbContext _context;

    /// <summary>Create the store over <paramref name="context"/>.</summary>
    /// <param name="context">The identity context.</param>
    public EfUserRepository(IdentityDbContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
    }

    /// <summary>
    /// Saves <paramref name="user"/> and turns a refusal by the user-name or the confirmed-phone index into its exception. Idle, the
    /// whole tracker is cleared on a refusal; inside a unit it never is, because that would detach the rows the outer unit tracks
    /// (and a refusal outside a savepoint would abort the transaction), so the save runs under the be sdk's savepoint and only
    /// <paramref name="user"/> is detached.
    /// </summary>
    private async Task SaveUniqueAsync(IdentityUserEntity user, CancellationToken cancellationToken)
    {
        if (_context.Database.CurrentTransaction is not null)
        {
            await SaveUniqueInUnitAsync(user, cancellationToken);
            return;
        }

        try
        {
            await _context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (DuplicatePhoneException.IsViolation(exception))
        {
            _context.ChangeTracker.Clear();
            throw new DuplicatePhoneException();
        }
        catch (DbUpdateException exception) when (DuplicateUserNameException.IsViolation(exception))
        {
            _context.ChangeTracker.Clear();
            throw new DuplicateUserNameException();
        }
    }

    private async Task SaveUniqueInUnitAsync(IdentityUserEntity user, CancellationToken cancellationToken)
    {
        try
        {
            // An inserted user the index refused comes back as false, detached; the savepoint keeps the transaction usable either way.
            if (await _context.TrySaveChangesUniqueAsync(user, constraintName: null, cancellationToken))
                return;
        }
        catch (DbUpdateException exception) when (DuplicatePhoneException.IsViolation(exception))
        {
            // An updated user is rethrown by the helper after the savepoint rolled back: let it go, as an inserted one does.
            _context.Entry(user).State = EntityState.Detached;
            throw new DuplicatePhoneException();
        }
        catch (DbUpdateException exception) when (DuplicateUserNameException.IsViolation(exception))
        {
            _context.Entry(user).State = EntityState.Detached;
            throw new DuplicateUserNameException();
        }

        // The helper does not say which index refused: the holder of the value does.
        if (user.NormalizedUserName is { } userName && await FindByNormalizedUserNameAsync(userName, cancellationToken) is not null)
            throw new DuplicateUserNameException();
        if (user.PhoneNumber is { } phoneNumber && await FindByConfirmedPhoneNumberAsync(phoneNumber, cancellationToken) is not null)
            throw new DuplicatePhoneException();

        throw new InvalidOperationException("A unique index refused the user, yet no live account holds its user name or its confirmed phone number.");
    }

    private DbSet<IdentityUserEntity> Users => _context.Set<IdentityUserEntity>();

    /// <inheritdoc />
    public async Task CreateAsync(IdentityUserEntity user, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        Users.Add(user);
        await SaveUniqueAsync(user, cancellationToken);
    }

    /// <inheritdoc />
    public async Task UpdateAsync(IdentityUserEntity user, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);

        var entry = _context.Entry(user);
        if (entry.State == EntityState.Detached)
        {
            var tracked = _context.ChangeTracker
                .Entries<IdentityUserEntity>()
                .FirstOrDefault(candidate =>
                    candidate.State != EntityState.Detached
                    && candidate.Entity.Id == user.Id);

            if (tracked is not null)
            {
                throw new InvalidOperationException(
                    $"Cannot update a detached '{typeof(IdentityUserEntity).Name}' while another instance with key '{user.Id}' is tracked. "
                    + "Apply accepted changes to the tracked instance.");
            }

            Users.Update(user);
        }

        // Attach first: a detached user's loaded stamp becomes the original value the concurrency check compares.
        user.ConcurrencyStamp = Guid.NewGuid().ToString();
        await SaveUniqueAsync(user, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IdentityUserEntity?> FindByIdAsync(Guid userId, CancellationToken cancellationToken = default)
        => await Users.FindAsync([userId], cancellationToken);

    /// <inheritdoc />
    public Task<IdentityUserEntity?> FindByNormalizedUserNameAsync(string normalizedUserName, CancellationToken cancellationToken = default)
        => Users.FirstOrDefaultAsync(u => u.NormalizedUserName == normalizedUserName, cancellationToken);

    /// <inheritdoc />
    public Task<IdentityUserEntity?> FindByNormalizedEmailAsync(string normalizedEmail, CancellationToken cancellationToken = default)
        => Users.FirstOrDefaultAsync(u => u.NormalizedEmail == normalizedEmail, cancellationToken);

    /// <inheritdoc />
    public Task<IdentityUserEntity?> FindByConfirmedPhoneNumberAsync(string phoneNumber, CancellationToken cancellationToken = default)
        => Users.FirstOrDefaultAsync(u => u.PhoneNumber == phoneNumber && u.IsPhoneNumberConfirmed, cancellationToken);

    /// <inheritdoc />
    /// <remarks>
    /// Two conditional updates: the increment, then the lock of a row whose count reached the limit, which only one
    /// concurrent attempt can still find. Neither touches the concurrency stamp, so a parallel request's save of the same
    /// account is not refused.
    /// </remarks>
    public async Task<bool> CountFailedAttemptAsync(IdentityUserEntity user, int maxFailedAttempts, DateTimeOffset lockoutEnd, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        var userId = user.Id;
        var isCounted = await Users
            .Where(u => u.Id == userId && u.IsLockoutEnabled)
            .ExecuteUpdateAsync(setters => setters.SetProperty(u => u.AccessFailedCount, u => u.AccessFailedCount + 1), cancellationToken) == 1;
        if (!isCounted)
            return false;

        var isLocked = await Users
            .Where(u => u.Id == userId && u.AccessFailedCount >= maxFailedAttempts)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(u => u.AccessFailedCount, 0)
                .SetProperty(u => u.LockoutEnd, lockoutEnd), cancellationToken) == 1;
        await ReloadLockoutAsync(user, cancellationToken);
        return isLocked;
    }

    /// <inheritdoc />
    public async Task ResetFailedAttemptsAsync(IdentityUserEntity user, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        var userId = user.Id;
        await Users
            .Where(u => u.Id == userId && u.AccessFailedCount != 0)
            .ExecuteUpdateAsync(setters => setters.SetProperty(u => u.AccessFailedCount, 0), cancellationToken);
        await ReloadLockoutAsync(user, cancellationToken);
    }

    /// <summary>Copy the stored count and lockout end onto <paramref name="user"/> as unchanged values, so no later save writes them back.</summary>
    private async Task ReloadLockoutAsync(IdentityUserEntity user, CancellationToken cancellationToken)
    {
        var userId = user.Id;
        var stored = await Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new { u.AccessFailedCount, u.LockoutEnd })
            .FirstOrDefaultAsync(cancellationToken);
        if (stored is null)
            return;

        var entry = _context.Entry(user);
        if (entry.State == EntityState.Detached)
        {
            user.AccessFailedCount = stored.AccessFailedCount;
            user.LockoutEnd = stored.LockoutEnd;
            return;
        }

        var count = entry.Property(u => u.AccessFailedCount);
        count.CurrentValue = count.OriginalValue = stored.AccessFailedCount;
        count.IsModified = false;
        var end = entry.Property(u => u.LockoutEnd);
        end.CurrentValue = end.OriginalValue = stored.LockoutEnd;
        end.IsModified = false;
    }
}
