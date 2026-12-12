using WoD.Sdk.Beta.Be.Foundation.Errors;

namespace WoD.Sdk.Beta.Be.Identity.Core.TwoFactor;

/// <summary>The coded refusals of a second-factor code that could not be sent.</summary>
internal static class TwoFactorErrors
{
    /// <summary>The refusal of a send that did not reach the person.</summary>
    /// <param name="result">The send's result.</param>
    internal static AppError FailureOf(TwoFactorCodeResult result) => result.Status switch
    {
        TwoFactorCodeStatus.RateLimited => IdentityErrors.Of(AppErrorType.TooManyRequests, "A code was sent moments ago; wait before asking again.", IdentityErrorCodeConstants.TwoFactorRequired),
        TwoFactorCodeStatus.DeliveryFailed => IdentityErrors.Of(AppErrorType.ExternalUnavailable, "The code could not be delivered; try another method.", IdentityErrorCodeConstants.TwoFactorMethodUnavailable),
        _ => IdentityErrors.Of(AppErrorType.Validation, $"The two-factor method '{result.Method}' is not available for this account.", IdentityErrorCodeConstants.TwoFactorMethodUnavailable),
    };
}
