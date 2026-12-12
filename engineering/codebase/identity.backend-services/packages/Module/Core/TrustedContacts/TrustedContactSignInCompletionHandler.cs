using WoD.Sdk.Beta.Be.Identity.Core.SignIn.Completion;

namespace WoD.Sdk.Beta.Be.Identity.Core.TrustedContacts;

/// <summary>Tells an account of a sign-in through its trusted contact and makes the browser known through them, as the completion starts the session.</summary>
/// <param name="trusted">The trusted contacts, which send the account's notice.</param>
/// <param name="devices">The device confirmations; null leaves no browser to remember.</param>
internal sealed class TrustedContactSignInCompletionHandler(TrustedContactService trusted, DeviceConfirmationService? devices = null) : ISignInCompletionHandler
{
    /// <inheritdoc />
    public async Task OnSucceededAsync(SignInCompletedContext completed, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(completed);
        if (completed.SignIn.TrustedContactUserId is not { } contactId)
            return;

        await trusted.NotifySignInAsync(completed.User, contactId, completed.SignIn.ClientId, cancellationToken);
        if (completed.Mode == SessionMode.Cookie && devices is { IsEnabled: true })
            await devices.RememberThroughContactAsync(completed.User.Id, contactId, DeviceCookie.Ensure(completed.Http, isCookieClient: true), cancellationToken);
    }
}
