using System.Globalization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using WoD.Sdk.Beta.Be.Foundation.Errors;
using WoD.Sdk.Beta.Be.Identity.Core.Endpoints;
using WoD.Sdk.Beta.Be.Identity.Core.Invitations;
using WoD.Sdk.Beta.Be.Identity.Core.PhoneSignIn;
using WoD.Sdk.Beta.Be.Identity.Core.ProfilePictures;
using WoD.Sdk.Beta.Be.Identity.Core.Sessions;
using WoD.Sdk.Beta.Be.Identity.Core.SignIn;
using WoD.Sdk.Beta.Be.Identity.Core.SignIn.Completion;
using WoD.Sdk.Beta.Be.Identity.Core.SignInLog;
using WoD.Sdk.Beta.Be.Identity.Core.TrustedContacts;
using WoD.Sdk.Beta.Be.Web.Contracts;
using FromServicesAttribute = Microsoft.AspNetCore.Mvc.FromServicesAttribute;

namespace WoD.Sdk.Beta.Be.Identity.Core.InviteSignUp;

/// <summary>Maps sign-up from an invitation, with the phone the bot verifies, onto the account API.</summary>
public static class InviteSignUpEndpointRouteBuilderExtensions
{
    /// <summary>The HttpOnly cookie binding a started sign-up to the browser: <c>{id}.{secret}</c>.</summary>
    public const string CookieName = "__Host-identity-sign-up";

    private const int FormOverheadBytes = 64 * 1024;

    /// <summary>The code of a <c>verification</c> other than <c>telegram</c> or <c>trusted-contact</c>.</summary>
    private const string InvalidVerificationCode = "InvalidSignUpVerification";

