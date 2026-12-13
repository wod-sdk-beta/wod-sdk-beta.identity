using Microsoft.AspNetCore.Identity;
using WoD.Sdk.Beta.Be.Identity.Core;

namespace WoD.Sdk.Beta.Be.Identity.PasswordHashing;

/// <summary>
/// The decoy hash an unknown identifier (or an account without a password) is verified against, so it costs one hash
/// like a known account. The hash is made once: when the host has started (<see cref="PasswordDecoyWarmup"/>), or by the
/// first request when no host warmed it. A failed attempt is not remembered, so a refused or faulted first hash is tried again.
/// </summary>
/// <remarks>
/// One lock order everywhere: a slot of the gate, then the decoy lock. The warm-up takes a slot like a request does, so it
/// never waits for a slot while it holds the lock that requests, which hold every slot, wait for.
/// </remarks>
/// <param name="hasher">The password hasher the real accounts use, so the decoy costs what a real verification costs.</param>
/// <param name="gate">The gate the verification waits at, as a real one does.</param>
public sealed class PasswordDecoy(IPasswordHasher<IdentityUserEntity> hasher, PasswordHashGate gate)
{
    private readonly IdentityUserEntity _user = new();
    private readonly Lock _sync = new();
    private string? _hash;

    /// <summary>Whether the decoy hash exists.</summary>
    internal bool IsWarm => Volatile.Read(ref _hash) is not null;

    /// <summary>Make the decoy hash now, unless it exists, under a slot of the gate; a refused wait is not remembered.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <exception cref="WoD.Sdk.Beta.Be.Foundation.Errors.AppException">429 <c>PasswordChecksBusy</c>: the gate refused the wait.</exception>
    internal async Task WarmAsync(CancellationToken cancellationToken)
    {
        if (IsWarm)
            return;

        // Slot first, then the lock: the hasher sees the held slot and asks for no second one.
        using (await gate.EnterAsync(cancellationToken).ConfigureAwait(false))
            _ = HashOf();
    }

    /// <summary>Spend one hash verification against the decoy, after waiting for a slot.</summary>
    /// <param name="password">The password the caller typed.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <exception cref="WoD.Sdk.Beta.Be.Foundation.Errors.AppException">429 <c>PasswordChecksBusy</c>: the gate refused the wait.</exception>
    public async Task VerifyAsync(string password, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(password);
        using (await gate.EnterAsync(cancellationToken).ConfigureAwait(false))
            hasher.VerifyHashedPassword(_user, HashOf(), password);
    }

    private string HashOf()
    {
        if (Volatile.Read(ref _hash) is { } ready)
            return ready;

        lock (_sync)
            return _hash ??= hasher.HashPassword(_user, Guid.NewGuid().ToString("N"));
    }
}
