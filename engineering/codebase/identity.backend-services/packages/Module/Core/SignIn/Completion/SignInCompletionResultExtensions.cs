using Microsoft.AspNetCore.Http;
using WoD.Sdk.Beta.Be.Foundation.Errors;
using WoD.Sdk.Beta.Be.Identity.Core.Endpoints;
using WoD.Sdk.Beta.Be.Web.Contracts;

namespace WoD.Sdk.Beta.Be.Identity.Core.SignIn.Completion;

/// <summary>Maps a completion's outcome to the account JSON API.</summary>
public static class SignInCompletionResultExtensions
{
    /// <summary>The JSON API answer: 204 with the cookie, 200 with the bearer pair, 200 no-store with the change ticket; a challenge or refusal throws its coded error.</summary>
    /// <param name="outcome">The completion's outcome.</param>
    /// <param name="http">The request, whose response a change answer marks no-store.</param>
    public static IResult ToResult(this SignInCompletionOutcome outcome, HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        ArgumentNullException.ThrowIfNull(http);
        switch (outcome.Status)
        {
            case SignInCompletionStatus.SessionStarted:
                return outcome.BearerTokens is { } tokens
                    ? Results.Ok(ApiResponse<AccessTokenDto>.Ok(tokens))
                    : Results.NoContent();
            case SignInCompletionStatus.PasswordChangeRequired:
                http.Response.Headers.CacheControl = "no-store";
                return Results.Ok(ApiResponse<PasswordChangeRequiredDto>.Ok(outcome.PasswordChange!));
            case SignInCompletionStatus.TwoFactorRequired:
                throw outcome.Challenge!.ToError().ToException();
            default:
                throw (outcome.Error ?? IdentityErrors.Of(AppErrorType.Unauthorized, "The sign-in could not be completed; start again.", IdentityErrorCodeConstants.SignInFailed)).ToException();
        }
    }

    /// <summary>The 401 <c>TwoFactorRequired</c> of a challenge, its fields as problem extensions.</summary>
    /// <param name="challenge">The challenge.</param>
    public static AppError ToError(this TwoFactorChallenge challenge)
    {
        ArgumentNullException.ThrowIfNull(challenge);
        var extensions = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["twoFactorMethod"] = challenge.Method,
            ["userId"] = challenge.UserId,
            ["twoFactorTicket"] = challenge.Ticket,
        };
        if (challenge.Methods is not null)
            extensions["twoFactorMethods"] = challenge.Methods;

        if (challenge.IsCodeSent is not null)
        {
            extensions["isCodeSent"] = challenge.IsCodeSent;
            extensions["codeExpiresAt"] = challenge.CodeExpiresAt;
        }

        return IdentityErrors.Of(AppErrorType.Unauthorized, "Enter your two-factor code.", IdentityErrorCodeConstants.TwoFactorRequired, extensions);
    }
}
