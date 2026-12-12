using System.Globalization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using WoD.Sdk.Beta.Be.Foundation.Errors;
using WoD.Sdk.Beta.Be.Identity.Core.Endpoints;
using WoD.Sdk.Beta.Be.Identity.Core.Invitations;
using WoD.Sdk.Beta.Be.Identity.Core.Phones;
using WoD.Sdk.Beta.Be.Identity.Core.SignIn;
using WoD.Sdk.Beta.Be.Identity.Core.SignIn.Completion;
using WoD.Sdk.Beta.Be.Identity.Core.SignInLog;
using WoD.Sdk.Beta.Be.Identity.Core.TrustedContacts;
using WoD.Sdk.Beta.Be.Web.Contracts;
using FromServicesAttribute = Microsoft.AspNetCore.Mvc.FromServicesAttribute;

namespace WoD.Sdk.Beta.Be.Identity.Core.PhoneSignIn;

/// <summary>Maps sign-in by phone onto the account API.</summary>
public static class PhoneSignInEndpointRouteBuilderExtensions
{
    /// <summary>
    /// Maps <c>phone-sign-in/send</c> and <c>phone-sign-in</c> under <paramref name="endpoints"/>, the account API's group
    /// (<c>/api/account</c> in the service). Both answer <c>404</c> while the bot is off.
    /// </summary>
    /// <remarks>
    ///   - <c>send</c> takes <c>{ phone }</c> and answers <c>{ isCodeSent, telegramLinkUrl }</c>: a linked number's code
    ///     goes to Telegram at once (<c>isCodeSent</c> true); any other number gets the start link to open, and the code
    ///     follows the shared contact. Whether an account holds the number changes neither answer, but the answer does tell
    ///     a number linked to the bot from one that is not; <c>400</c> for a malformed number or one outside the allowed
    ///     countries, <c>429</c> when a code or link went out moments ago for the number or address, or the number spent
    ///     its failure budget; failures carry their code in the problem's <c>identityCode</c>
    ///   - <c>phone-sign-in</c> takes <c>{ phone, code }</c> and signs in as <c>sign-in</c> does: a cookie with
    ///     <c>?useCookies=true</c> (<c>204</c>), else a bearer token pair; <c>amr</c> <c>otp</c>, sign-in log method
    ///     <c>phone_code</c>, optional <c>?clientId=</c>. A first sign-in creates the person while <c>Identity:SignUp:Mode</c>
    ///     is <c>Open</c> or the request carries a pending invitation's <c>invitationToken</c>, else <c>403</c> (message key
    ///     <c>SignUpClosed</c>); with a token the person, new or known, joins its organization with its role; a wrong code is
    ///     <c>401</c> (<c>InvalidPhoneCode</c>); a second factor answers <c>401</c> <c>TwoFactorRequired</c> as <c>sign-in</c> does (the ticket for <c>sign-in/two-factor</c>, the account's <c>twoFactorMethods</c>, and a code sent at once while <c>IsCodeSentAutomatically</c> and the method is delivered);
    ///     a bearer sign-in on a cookie-only instance is <c>400</c> (<c>BearerSignInUnsupported</c>) and a locked-out person
    ///     <c>429</c> (<c>LockedOut</c>), both before the code is spent
    ///   - with trusted contacts registered (<c>AddTrustedContacts</c>): <c>phone-sign-in/targets</c> takes <c>{ phone }</c> and
    ///     answers <c>{ trustedContacts: [{ id, label }] }</c>, the masked contacts of the account holding the number, empty
    ///     when none; <c>send</c> takes an optional <c>targetId</c>, one of those ids, and sends the code to that contact's
    ///     Telegram (<c>404</c> <c>TrustedContactNotFound</c>, <c>409</c> <c>TrustedContactUnavailable</c>); <c>phone-sign-in</c>
    ///     takes such a code as well, signing in through the contact (sign-in log method <c>trusted_contact_code</c>, the
    ///     session naming the contact, a notice to the account's own chat), and when the number's person is someone's trusted
    ///     contact answers <c>200</c> <c>{ accountChoice: { token, accounts } }</c> with no session; <c>phone-sign-in/choose</c>
    ///     takes <c>{ token, userId, isPersistent }</c> and signs in as the account picked, as <c>phone-sign-in</c> does
    ///     (<c>401</c> <c>InvalidAccountChoice</c>)
    ///   - a new device (<see cref="DeviceConfirmationService"/>): the account's own code on a browser it hasn't used answers
    ///     <c>200</c> <c>{ deviceConfirmation: { token, expiresAt, contacts } }</c> with no session, or <c>409</c>
    ///     <c>DeviceConfirmationUnavailable</c> when no contact's chat took the notice; <c>phone-sign-in/confirmation</c> takes
    ///     <c>{ token, isPersistent }</c> and answers <c>200</c> <c>{ status: "pending" }</c>, then signs in as <c>phone-sign-in</c>
    ///     does once a contact approved; <c>403</c> <c>DeviceConfirmationDenied</c>, <c>401</c> <c>DeviceConfirmationExpired</c>,
    ///     which also answers any client but the one that asked: a browser polls with its device cookie, a bearer client with the
    ///     token alone, and neither mode collects a wait the other began
    ///   - every route but the polled <c>phone-sign-in/confirmation</c>, whose token is 32 random bytes, takes the per-address
    ///     <see cref="AccountRateLimitPolicyConstants.Credentials"/> policy
    /// </remarks>
    /// <param name="endpoints">The account API's route group.</param>
    public static IEndpointRouteBuilder MapPhoneSignInEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapPost("/phone-sign-in/send", SendAsync).LimitCredentials(endpoints);
        endpoints.MapPost("/phone-sign-in", SignInAsync).LimitCredentials(endpoints);
        if (endpoints.ServiceProvider.GetService<IServiceProviderIsService>()?.IsService(typeof(TrustedContactService)) == true)
        {
            endpoints.MapPost("/phone-sign-in/targets", TargetsAsync).LimitCredentials(endpoints);
            endpoints.MapPost("/phone-sign-in/choose", ChooseAsync).LimitCredentials(endpoints);
            endpoints.MapPost("/phone-sign-in/confirmation", ConfirmationAsync);
        }

