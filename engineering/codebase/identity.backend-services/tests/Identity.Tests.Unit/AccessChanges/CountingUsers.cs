using WoD.Sdk.Beta.Be.Identity.Core;

namespace WoD.Sdk.Beta.Be.Identity.Tests.AccessChanges;

/// <summary>An <see cref="IUserRepository"/> over a few people that counts every load by id and keeps the tokens it was called with.</summary>
/// <param name="people">The only people the store holds.</param>
internal sealed class CountingUsers(params IdentityUserEntity[] people) : IUserRepository
{
    public int Reads { get; private set; }

    public List<CancellationToken> Tokens { get; } = [];

    public Task<IdentityUserEntity?> FindByIdAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        Reads++;
        Tokens.Add(cancellationToken);
        return Task.FromResult(people.FirstOrDefault(person => person.Id == userId));
    }

    public Task CreateAsync(IdentityUserEntity user, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task UpdateAsync(IdentityUserEntity user, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<IdentityUserEntity?> FindByNormalizedUserNameAsync(string normalizedUserName, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<IdentityUserEntity?> FindByNormalizedEmailAsync(string normalizedEmail, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<IdentityUserEntity?> FindByConfirmedPhoneNumberAsync(string phoneNumber, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<bool> CountFailedAttemptAsync(IdentityUserEntity user, int maxFailedAttempts, DateTimeOffset lockoutEnd, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task ResetFailedAttemptsAsync(IdentityUserEntity user, CancellationToken cancellationToken = default) => throw new NotSupportedException();
}
