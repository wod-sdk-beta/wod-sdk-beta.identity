namespace WoW.Two.Sdk.Beta.Be.Identity.Core.TrustedContacts;

/// <summary>The answer to a poll of <see cref="DeviceConfirmationService.PollAsync"/>.</summary>
public sealed record DeviceConfirmationPoll
{
    /// <summary>Where the request stands.</summary>
    public required DeviceConfirmationState State { get; init; }

    /// <summary>The account to sign in (<see cref="DeviceConfirmationState.Approved"/>).</summary>
    public IdentityUserEntity? User { get; init; }
}