        return endpoints;
    }

    private static async Task<IResult> TargetsAsync(
        PhoneSignInTargetsApiRequest request, [FromServices] UserPhoneSignInService phoneSignIn, [FromServices] TrustedContactService trusted, CancellationToken cancellationToken)
    {
        RequireEnabled(phoneSignIn);
        var targets = await trusted.ListTargetsAsync(request.Phone, cancellationToken);
        return Results.Ok(ApiResponse<PhoneSignInTargetsDto>.Ok(new PhoneSignInTargetsDto
        {
            TrustedContacts = [.. targets.Select(target => new PhoneSignInTargetDto { Id = target.Id, Label = target.Label })],
        }));
    }

    private static async Task<IResult> ChooseAsync(
        PhoneSignInChooseApiRequest request,
        bool? useCookies,
        string? clientId,
        [FromServices] UserPhoneSignInService phoneSignIn,
        [FromServices] TrustedContactService trusted,
        [FromServices] SignInService signIn,
        [FromServices] SignInCompletion completion,
        [FromServices] DeviceConfirmationService? devices,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        RequireEnabled(phoneSignIn);
        completion.RequireMode(SignInCompletion.ModeOf(useCookies));
        var chosen = await trusted.ChooseAsync(request.Token, request.UserId, cancellationToken)
            ?? throw IdentityErrors.Of(AppErrorType.Unauthorized, "The account choice has expired or does not offer that account; sign in again.", TrustedContactErrorCodeConstants.InvalidAccountChoice).ToException();
        return await SignInPersonAsync(chosen.User, chosen.TrustedContactUserId, clientId, useCookies, request.IsPersistent, signIn, completion, devices, http, cancellationToken);
    }

    private static async Task<IResult> ConfirmationAsync(
        PhoneSignInConfirmationApiRequest request,
        bool? useCookies,
        string? clientId,
        [FromServices] UserPhoneSignInService phoneSignIn,
        [FromServices] SignInService signIn,
        [FromServices] SignInCompletion completion,
        [FromServices] DeviceConfirmationService devices,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        RequireEnabled(phoneSignIn);
        completion.RequireMode(SignInCompletion.ModeOf(useCookies));
        var poll = await devices.PollAsync(request.Token, DeviceCookie.Read(http), useCookies == true, cancellationToken);
        switch (poll.State)
        {
            case DeviceConfirmationState.Pending:
                return Results.Ok(ApiResponse<DeviceConfirmationPendingDto>.Ok(new DeviceConfirmationPendingDto()));
            case DeviceConfirmationState.Approved:
                return await SignInPersonAsync(poll.User!, trustedContactUserId: null, clientId, useCookies, request.IsPersistent, signIn, completion, devices, http, cancellationToken, isDeviceConfirmed: true);
            case DeviceConfirmationState.Denied:
                throw IdentityErrors.Of(AppErrorType.Forbidden, "Your trusted contact did not confirm this device.", TrustedContactErrorCodeConstants.DeviceConfirmationDenied).ToException();
            default:
                throw IdentityErrors.Of(AppErrorType.Unauthorized, "The confirmation has expired; sign in again.", TrustedContactErrorCodeConstants.DeviceConfirmationExpired).ToException();
        }
    }

    private static async Task<IResult> SendAsync(
        PhoneSignInSendApiRequest request,
        [FromServices] UserPhoneSignInService phoneSignIn,
        [FromServices] TrustedContactService? trusted,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        RequireEnabled(phoneSignIn);
        if (!string.IsNullOrWhiteSpace(request.TargetId))
            return await SendToContactAsync(request, trusted, http, cancellationToken);

        var result = await phoneSignIn.SendAsync(request.Phone, http.Connection.RemoteIpAddress?.ToString(), CultureInfo.CurrentUICulture, cancellationToken);
        return result.Status switch
        {
            PhoneSignInStatus.CodeSent => Results.Ok(ApiResponse<PhoneSignInSentDto>.Ok(new PhoneSignInSentDto { IsCodeSent = true })),
            PhoneSignInStatus.LinkRequired => Results.Ok(ApiResponse<PhoneSignInSentDto>.Ok(new PhoneSignInSentDto { IsCodeSent = false, TelegramLinkUrl = result.TelegramLinkUrl })),
            PhoneSignInStatus.RateLimited => throw IdentityErrors.Of(AppErrorType.TooManyRequests, "A code was sent moments ago; wait before asking again.", PhoneSignInErrorCodeConstants.PhoneCodeRateLimited).ToException(),
            _ => throw NumberError(result.Status).ToException(),
        };
    }

    private static async Task<IResult> SendToContactAsync(PhoneSignInSendApiRequest request, TrustedContactService? trusted, HttpContext http, CancellationToken cancellationToken)
    {
        if (trusted is null)
            throw IdentityErrors.Of(AppErrorType.NotFound, "Trusted contacts are off on this instance.", TrustedContactErrorCodeConstants.TrustedContactsOff).ToException();

        var status = await trusted.SendSignInCodeAsync(request.Phone, request.TargetId, http.Connection.RemoteIpAddress?.ToString(), cancellationToken);
        return status switch
        {
            TrustedContactSendStatus.CodeSent => Results.Ok(ApiResponse<PhoneSignInSentDto>.Ok(new PhoneSignInSentDto { IsCodeSent = true })),
            TrustedContactSendStatus.RateLimited => throw IdentityErrors.Of(AppErrorType.TooManyRequests, "A code was sent moments ago; wait before asking again.", PhoneSignInErrorCodeConstants.PhoneCodeRateLimited).ToException(),
            TrustedContactSendStatus.NotFound => throw IdentityErrors.Of(AppErrorType.NotFound, "No such trusted contact for this number.", TrustedContactErrorCodeConstants.TrustedContactNotFound).ToException(),
            TrustedContactSendStatus.Unavailable => throw IdentityErrors.Of(AppErrorType.Conflict, "The trusted contact cannot receive a code now; pick another or use your own phone.", TrustedContactErrorCodeConstants.TrustedContactUnavailable).ToException(),
            TrustedContactSendStatus.CountryNotAllowed => throw NumberError(PhoneSignInStatus.CountryNotAllowed).ToException(),
            _ => throw NumberError(PhoneSignInStatus.InvalidNumber).ToException(),
        };
    }

    private static async Task<IResult> SignInAsync(
        PhoneSignInApiRequest request,
        bool? useCookies,
        string? clientId,
        [FromServices] UserPhoneSignInService phoneSignIn,
        [FromServices] SignInService signIn,
        [FromServices] SignInCompletion completion,
        [FromServices] InvitationService? invitations,
        [FromServices] TrustedContactService? trusted,
        [FromServices] DeviceConfirmationService? devices,
        [FromServices] SignInLogService? log,
        [FromServices] IOptionsMonitor<SignUpOptions>? signUp,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        RequireEnabled(phoneSignIn);
        completion.RequireMode(SignInCompletion.ModeOf(useCookies));
        var invitation = await UserAccountEndpointRouteBuilderExtensions.InvitationOfAsync(
            http.RequestServices, request.InvitationToken, email: null, PhoneNumberPolicy.Normalize(request.Phone), cancellationToken);
        var isSignUpAllowed = invitation is not null || signUp?.CurrentValue.IsOpen == true;
        PhoneSignInResult verified;
        if (invitation is null)
        {
            verified = await phoneSignIn.VerifyAsync(request.Phone, request.Code, isSignUpAllowed, cancellationToken);
        }
        else
        {
            (verified, var redemption) = await invitations!.RedeemWithAsync(
                invitation,
                token => phoneSignIn.VerifyAsync(request.Phone, request.Code, isSignUpAllowed, token),
                result => result.Status == PhoneSignInStatus.Verified ? result.User : null,
                cancellationToken);
            if (redemption is { IsSuccess: false })
                throw InvitationErrors.Of(redemption).ToException();
        }

        switch (verified.Status)
        {
            case PhoneSignInStatus.InvalidCode:
                await RecordRefusalAsync(log, verified.PhoneNumber, SignInReasonConstants.WrongCode, clientId, cancellationToken);
                throw IdentityErrors.Of(AppErrorType.Unauthorized, "The code is invalid or has expired.", IdentityErrorCodeConstants.InvalidPhoneCode).ToException();
            case PhoneSignInStatus.SignUpClosed:
                await RecordRefusalAsync(log, verified.PhoneNumber, SignInReasonConstants.UnknownAccount, clientId, cancellationToken);
                throw IdentityErrors.Of(AppErrorType.Forbidden, "Sign-up is by invitation only; ask an admin for a link.", IdentityErrorCodeConstants.SignUpClosed).ToException();
            case PhoneSignInStatus.LockedOut:
                await RecordRefusalAsync(log, verified.PhoneNumber, SignInReasonConstants.LockedOut, clientId, cancellationToken, SignInResultConstants.LockedOut, verified.User?.Id);
                throw SignInCompletion.RefusalOf(new SignInResult { Status = SignInStatus.LockedOut }, failedError: null).ToException();
            case not PhoneSignInStatus.Verified:
                throw NumberError(verified.Status).ToException();
        }

        // A trusted contact signing in with their own number picks the account: their own, or one trusting them.
        if (verified is { TrustedContactUserId: null, IsUserCreated: false, User: { } person }
            && invitation is null
            && trusted is not null
            && await trusted.OfferAccountsAsync(person, cancellationToken) is { } choice)
        {
            return Results.Ok(ApiResponse<PhoneSignInAccountChoiceDto>.Ok(new PhoneSignInAccountChoiceDto
            {
                AccountChoice = new AccountChoiceDto
                {
                    Token = choice.Token,
                    Accounts =
                    [
                        .. choice.Accounts.Select(account => new AccountChoiceAccountDto
                        {
                            UserId = account.UserId,
                            DisplayName = account.DisplayName,
                            PictureUrl = account.PictureUrl,
                            IsSelf = account.IsSelf,
                        }),
                    ],
                },
            }));
        }

        return await SignInPersonAsync(verified.User!, verified.TrustedContactUserId, clientId, useCookies, request.IsPersistent, signIn, completion, devices, http, cancellationToken);
    }

    /// <summary>
    /// Signs <paramref name="user"/> in after a verified phone code: their own (<c>phone_code</c>), or one a trusted contact
    /// received (<c>trusted_contact_code</c>, the session naming the contact; the completion's trusted-contact handler sends the notice
    /// to the account's own chat). The person's own code on a new device waits for a contact's press first, unless <paramref name="isDeviceConfirmed"/>.
    /// </summary>
    private static async Task<IResult> SignInPersonAsync(
        IdentityUserEntity user,
        Guid? trustedContactUserId,
        string? clientId,
        bool? useCookies,
        bool isPersistent,
        SignInService signIn,
        SignInCompletion completion,
        DeviceConfirmationService? devices,
        HttpContext http,
        CancellationToken cancellationToken,
        bool isDeviceConfirmed = false)
    {
        if (devices is { IsEnabled: true } && trustedContactUserId is null && !isDeviceConfirmed)
        {
            var (ipMasked, userAgent) = PersonalDataMasks.Describe(http);
            var check = await devices.CheckAsync(user, DeviceCookie.Ensure(http, useCookies == true), useCookies == true, ipMasked, userAgent, cancellationToken);
            switch (check.Status)
            {
                case DeviceCheckStatus.Waiting:
                    return Results.Ok(ApiResponse<PhoneSignInDeviceConfirmationDto>.Ok(new PhoneSignInDeviceConfirmationDto
                    {
                        DeviceConfirmation = new DeviceConfirmationDto { Token = check.Token!, ExpiresAt = check.ExpiresAt!.Value, Contacts = check.Contacts },
                    }));
                case DeviceCheckStatus.Unavailable:
                    throw IdentityErrors.Of(AppErrorType.Conflict, "Your trusted contacts cannot be reached now; try again later or sign in from a device you have used.", TrustedContactErrorCodeConstants.DeviceConfirmationUnavailable).ToException();
            }
        }

        var context = new SignInContext { ClientId = clientId, TrustedContactUserId = trustedContactUserId };
        var method = trustedContactUserId is null ? SignInMethodConstants.PhoneCode : SignInMethodConstants.TrustedContactCode;
        var result = await signIn.SignInAsync(user, [AuthenticationMethodConstants.OneTimePassword], method, context, cancellationToken);
        var outcome = await completion.CompleteAsync(
            http,
            new SignInCompletionRequest { Result = result, Mode = SignInCompletion.ModeOf(useCookies), IsPersistent = isPersistent, Context = context, User = user },
            cancellationToken);
        return outcome.ToResult(http);
    }

    private static void RequireEnabled(UserPhoneSignInService phoneSignIn)
    {
        if (!phoneSignIn.IsEnabled)
            throw IdentityErrors.Of(AppErrorType.NotFound, "Phone sign-in is off on this instance.", PhoneSignInErrorCodeConstants.PhoneSignInUnavailable).ToException();
    }

    private static async Task RecordRefusalAsync(
        SignInLogService? log, string? phone, string reason, string? clientId, CancellationToken cancellationToken, string result = SignInResultConstants.Failed, Guid? userId = null)
    {
        if (log is not null)
            await log.RecordAsync(new SignInAttempt { Method = SignInMethodConstants.PhoneCode, Result = result, Reason = reason, Subject = phone, UserId = userId, ClientId = clientId }, cancellationToken);
    }

    private static AppError NumberError(PhoneSignInStatus status) => status == PhoneSignInStatus.CountryNotAllowed
        ? IdentityErrors.Of(AppErrorType.Validation, "Phone numbers from this country cannot sign in here.", PhoneSignInErrorCodeConstants.PhoneCountryNotAllowed)
        : IdentityErrors.Of(AppErrorType.Validation, "Enter the phone number in international format, such as +998901234567.", PhoneSignInErrorCodeConstants.InvalidPhoneNumber);
}
