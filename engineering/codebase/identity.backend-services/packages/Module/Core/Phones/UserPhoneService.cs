using WoD.Sdk.Beta.Be.Identity.Core.Sessions;
using WoD.Sdk.Beta.Be.Identity.Otp;

namespace WoD.Sdk.Beta.Be.Identity.Core.Phones;

/// <summary>
/// Provides the phone slice over the shipped <see cref="IOtpService"/>: set a number, confirm it with a one-time code
/// and sign in by code. The service creates codes; the host forwards them to its delivery handler (SMS, Telegram, …).
/// </summary>
/// <param name="repository">The core user store.</param>
/// <param name="otp">Creates and verifies one-time codes.</param>
/// <param name="sessions">The sessions slice, which a changed number ends at once; null without it.</param>
public sealed class UserPhoneService(IUserRepository repository, IOtpService otp, UserSessionService? sessions = null)
{
    /// <summary>The OTP scope of confirmation codes.</summary>
    public const string ConfirmationScope = "identity.phone-confirmation";

    /// <summary>The OTP scope of sign-in codes.</summary>
    public const string SignInScope = "identity.phone-sign-in";

    /// <summary>Set (or clear) the phone number as unconfirmed; rotates the security stamp.</summary>
    /// <param name="user">The user.</param>
    /// <param name="phoneNumber">The number in E.164, or null to clear it.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<IdentityResult> SetPhoneNumberAsync(IdentityUserEntity user, string? phoneNumber, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        user.PhoneNumber = string.IsNullOrWhiteSpace(phoneNumber) ? null : phoneNumber.Trim();
        user.IsPhoneNumberConfirmed = false;
        await repository.RotateSecurityStampAsync(user, sessions, cancellationToken);
        return IdentityResult.Success;
    }

    /// <summary>Create a code confirming the user's current number; deliver <see cref="OtpCreationResult.Code"/> to it.</summary>
    /// <param name="user">The user.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <exception cref="InvalidOperationException">The user has no phone number.</exception>
    public Task<OtpCreationResult> CreateConfirmationCodeAsync(IdentityUserEntity user, CancellationToken cancellationToken = default)
        => otp.CreateAsync(ConfirmationSubject(user), ConfirmationScope, cancellationToken);

    /// <summary>Mark the number confirmed when <paramref name="code"/> verifies for the user's current number.</summary>
    /// <param name="user">The user.</param>
    /// <param name="code">The code the user received.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<IdentityResult> ConfirmPhoneNumberAsync(IdentityUserEntity user, string code, CancellationToken cancellationToken = default)
    {
        var verification = await otp.VerifyAsync(ConfirmationSubject(user), code, ConfirmationScope, cancellationToken);
        if (!verification.IsSuccess)
            return IdentityUserExtensions.Failure(IdentityErrorCodeConstants.InvalidPhoneCode, "The code is invalid or has expired.");

        if (user.PhoneNumber is not null
            && await repository.FindByConfirmedPhoneNumberAsync(user.PhoneNumber, cancellationToken) is { } holder
            && holder.Id != user.Id)
            return IdentityUserExtensions.Failure(IdentityErrorCodeConstants.DuplicatePhone, "The phone number belongs to another account.");

        user.IsPhoneNumberConfirmed = true;
        try
        {
            await repository.UpdateAsync(user, cancellationToken);
        }
        catch (DuplicatePhoneException)
        {
            return IdentityUserExtensions.Failure(IdentityErrorCodeConstants.DuplicatePhone, "The phone number belongs to another account.");
        }

        return IdentityResult.Success;
    }

    /// <summary>
    /// Create a sign-in code for <paramref name="phoneNumber"/>; null when no account holds it confirmed. Answer the caller
    /// the same way either way, and deliver only a non-null result, so the endpoint reveals no accounts.
    /// </summary>
    /// <param name="phoneNumber">The number in E.164.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<OtpCreationResult?> CreateSignInCodeAsync(string phoneNumber, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(phoneNumber);
        return await repository.FindByConfirmedPhoneNumberAsync(phoneNumber.Trim(), cancellationToken) is null
            ? null
            : await otp.CreateAsync(phoneNumber.Trim(), SignInScope, cancellationToken);
    }

    /// <summary>The user a verified sign-in code belongs to, or null; complete the sign-in with <c>SignInService.SignInAsync</c>.</summary>
    /// <param name="phoneNumber">The number in E.164.</param>
    /// <param name="code">The code the user received.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<IdentityUserEntity?> VerifySignInCodeAsync(string phoneNumber, string code, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(phoneNumber);
        var verification = await otp.VerifyAsync(phoneNumber.Trim(), code, SignInScope, cancellationToken);
        return verification.IsSuccess
            ? await repository.FindByConfirmedPhoneNumberAsync(phoneNumber.Trim(), cancellationToken)
            : null;
    }

    private static string ConfirmationSubject(IdentityUserEntity user)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (string.IsNullOrEmpty(user.PhoneNumber))
            throw new InvalidOperationException("The user has no phone number to confirm.");

        return string.Concat(user.Id.ToString(), ":", user.PhoneNumber);
    }
}
