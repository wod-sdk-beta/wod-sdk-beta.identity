using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using WoD.Sdk.Beta.Be.Foundation.Errors;
using WoD.Sdk.Beta.Be.Identity.Core.Endpoints;
using WoD.Sdk.Beta.Be.Identity.Core.SignIn.Completion;
using WoD.Sdk.Beta.Be.Web.Contracts;

namespace WoD.Sdk.Beta.Be.Identity.Core.Passwords;

// The Auth package has a CurrentUser namespace, which an imported type would lose to.
using CurrentUser = WoD.Sdk.Beta.Be.Identity.Core.Endpoints.CurrentUser;

/// <summary>The password change routes of the account API: the confirmation, the change, and the change by link.</summary>
internal static class PasswordChangeEndpoints
{
    private const string Password = SignInMethodOptions.PasswordMethod;

    /// <summary>
    /// Maps <c>manage/password/confirmation</c> and <c>manage/password</c>, which a signed-in person calls, or a person
    /// holding the ticket a sign-in answered with when their password breaks the current rules; and <c>password/change</c>,
    /// which anyone holding a link's token calls. None of them demands authorization up front: each decides who is asking.
    /// </summary>
    /// <param name="endpoints">The route builder or group.</param>
    internal static void Map(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/manage/password/confirmation", ConfirmationAsync).RequireMethods(Password).LimitCredentials(endpoints);
        endpoints.MapPost("/manage/password", ChangeAsync).RequireMethods(Password).LimitCredentials(endpoints);
        endpoints.MapPost("/password/change", ChangeByLinkAsync).RequireMethods(Password).LimitCredentials(endpoints);
    }

    private static async Task<IResult> ConfirmationAsync(
        PasswordChangeConfirmationApiRequest? request,
        [FromServices] UserPasswordChangeService change,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        var (user, _, _) = await SubjectAsync(request?.Ticket, http, change, cancellationToken);
        var sent = await change.SendConfirmationAsync(user, cancellationToken: cancellationToken);
        return sent.Status switch
        {
            PasswordChangeConfirmationStatus.NotRequired or PasswordChangeConfirmationStatus.Sent
                => Results.Ok(ApiResponse<PasswordChangeConfirmationDto>.Ok(new PasswordChangeConfirmationDto
                {
                    Confirmation = sent.Confirmation.ToString(),
                    IsSent = sent.IsSent,
                })),
            PasswordChangeConfirmationStatus.RateLimited
                => throw IdentityErrors.Of(AppErrorType.TooManyRequests, "A code was sent moments ago; wait before asking again.", PasswordChangeErrorCodeConstants.RateLimited).ToException(),
            PasswordChangeConfirmationStatus.NoVerifiedChannel
                => throw IdentityErrors.Of(AppErrorType.BusinessRule, "Confirm an email address or link a messenger before changing the password.", PasswordChangeErrorCodeConstants.NoVerifiedChannel).ToException(),
            _ => throw IdentityErrors.Of(AppErrorType.ExternalUnavailable, "The code could not be delivered; try again later.", PasswordChangeErrorCodeConstants.DeliveryFailed).ToException(),
        };
    }

    // The cookie services are nullable: they are asked only for a cookie session, as the container-based handler did.
    private static async Task<IResult> ChangeAsync(
        PasswordChangeApiRequest request,
        ClaimsPrincipal principal,
        [FromServices] UserPasswordChangeService change,
        [FromServices] SignInCompletion? completion,
        [FromServices] IAuthenticationSchemeProvider? schemes,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        var (user, sessionId, isTicketed) = await SubjectAsync(request.Ticket, http, change, cancellationToken);

        // Read before the change: the change rotates the stamp that this cookie still carries.
        var cookie = sessionId is not null && await HasCookieSchemeAsync(schemes)
            ? await http.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme)
            : null;

        var changed = await change.ChangeAsync(user, request.CurrentPassword, request.NewPassword, request.Code, isTicketed, sessionId, cancellationToken);
        if (!changed.IsSuccess)
            throw ChangeFailure(changed);

        if (sessionId is { } signedIn && cookie is not null)
        {
            if (changed.IsSessionKept)
                await Registered(completion).ReissueCookieAsync(http, user, principal, signedIn, cookie, cancellationToken);
            else
                await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        }

        return Results.NoContent();
    }

    private static async Task<IResult> ChangeByLinkAsync(PasswordChangeLinkApiRequest request, [FromServices] UserPasswordChangeService change, CancellationToken cancellationToken)
    {
        var changed = await change.ChangeByLinkAsync(request.Token, request.NewPassword, cancellationToken);
        return changed.IsSuccess ? Results.NoContent() : throw ChangeFailure(changed);
    }

    /// <summary>The person asking: the signed-in one with their cookie session, else the one a live forced-change ticket names.</summary>
    private static async Task<(IdentityUserEntity User, Guid? SessionId, bool IsTicketed)> SubjectAsync(
        string? ticket,
        HttpContext http,
        UserPasswordChangeService change,
        CancellationToken cancellationToken)
    {
        if (await CurrentUser.TryReadAsync(http) is { } current)
            return (current.User, current.SessionId, false);

        if (!string.IsNullOrWhiteSpace(ticket) && await change.RedeemRequiredChangeTicketAsync(ticket, cancellationToken) is { } user)
            return (user, null, true);

        throw AppErrorFactory.Unauthorized("Sign in, or use the ticket the sign-in gave you, to change the password.").ToException();
    }

    private static Exception ChangeFailure(PasswordChangeResult changed)
        => changed.Errors.Count > 0 && changed.Errors[0].Code == PasswordChangeErrorCodeConstants.LinkRequired
            ? IdentityErrors.Of(AppErrorType.Forbidden, changed.Errors[0].Description, PasswordChangeErrorCodeConstants.LinkRequired).ToException()
            : IdentityErrors.Validation(changed.ToIdentityResult()).ToException();

    private static async Task<bool> HasCookieSchemeAsync(IAuthenticationSchemeProvider? schemes)
        => await Registered(schemes).GetSchemeAsync(CookieAuthenticationDefaults.AuthenticationScheme) is not null;

    /// <summary>A service a handler needs only on some paths, as the container would refuse it.</summary>
    private static T Registered<T>(T? service)
        where T : class
        => service ?? throw new InvalidOperationException($"No service for type '{typeof(T)}' has been registered.");
}