    /// <summary>
    /// Maps <c>invitations/{token}/sign-up</c> and <c>invitations/sign-up/status</c> under <paramref name="endpoints"/>, the
    /// account API's group (<c>/api/account</c> in the service).
    /// </summary>
    /// <remarks>
    ///   - <c>POST invitations/{token}/sign-up</c> takes <c>multipart/form-data</c> with <c>displayName</c> and a <c>picture</c>
    ///     file, as <c>Identity:SignUp:Profile</c> asks, and answers <c>{ telegramLinkUrl, expiresAt }</c>, setting the
    ///     <see cref="CookieName"/> cookie; <c>400</c> for a name or picture the rules refuse (<c>DisplayNameRequired</c>,
    ///     <c>PictureUnsupportedType</c>, …), <c>404</c>/<c>409</c> for an unknown or spent invitation, <c>404</c>
    ///     <c>PhoneSignInUnavailable</c> while the bot is off, <c>429</c> <c>PhoneCodeRateLimited</c>; it takes the credential
    ///     rate-limit policy
    ///   - <c>GET invitations/sign-up/status</c> reads the cookie and answers <c>{ status, failureCode, isSignedIn }</c>:
    ///     <c>pending</c>, <c>completed</c> (the first such answer signs the browser in with a cookie session, <c>amr</c>
    ///     <c>otp</c>, sign-in log method <c>phone_contact</c>), <c>failed</c> or <c>expired</c>; <c>404</c>
    ///     <c>SignUpVerificationNotFound</c> without a matching cookie. A finished sign-up clears the cookie.
    ///   - with trusted contacts registered, the form's <c>verification</c> is <c>telegram</c> (the default) or
    ///     <c>trusted-contact</c>: the latter sends a code to the invitation's contact and answers
    ///     <c>{ isCodeSentToTrustedContact: true, expiresAt }</c> with no link (<c>404</c> <c>TrustedContactsOff</c>,
    ///     <c>400</c> <c>NoTrustedContact</c>, <c>409</c> <c>TrustedContactUnavailable</c>); <c>POST invitations/sign-up/verify</c>
    ///     takes <c>{ code, isPersistent }</c> with the cookie and answers <c>204</c> with the session cookie: the person is
    ///     created with no phone, joins and has the contact recorded, in one transaction (sign-in log method
    ///     <c>trusted_contact_code</c>, the session naming the contact); <c>401</c> <c>InvalidPhoneCode</c> for a wrong code,
    ///     <c>404</c> <c>SignUpVerificationNotFound</c> without a waiting sign-up; it takes the credential rate-limit policy
    /// </remarks>
    /// <param name="endpoints">The account API's route group.</param>
    public static IEndpointRouteBuilder MapInviteSignUpEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapPost("/invitations/{token}/sign-up", StartAsync).LimitCredentials(endpoints);
        endpoints.MapGet("/invitations/sign-up/status", StatusAsync);
        if (endpoints.ServiceProvider.GetService<IServiceProviderIsService>()?.IsService(typeof(TrustedContactService)) == true)
            endpoints.MapPost("/invitations/sign-up/verify", VerifyAsync).LimitCredentials(endpoints);
        return endpoints;
    }

    private static async Task<IResult> StartAsync(
        string token,
        string? clientId,
        [FromServices] InviteSignUpService signUps,
        [FromServices] IOptionsMonitor<ProfilePictureOptions> pictures,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        var rules = pictures.CurrentValue;
        if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
            limit.MaxRequestBodySize = rules.MaxUploadBytes + FormOverheadBytes;

        string? displayName = null;
        byte[]? picture = null;
        var verification = InviteSignUpVerification.Telegram;
        if (http.Request.HasFormContentType)
        {
            IFormCollection form;
            try
            {
                form = await http.Request.ReadFormAsync(cancellationToken);
            }
            catch (Exception exception) when (exception is BadHttpRequestException or InvalidDataException)
            {
                throw IdentityErrors.Of(AppErrorType.Validation, $"The picture must be at most {rules.MaxUploadBytes / (1024 * 1024)} MB.", IdentityErrorCodeConstants.PictureTooLarge).ToException();
            }

            displayName = form["displayName"].FirstOrDefault();
            verification = form["verification"].FirstOrDefault()?.Trim().ToLowerInvariant() switch
            {
                null or "" or "telegram" => InviteSignUpVerification.Telegram,
                "trusted-contact" => InviteSignUpVerification.TrustedContact,
                _ => throw IdentityErrors.Of(AppErrorType.Validation, "Verify with 'telegram' or 'trusted-contact'.", InvalidVerificationCode).ToException(),
            };
            if (form.Files.GetFile("picture") is { Length: > 0 } file)
                picture = file.Length > rules.MaxUploadBytes ? new byte[rules.MaxUploadBytes + 1] : await ReadAsync(file, cancellationToken);
        }

        var started = await signUps.StartAsync(
            new InviteSignUpStartRequest
            {
                Token = token,
                DisplayName = displayName,
                Picture = picture,
                ClientId = clientId,
                Origin = http.Connection.RemoteIpAddress?.ToString(),
                Verification = verification,
            },
            cancellationToken);
        switch (started.Status)
        {
            case InviteSignUpStartStatus.Started:
                http.Response.Cookies.Append(
                    CookieName,
                    started.VerificationId!.Value.ToString("N", CultureInfo.InvariantCulture) + "." + started.BrowserSecret,
                    new CookieOptions { HttpOnly = true, Secure = true, SameSite = SameSiteMode.Lax, Path = "/", Expires = started.ExpiresAt, IsEssential = true });
                return Results.Ok(ApiResponse<InviteSignUpStartedDto>.Ok(new InviteSignUpStartedDto
                {
                    TelegramLinkUrl = started.TelegramLinkUrl,
                    IsCodeSentToTrustedContact = started.IsCodeSentToTrustedContact,
                    ExpiresAt = started.ExpiresAt!.Value,
                }));
            case InviteSignUpStartStatus.TrustedContactRefused:
                throw TrustedContactError(started.Refusal!).ToException();
            case InviteSignUpStartStatus.InvitationRefused:
                throw InvitationErrors.Of(started.Refusal!).ToException();
            case InviteSignUpStartStatus.Invalid:
                throw IdentityErrors.Of(AppErrorType.Validation, started.Refusal!.Errors[0].Description, started.Refusal.Errors[0].Code).ToException();
            case InviteSignUpStartStatus.RateLimited:
                throw IdentityErrors.Of(AppErrorType.TooManyRequests, "A link went out moments ago; wait before asking again.", PhoneSignInErrorCodeConstants.PhoneCodeRateLimited).ToException();
            default:
                throw IdentityErrors.Of(AppErrorType.NotFound, "Phone sign-in is off on this instance.", PhoneSignInErrorCodeConstants.PhoneSignInUnavailable).ToException();
        }
    }

    private static async Task<IResult> StatusAsync(
        string? clientId,
        [FromServices] InviteSignUpService signUps,
        [FromServices] SignInService signIn,
        [FromServices] SignInCompletion completion,
        [FromServices] DeviceConfirmationService? devices,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        if (!TryReadCookie(http, out var signUpId, out var secret))
            throw NotFound().ToException();

        var poll = await signUps.PollAsync(signUpId, secret, cancellationToken);
        var isSignedIn = http.User.Identity?.IsAuthenticated == true;
        switch (poll.State)
        {
            case InviteSignUpState.NotFound:
                http.Response.Cookies.Delete(CookieName, new CookieOptions { Secure = true, Path = "/" });
                throw NotFound().ToException();
            case InviteSignUpState.Pending:
                return Status("pending");
            // A bot share doesn't stand in for a contact's press: a known person on a new device signs in by code.
            case InviteSignUpState.Completed when poll.SignInAs is { } person:
                if (!await IsNewDeviceAsync(person, devices, http, cancellationToken))
                {
                    var context = new SignInContext { ClientId = clientId ?? poll.ClientId };
                    var result = await JudgeAsync(person, context, signIn, cancellationToken);

                    // A poll is a GET and sends nothing: a person who needs a second factor signs in themselves.
                    if (result.Status != SignInStatus.RequiresTwoFactor)
                        isSignedIn = (await CompleteAsync(result, person, context, isPersistent: false, failedError: null, completion, http, cancellationToken)).IsSessionStarted;
                }

                break;
        }

        http.Response.Cookies.Delete(CookieName, new CookieOptions { Secure = true, Path = "/" });
        return poll.State switch
        {
            InviteSignUpState.Completed => Status("completed", isSignedIn: isSignedIn),
            InviteSignUpState.Failed => Status("failed", poll.FailureCode),
            _ => Status("expired"),
        };
    }

    private static async Task<IResult> VerifyAsync(
        InviteSignUpVerifyApiRequest request,
        string? clientId,
        [FromServices] InviteSignUpService signUps,
        [FromServices] SignInService signIn,
        [FromServices] SignInCompletion completion,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        if (!TryReadCookie(http, out var signUpId, out var secret))
            throw NotFound().ToException();

        var verified = await signUps.VerifyThroughContactAsync(signUpId, secret, request.Code, cancellationToken);
        switch (verified.Status)
        {
            case InviteSignUpVerifyStatus.InvalidCode:
                throw IdentityErrors.Of(AppErrorType.Unauthorized, "The code is invalid or has expired.", IdentityErrorCodeConstants.InvalidPhoneCode).ToException();
            case InviteSignUpVerifyStatus.NotFound:
                throw NotFound().ToException();
            case InviteSignUpVerifyStatus.Expired:
                http.Response.Cookies.Delete(CookieName, new CookieOptions { Secure = true, Path = "/" });
                throw IdentityErrors.Of(AppErrorType.Conflict, "The sign-up has expired; start again from the invitation link.", IdentityErrorCodeConstants.SignUpVerificationNotFound).ToException();
            case InviteSignUpVerifyStatus.Failed:
                http.Response.Cookies.Delete(CookieName, new CookieOptions { Secure = true, Path = "/" });
                throw InvitationErrors.Of(IdentityUserExtensions.Failure(verified.FailureCode ?? IdentityErrorCodeConstants.InvitationNotFound, "The invitation can no longer be used; ask for a new link.")).ToException();
        }

        http.Response.Cookies.Delete(CookieName, new CookieOptions { Secure = true, Path = "/" });
        var context = new SignInContext { ClientId = clientId ?? verified.ClientId, TrustedContactUserId = verified.TrustedContactUserId };
        var result = await JudgeAsync(verified.SignInAs!, context, signIn, cancellationToken);
        var outcome = await CompleteAsync(result, verified.SignInAs!, context, request.IsPersistent, AccountCreatedError(), completion, http, cancellationToken);
        return outcome.ToResult(http);
    }

    /// <summary>Whether <paramref name="person"/> has a contact who would have to answer for this browser.</summary>
    private static async Task<bool> IsNewDeviceAsync(IdentityUserEntity person, DeviceConfirmationService? devices, HttpContext http, CancellationToken cancellationToken)
        => devices is { IsEnabled: true } && await devices.IsConfirmationNeededAsync(person, DeviceCookie.Ensure(http, isCookieClient: true), cancellationToken);

    /// <summary>
    /// Judges <paramref name="person"/>'s sign-in by the phone the bot verified; a sign-up through a trusted contact logs
    /// <c>trusted_contact_code</c> and marks the session.
    /// </summary>
    private static Task<SignInResult> JudgeAsync(IdentityUserEntity person, SignInContext context, SignInService signIn, CancellationToken cancellationToken)
    {
        var method = context.TrustedContactUserId is null ? SignInMethodConstants.PhoneContact : SignInMethodConstants.TrustedContactCode;
        return signIn.SignInAsync(person, [AuthenticationMethodConstants.OneTimePassword], method, context, cancellationToken);
    }

    /// <summary>
    /// Finishes <paramref name="result"/> with a cookie session; a person who must sign in themselves, such as with a second
    /// factor, ends in the challenge.
    /// </summary>
    private static Task<SignInCompletionOutcome> CompleteAsync(
        SignInResult result, IdentityUserEntity person, SignInContext context, bool isPersistent, AppError? failedError, SignInCompletion completion, HttpContext http, CancellationToken cancellationToken)
        => completion.CompleteAsync(
            http,
            new SignInCompletionRequest { Result = result, Mode = SessionMode.Cookie, IsPersistent = isPersistent, Context = context, User = person, FailedError = failedError },
            cancellationToken);

    /// <summary>The refusal of a verified sign-up whose sign-in failed: the account exists, so the person signs in themselves.</summary>
    internal static AppError AccountCreatedError()
        => IdentityErrors.Of(AppErrorType.Unauthorized, "The account was created; sign in to continue.", IdentityErrorCodeConstants.SignInFailed);

    /// <summary>The error a sign-up through a trusted contact is refused with: <c>404</c> while they are off, <c>400</c> with none named, <c>409</c> when unreachable.</summary>
    private static AppError TrustedContactError(IdentityResult refusal)
    {
        var error = refusal.Errors[0];
        var type = error.Code switch
        {
            TrustedContactErrorCodeConstants.TrustedContactsOff => AppErrorType.NotFound,
            TrustedContactErrorCodeConstants.NoTrustedContact => AppErrorType.Validation,
            _ => AppErrorType.Conflict,
        };
        return IdentityErrors.Of(type, error.Description, error.Code);
    }

    private static bool TryReadCookie(HttpContext http, out Guid signUpId, out string secret)
    {
        signUpId = Guid.Empty;
        secret = string.Empty;
        var value = http.Request.Cookies[CookieName];
        var dot = value?.IndexOf('.', StringComparison.Ordinal) ?? -1;
        if (value is null || dot <= 0 || !Guid.TryParseExact(value[..dot], "N", out signUpId))
            return false;

        secret = value[(dot + 1)..];
        return secret.Length > 0;
    }

    private static async Task<byte[]> ReadAsync(IFormFile file, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream((int)file.Length);
        await file.CopyToAsync(buffer, cancellationToken);
        return buffer.ToArray();
    }

    private static IResult Status(string status, string? failureCode = null, bool isSignedIn = false)
        => Results.Ok(ApiResponse<InviteSignUpStatusDto>.Ok(new InviteSignUpStatusDto { Status = status, FailureCode = failureCode, IsSignedIn = isSignedIn }));

    private static AppError NotFound()
        => IdentityErrors.Of(AppErrorType.NotFound, "No sign-up is waiting in this browser; start again from the invitation link.", IdentityErrorCodeConstants.SignUpVerificationNotFound);
}
