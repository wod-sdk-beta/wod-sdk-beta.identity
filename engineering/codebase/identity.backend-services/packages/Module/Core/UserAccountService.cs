using System.Net.Mail;
using WoD.Sdk.Beta.Be.Foundation.Naming;
using WoD.Sdk.Beta.Be.Identity.Core.Sessions;
using WoD.Sdk.Beta.Be.Identity.Core.Phones;

namespace WoD.Sdk.Beta.Be.Identity.Core;

/// <summary>
/// Provides the app-facing account operations over the identity slices. Core composes only <see cref="IUserRepository"/>
/// (normalize keys, enforce uniqueness, stamp security/concurrency); optional slices extend it. Replaces ASP.NET Identity's
/// <c>UserManager</c> god-object: capabilities not registered are simply absent rather than silently no-op.
/// </summary>
/// <param name="repository">The core user store.</param>
/// <param name="options">Identity options.</param>
/// <param name="time">The clock new ids take their instant from.</param>
/// <param name="sessions">The sessions slice, which a rotation or a deletion ends at once; null without it.</param>
public sealed class UserAccountService(IUserRepository repository, IdentityCoreOptions options, TimeProvider time, UserSessionService? sessions = null)
{
    /// <summary>The longest user name the store keeps.</summary>
    public const int UserNameMaxLength = 256;

    /// <summary>The longest email the store keeps.</summary>
    public const int EmailMaxLength = 320;

    /// <summary>
    /// Create a user: check the user name and email fit the store, assign a uuid v7 id when it has none, normalize keys,
    /// stamp security/concurrency, enforce unique user name (and email when required), then persist. A user name over
    /// <see cref="UserNameMaxLength"/> characters or an email that is no plain address of at most
    /// <see cref="EmailMaxLength"/> characters is refused before anything persists. A phone number another live account
    /// already holds confirmed (a parallel first sign-up won it) answers <see cref="IdentityErrorCodeConstants.DuplicatePhone"/>;
    /// a user name another account takes after the check answers <see cref="IdentityErrorCodeConstants.DuplicateUserName"/>.
    /// </summary>
    /// <param name="user">The user to create.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<IdentityResult> CreateAsync(IdentityUserEntity user, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (string.IsNullOrWhiteSpace(user.UserName))
            return IdentityUserExtensions.Failure(IdentityErrorCodeConstants.UserNameRequired, "A user name is required.");
        if (user.UserName.Length > UserNameMaxLength)
            return IdentityUserExtensions.Failure(IdentityErrorCodeConstants.InvalidUserName, $"User names must be at most {UserNameMaxLength} characters.", IdentityUserExtensions.Param("MaxLength", UserNameMaxLength));
        if (user.Email is not null && !IsEmailAddress(user.Email))
            return IdentityUserExtensions.Failure(IdentityErrorCodeConstants.InvalidEmail, "Enter a valid email address.");

        if (user.Id == Guid.Empty)
            user.Id = Guid.CreateVersion7(time.GetUtcNow());
        ApplyNormalization(user);
        user.SecurityStamp ??= NewStamp();
        user.ConcurrencyStamp ??= NewStamp();
        user.IsLockoutEnabled = options.Lockout.IsEnabledForNewUsers;

        if (await repository.FindByNormalizedUserNameAsync(user.NormalizedUserName!, cancellationToken) is not null)
            return IdentityUserExtensions.Failure(IdentityErrorCodeConstants.DuplicateUserName, $"User name '{user.UserName}' is already taken.", IdentityUserExtensions.Param("UserName", user.UserName));

        if (await IsEmailTakenAsync(user.NormalizedEmail, cancellationToken: cancellationToken))
            return IdentityUserExtensions.Failure(IdentityErrorCodeConstants.DuplicateEmail, $"Email '{user.Email}' is already taken.", IdentityUserExtensions.Param("Email", user.Email));

        try
        {
            await repository.CreateAsync(user, cancellationToken);
        }
        catch (DuplicatePhoneException)
        {
            return IdentityUserExtensions.Failure(IdentityErrorCodeConstants.DuplicatePhone, "The phone number belongs to another account.");
        }
        catch (DuplicateUserNameException)
        {
            return IdentityUserExtensions.Failure(IdentityErrorCodeConstants.DuplicateUserName, $"User name '{user.UserName}' is already taken.", IdentityUserExtensions.Param("UserName", user.UserName));
        }

