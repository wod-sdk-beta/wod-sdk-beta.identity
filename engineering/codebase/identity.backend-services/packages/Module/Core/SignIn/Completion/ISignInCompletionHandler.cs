namespace WoD.Sdk.Beta.Be.Identity.Core.SignIn.Completion;

/// <summary>Acts on a succeeded sign-in before its session starts; a slice registers one for its own entries.</summary>
public interface ISignInCompletionHandler
{
    /// <summary>Runs for each succeeded sign-in, in registration order.</summary>
    /// <param name="completed">The succeeded sign-in.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task OnSucceededAsync(SignInCompletedContext completed, CancellationToken cancellationToken);
}