        return IdentityResult.Success;
    }

    /// <summary>Re-normalize keys and persist changes to an existing user.</summary>
    /// <param name="user">The user to update.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<IdentityResult> UpdateAsync(IdentityUserEntity user, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        ApplyNormalization(user);
        try
        {
            await repository.UpdateAsync(user, cancellationToken);
        }
        catch (DuplicatePhoneException)
        {
            return IdentityUserExtensions.Failure(IdentityErrorCodeConstants.DuplicatePhone, "The phone number belongs to another account.");
        }
        catch (DuplicateUserNameException)
        {
            return IdentityUserExtensions.Failure(IdentityErrorCodeConstants.DuplicateUserName, $"User name '{user.UserName}' is already taken.", IdentityUserExtensions.Param("UserName", user.UserName));
        }

        return IdentityResult.Success;
    }

    /// <summary>Rotate the security stamp and persist it, voiding every cookie, token and purpose token bound to the old stamp.</summary>
    /// <param name="user">The user to sign out everywhere.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<IdentityResult> RotateSecurityStampAsync(IdentityUserEntity user, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        await repository.RotateSecurityStampAsync(user, sessions, cancellationToken);
        return IdentityResult.Success;
    }

    /// <summary>Whether another account holds <paramref name="normalizedEmail"/> while unique emails are required.</summary>
    /// <param name="normalizedEmail">The normalized email to test; null or empty is never taken.</param>
    /// <param name="owner">The account allowed to hold it already, when re-confirming its own address.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<bool> IsEmailTakenAsync(string? normalizedEmail, IdentityUserEntity? owner = null, CancellationToken cancellationToken = default)
    {
        if (!options.User.IsUniqueEmailRequired || string.IsNullOrEmpty(normalizedEmail))
            return false;

        var holder = await repository.FindByNormalizedEmailAsync(normalizedEmail, cancellationToken);
        return holder is not null && (owner is null || holder.Id != owner.Id);
    }

    /// <summary>Delete a user: a soft delete that keeps the row, so no lookup, sign-in or token finds the account again.</summary>
    /// <remarks>
    /// Its user name and email become free for a new account, and its sessions end at once. Memberships stay on the row, so no
    /// access change is told; erasing personal data, which tells it, is <c>UserPersonalDataService.DeleteAsync</c>.
    /// </remarks>
    /// <param name="user">The user to delete.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<IdentityResult> DeleteAsync(IdentityUserEntity user, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        await repository.DeleteAsync(user, cancellationToken);
        if (sessions is not null)
            await sessions.RevokeAllAsync(user, keep: null, SessionRevokeReasonConstants.AccountDeleted, cancellationToken);

        return IdentityResult.Success;
    }

    /// <summary>Find a user by id, or null.</summary>
    /// <param name="userId">The user id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task<IdentityUserEntity?> FindByIdAsync(Guid userId, CancellationToken cancellationToken = default)
        => repository.FindByIdAsync(userId, cancellationToken);

    /// <summary>Find a user by user name (case-insensitive), or null.</summary>
    /// <param name="userName">The user name.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task<IdentityUserEntity?> FindByNameAsync(string userName, CancellationToken cancellationToken = default)
        => repository.FindByNormalizedUserNameAsync(userName.ToCanonical() ?? string.Empty, cancellationToken);

    /// <summary>Find a user by email (case-insensitive), or null.</summary>
    /// <param name="email">The email.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task<IdentityUserEntity?> FindByEmailAsync(string email, CancellationToken cancellationToken = default)
        => repository.FindByNormalizedEmailAsync(email.ToCanonical() ?? string.Empty, cancellationToken);

    /// <summary>
    /// Whether <paramref name="email"/> is one plain address of at most <see cref="EmailMaxLength"/> characters: no display
    /// name, no whitespace or control character, so a mail library builds a message to it.
    /// </summary>
    /// <param name="email">The candidate address.</param>
    public static bool IsEmailAddress(string? email)
        => !string.IsNullOrWhiteSpace(email)
            && email.Length <= EmailMaxLength
            && !email.Any(c => char.IsWhiteSpace(c) || char.IsControl(c))
            && MailAddress.TryCreate(email, out var address)
            && string.Equals(address.Address, email, StringComparison.Ordinal);

    private static void ApplyNormalization(IdentityUserEntity user)
    {
        user.NormalizedUserName = user.UserName.ToCanonical();
        user.NormalizedEmail = user.Email.ToCanonical();
    }

    private static string NewStamp() => Guid.NewGuid().ToString("N");
}
