using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using WoD.Sdk.Beta.Be.Foundation.Errors;
using WoD.Sdk.Beta.Be.Identity.Core.Emails;
using WoD.Sdk.Beta.Be.Identity.Core.EmailSignIn;
using WoD.Sdk.Beta.Be.Identity.Core.Invitations;
using WoD.Sdk.Beta.Be.Identity.Core.Passkeys;
using WoD.Sdk.Beta.Be.Identity.Core.PersonalData;
using WoD.Sdk.Beta.Be.Identity.Core.ProfilePictures;
using WoD.Sdk.Beta.Be.Identity.Core.Passwords;
using WoD.Sdk.Beta.Be.Identity.Core.Sessions;
using WoD.Sdk.Beta.Be.Identity.Core.SignIn;
using WoD.Sdk.Beta.Be.Identity.Core.SignIn.Completion;
using WoD.Sdk.Beta.Be.Identity.Core.SignInLog;
using WoD.Sdk.Beta.Be.Identity.Core.TwoFactor;
using WoD.Sdk.Beta.Be.Identity.Jwt.Issuance;
using WoD.Sdk.Beta.Be.Web.Contracts;

namespace WoD.Sdk.Beta.Be.Identity.Core.Endpoints;

/// <summary>Maps the account HTTP API over the registered identity slices.</summary>
public static partial class UserAccountEndpointRouteBuilderExtensions
{
    private const string Password = SignInMethodOptions.PasswordMethod;

    private const string Email = SignInMethodOptions.EmailMethod;

    /// <summary>
    /// Maps <c>sign-up</c>, <c>sign-in</c>, <c>refresh</c>, <c>sign-out</c>, <c>confirm-email</c>,
    /// <c>resend-confirmation-email</c>, <c>forgot-password</c>, <c>reset-password</c>, <c>manage/info</c> and, with the
    /// two-factor slice registered, <c>manage/2fa</c> (status, authenticator, enable, disable, recovery-codes, preferred,
    /// methods/{method}/send, methods/{method}/enable, plus <c>sign-in/two-factor</c>); with email sign-in registered,
    /// <c>email-sign-in/send</c> and <c>email-sign-in</c>; with personal data registered, <c>manage/personal-data</c> and
    /// <c>manage/delete-account</c>; with the passkey slice registered, <c>passkeys/sign-in/options</c>,
    /// <c>passkeys/sign-in</c> and <c>manage/passkeys</c> (list, options, add, remove); and, with the sessions slice
    /// registered, <c>manage/sessions</c> (list, revoke one, revoke all) under <paramref name="endpoints"/> — mount it on a
    /// group such as <c>app.MapGroup("/api/account")</c>. Sign-in returns a bearer session (JWT via <see cref="ITokenIssuer"/>,
    /// plus a refresh token when registered) or, with <c>?useCookies=true</c>, a cookie that carries a new session's
    /// <c>sid</c> when sessions are registered. Each sign-in route takes an optional <c>?clientId=</c> the sign-in log
    /// records. <c>sign-up</c> answers <c>403</c> (message key <c>SignUpClosed</c>) unless <see cref="SignUpOptions.Mode"/> is
    /// <see cref="SignUpMode.Open"/> or it carries a pending invitation's <c>invitationToken</c>, whose organization the account
    /// then joins with its role; with invitations registered, <c>invitations/{token}</c> previews a link and
    /// <c>invitations/{token}/accept</c> adds the signed-in person. A sign-in whose password matched but breaks the current password rules answers <c>200</c> with
    /// <c>isPasswordChangeRequired</c> and a ticket instead of a session. Bearer sign-in and <c>refresh</c> answer <c>400</c>
    /// (message key <c>BearerSignInUnsupported</c>) on a host without JWT issuance or refresh tokens, such as a cookie-only
    /// instance. With the password change slice registered, <c>manage/password/confirmation</c>, <c>manage/password</c> and
    /// <c>password/change</c> map too. Failures surface as problem details, translated when error translation is enabled.
    /// Every route that checks a credential or sends a code or link takes the per-address
    /// <see cref="AccountRateLimitPolicyConstants.Credentials"/> policy (<c>429</c> past it). <c>sign-up</c>,
    /// <c>resend-confirmation-email</c> and <c>forgot-password</c> take an optional <c>returnUrl</c>, kept when it is a local
    /// path, which the emailed link carries back as <c>&amp;returnUrl=</c>. A route whose method <see cref="SignInMethodOptions"/>
    /// turns off answers <c>404</c> (message key <c>SignInMethodOff</c>). With profile pictures registered,
    /// <c>pictures/{userId}</c> serves each person's picture anonymously.
    /// </summary>
    /// <param name="endpoints">The route builder or group.</param>
    public static IEndpointRouteBuilder MapUserAccountEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        AccountCoreEndpoints.Map(endpoints);

        if (endpoints.ServiceProvider.GetService<IServiceProviderIsService>()?.IsService(typeof(UserPasswordChangeService)) == true)
            MapPasswordChangeEndpoints(endpoints);

        if (endpoints.ServiceProvider.GetService<IServiceProviderIsService>()?.IsService(typeof(InvitationService)) == true)
            MapInvitationEndpoints(endpoints);

        if (endpoints.ServiceProvider.GetService<IServiceProviderIsService>()?.IsService(typeof(UserTwoFactorService)) == true)
        {
            endpoints.MapGet("/manage/2fa", TwoFactorStatusAsync).RequireAuthorization();
            endpoints.MapPost("/manage/2fa/authenticator", ResetAuthenticatorAsync).RequireAuthorization().LimitCredentials(endpoints);
            endpoints.MapPost("/manage/2fa/enable", EnableTwoFactorAsync).RequireAuthorization().LimitCredentials(endpoints);
            endpoints.MapPost("/manage/2fa/disable", DisableTwoFactorAsync).RequireAuthorization().LimitCredentials(endpoints);
            endpoints.MapPost("/manage/2fa/recovery-codes", RegenerateRecoveryCodesAsync).RequireAuthorization().LimitCredentials(endpoints);
            endpoints.MapPost("/manage/2fa/preferred", SetPreferredMethodAsync).RequireAuthorization();
            endpoints.MapPost("/manage/2fa/methods/{method}/send", SendMethodCodeAsync).RequireAuthorization().LimitCredentials(endpoints);
            endpoints.MapPost("/manage/2fa/methods/{method}/enable", EnableMethodAsync).RequireAuthorization().LimitCredentials(endpoints);
            endpoints.MapPost("/sign-in/two-factor", SecondFactorSignInAsync).LimitCredentials(endpoints);
        }

        if (endpoints.ServiceProvider.GetService<IServiceProviderIsService>()?.IsService(typeof(UserPersonalDataService)) == true)
            PersonalDataEndpoints.Map(endpoints);

        if (endpoints.ServiceProvider.GetService<IServiceProviderIsService>()?.IsService(typeof(UserEmailSignInService)) == true)
        {
            endpoints.MapPost("/email-sign-in/send", SendEmailSignInAsync).RequireMethods(Email).LimitCredentials(endpoints);
            endpoints.MapPost("/email-sign-in", EmailSignInAsync).RequireMethods(Email).LimitCredentials(endpoints);
        }

        if (endpoints.ServiceProvider.GetService<IServiceProviderIsService>()?.IsService(typeof(UserPasskeyService)) == true)
            PasskeyEndpoints.Map(endpoints);

        if (endpoints.ServiceProvider.GetService<IServiceProviderIsService>()?.IsService(typeof(IProfilePictureStore)) == true)
            endpoints.MapProfilePictureEndpoint();

        if (endpoints.ServiceProvider.GetService<IServiceProviderIsService>()?.IsService(typeof(UserSessionService)) == true)
            SessionEndpoints.Map(endpoints);

        return endpoints;
    }

    private static async Task<IResult> SendEmailSignInAsync(EmailSignInSendApiRequest request, HttpContext http, CancellationToken cancellationToken)
    {
        var services = http.RequestServices;
        var signIn = services.GetRequiredService<UserEmailSignInService>();
        var mail = services.GetService<UserAccountMailService>();
        if (string.Equals(request.Method, "code", StringComparison.OrdinalIgnoreCase))
        {
            if (await signIn.CreateCodeAsync(request.Email, cancellationToken) is { } code && mail is not null)
                await mail.SendSignInCodeAsync(code.User, code.Code.Code!, cancellationToken);
        }
        else if (await signIn.CreateLinkTokenAsync(request.Email, cancellationToken) is { } link && mail is not null)
        {
            await mail.SendMagicLinkAsync(link.User, link.Token.Code!, cancellationToken);
        }

        return Results.NoContent();
    }

    private static async Task<IResult> EmailSignInAsync(EmailSignInApiRequest request, bool? useCookies, string? clientId, HttpContext http, CancellationToken cancellationToken)
    {
        var services = http.RequestServices;
        var completion = services.GetRequiredService<SignInCompletion>();
        var mode = SignInCompletion.ModeOf(useCookies);
        completion.RequireMode(mode);
        var context = new SignInContext { ClientId = clientId };
        var emailSignIn = services.GetRequiredService<UserEmailSignInService>();
        var byLink = !string.IsNullOrWhiteSpace(request.Token);
        var logMethod = byLink ? SignInMethodConstants.EmailLink : SignInMethodConstants.EmailCode;
        var user = byLink
            ? await emailSignIn.VerifyLinkTokenAsync(request.Email, request.Token!, cancellationToken)
            : await emailSignIn.VerifyCodeAsync(request.Email, request.Code ?? string.Empty, cancellationToken);
        if (user is null)
        {
            await RecordRefusalAsync(services, logMethod, request.Email, SignInReasonConstants.InvalidLinkOrCode, clientId, cancellationToken);
            throw IdentityErrors.Of(AppErrorType.Unauthorized, "The link or code is invalid or has expired.", IdentityErrorCodeConstants.InvalidEmailSignIn).ToException();
        }

        var result = await services.GetRequiredService<SignInService>().SignInAsync(user, [AuthenticationMethodConstants.OneTimePassword], logMethod, context, cancellationToken);
        var completed = await completion.CompleteAsync(
            http,
            new SignInCompletionRequest { Result = result, Mode = mode, IsPersistent = request.IsPersistent, Context = context, User = user },
            cancellationToken);
        return completed.ToResult(http);
    }

    private static async Task<IResult> SecondFactorSignInAsync(TwoFactorSignInApiRequest request, bool? useCookies, string? clientId, HttpContext http, CancellationToken cancellationToken)
    {
        var services = http.RequestServices;
        var completion = services.GetRequiredService<SignInCompletion>();
        var mode = SignInCompletion.ModeOf(useCookies);
        completion.RequireMode(mode);
        var context = new SignInContext { ClientId = clientId };
        var method = request.TwoFactorMethod ?? TwoFactorMethodNameConstants.Authenticator;
        if (!TryParseKey(request.UserId, out var userId))
        {
            await RecordRefusalAsync(services, SignInMethodConstants.SecondFactor(method), null, SignInReasonConstants.InvalidTicket, clientId, cancellationToken);
            throw IdentityErrors.Of(AppErrorType.Unauthorized, "The sign-in has expired; start again.", IdentityErrorCodeConstants.SignInFailed).ToException();
        }

        var signIn = services.GetRequiredService<SignInService>();
        SignInResult result;
        AppError? failedError = null;
        if (!string.IsNullOrWhiteSpace(request.TwoFactorCode))
        {
            result = await signIn.TwoFactorSignInAsync(userId, request.Ticket, method, request.TwoFactorCode, context, cancellationToken);
            failedError = AccountCoreEndpoints.InvalidCodeError(IdentityErrorCodeConstants.InvalidTwoFactorCode);
        }
        else if (!string.IsNullOrWhiteSpace(request.RecoveryCode))
        {
            result = await signIn.RecoveryCodeSignInAsync(userId, request.Ticket, request.RecoveryCode, context, cancellationToken);
            failedError = AccountCoreEndpoints.InvalidCodeError(IdentityErrorCodeConstants.InvalidRecoveryCode);
        }
        else
        {
            result = new SignInResult { Status = SignInStatus.RequiresTwoFactor, UserId = request.UserId, TwoFactorTicket = request.Ticket, TwoFactorMethod = method };
        }

        var completed = await completion.CompleteAsync(
            http,
            new SignInCompletionRequest { Result = result, Mode = mode, IsPersistent = request.IsPersistent, Context = context, ChosenTwoFactorMethod = request.TwoFactorMethod, FailedError = failedError },
            cancellationToken);
        return completed.ToResult(http);
    }

    private static async Task<IResult> TwoFactorStatusAsync(ClaimsPrincipal principal, HttpContext http, CancellationToken cancellationToken)
    {
        var (user, twoFactor) = await TwoFactorOfAsync(principal, http, cancellationToken);
        var methods = http.RequestServices.GetService<UserTwoFactorMethodService>();
        return Results.Ok(ApiResponse<TwoFactorStatusDto>.Ok(new TwoFactorStatusDto
        {
            IsEnabled = user.IsTwoFactorEnabled,
            HasAuthenticator = await twoFactor.GetAuthenticatorKeyAsync(user, cancellationToken) is not null,
            RecoveryCodesLeft = await twoFactor.CountRecoveryCodesAsync(user, cancellationToken),
            Methods = methods is null ? [] : await methods.GetAvailableMethodsAsync(user, cancellationToken),
            PreferredMethod = methods is null ? null : await methods.GetPreferredMethodAsync(user, cancellationToken),
        }));
    }

    private static async Task<IResult> ResetAuthenticatorAsync(TwoFactorProofApiRequest? request, ClaimsPrincipal principal, HttpContext http, CancellationToken cancellationToken)
    {
        var (user, twoFactor) = await TwoFactorOfAsync(principal, http, cancellationToken);
        await ReauthenticationProofs.RequireSecondFactorAsync(http.RequestServices.GetRequiredService<ReauthenticationService>(), user, request?.Code, request?.RecoveryCode, cancellationToken);
        var key = await twoFactor.ResetAuthenticatorKeyAsync(user, cancellationToken);
        var uri = await twoFactor.GetAuthenticatorUriAsync(user, key, cancellationToken);
        return Results.Ok(ApiResponse<AuthenticatorSetupDto>.Ok(new AuthenticatorSetupDto { SharedKey = key, AuthenticatorUri = uri!.ToString() }));
    }

    private static Task<IResult> EnableTwoFactorAsync(EnableTwoFactorApiRequest request, ClaimsPrincipal principal, HttpContext http, CancellationToken cancellationToken)
        => EnableAsync(null, request, principal, http, cancellationToken);

    private static Task<IResult> EnableMethodAsync(string method, EnableTwoFactorApiRequest request, ClaimsPrincipal principal, HttpContext http, CancellationToken cancellationToken)
        => EnableAsync(method, request, principal, http, cancellationToken);

    /// <summary>Turns two-factor on with the authenticator's pending key (<paramref name="method"/> null) or with a method's code, behind one proof: the password or a fresh sign-in while it is off, a code judged against the lockout while it is on.</summary>
    private static async Task<IResult> EnableAsync(string? method, EnableTwoFactorApiRequest request, ClaimsPrincipal principal, HttpContext http, CancellationToken cancellationToken)
    {
        var (user, twoFactor) = await TwoFactorOfAsync(principal, http, cancellationToken);
        IdentityResult enabled;
        if (user.IsTwoFactorEnabled)
        {
            // Already on, so this swaps in the pending key or adds a method: its code is judged against the lockout like any second-factor proof.
            var (status, result) = await http.RequestServices.GetRequiredService<ReauthenticationService>().EnableTwoFactorAsync(user, request.Code, method, cancellationToken);
            if (status == ReauthenticationStatus.LockedOut)
                throw ReauthenticationProofs.LockedOut().ToException();

            enabled = result;
        }
        else
        {
            await ReauthenticationProofs.RequireEnrollmentAsync(http.RequestServices.GetRequiredService<ReauthenticationService>(), user, request.Password, SessionOf(http.RequestServices, principal)?.SessionId, cancellationToken);
            enabled = method is null
                ? await twoFactor.EnableAsync(user, request.Code, cancellationToken)
                : await http.RequestServices.GetRequiredService<UserTwoFactorMethodService>().EnableAsync(user, method, request.Code, cancellationToken);
        }

        if (!enabled.IsSuccess)
            throw IdentityErrors.Validation(enabled).ToException();

        var codes = await twoFactor.GenerateRecoveryCodesAsync(user, cancellationToken);
        return Results.Ok(ApiResponse<RecoveryCodesDto>.Ok(new RecoveryCodesDto { RecoveryCodes = codes }));
    }

    private static async Task<IResult> DisableTwoFactorAsync(TwoFactorProofApiRequest? request, ClaimsPrincipal principal, HttpContext http, CancellationToken cancellationToken)
    {
        var (user, twoFactor) = await TwoFactorOfAsync(principal, http, cancellationToken);
        await ReauthenticationProofs.RequireSecondFactorAsync(http.RequestServices.GetRequiredService<ReauthenticationService>(), user, request?.Code, request?.RecoveryCode, cancellationToken);
        await twoFactor.DisableAsync(user, cancellationToken);
        return Results.NoContent();
    }

    private static async Task<IResult> RegenerateRecoveryCodesAsync(TwoFactorProofApiRequest? request, ClaimsPrincipal principal, HttpContext http, CancellationToken cancellationToken)
    {
        var (user, twoFactor) = await TwoFactorOfAsync(principal, http, cancellationToken);
        if (!user.IsTwoFactorEnabled)
            throw IdentityErrors.Of(AppErrorType.Conflict, "Enable two-factor before generating recovery codes.", IdentityErrorCodeConstants.AuthenticatorNotConfigured).ToException();

        await ReauthenticationProofs.RequireSecondFactorAsync(http.RequestServices.GetRequiredService<ReauthenticationService>(), user, request?.Code, request?.RecoveryCode, cancellationToken);

        var codes = await twoFactor.GenerateRecoveryCodesAsync(user, cancellationToken);
        return Results.Ok(ApiResponse<RecoveryCodesDto>.Ok(new RecoveryCodesDto { RecoveryCodes = codes }));
    }

    private static async Task<IResult> SetPreferredMethodAsync(TwoFactorMethodApiRequest request, ClaimsPrincipal principal, HttpContext http, CancellationToken cancellationToken)
    {
        var (user, _) = await TwoFactorOfAsync(principal, http, cancellationToken);
        var chosen = await http.RequestServices.GetRequiredService<UserTwoFactorMethodService>().SetPreferredMethodAsync(user, request.Method, cancellationToken);
        if (!chosen.IsSuccess)
            throw IdentityErrors.Validation(chosen).ToException();

        return Results.NoContent();
    }

    private static async Task<IResult> SendMethodCodeAsync(string method, ClaimsPrincipal principal, HttpContext http, CancellationToken cancellationToken)
    {
        var (user, _) = await TwoFactorOfAsync(principal, http, cancellationToken);
        var sent = await http.RequestServices.GetRequiredService<UserTwoFactorMethodService>().SendCodeAsync(user, method, cancellationToken: cancellationToken);
        return sent.IsSent
            ? Results.Ok(ApiResponse<TwoFactorCodeSentDto>.Ok(new TwoFactorCodeSentDto { Method = sent.Method, ExpiresAt = sent.ExpiresAt }))
            : throw TwoFactorErrors.FailureOf(sent).ToException();
    }

    /// <summary>The person and session a cookie principal names; null for a principal without <c>sid</c>, such as a bearer token.</summary>
    private static (Guid UserId, Guid SessionId)? SessionOf(IServiceProvider services, ClaimsPrincipal principal)
        => CurrentUser.SessionOf(principal, services.GetRequiredService<IdentityCoreOptions>().Claims);

    /// <summary>Records an attempt refused before <see cref="SignInService"/> judged it, such as a spent email link.</summary>
    private static async Task RecordRefusalAsync(IServiceProvider services, string method, string? subject, string reason, string? clientId, CancellationToken cancellationToken)
    {
        if (services.GetService<SignInLogService>() is { } log)
            await log.RecordAsync(new SignInAttempt { Method = method, Result = SignInResultConstants.Failed, Reason = reason, Subject = subject, ClientId = clientId }, cancellationToken);
    }

    private static async Task<(IdentityUserEntity User, UserTwoFactorService TwoFactor)> TwoFactorOfAsync(ClaimsPrincipal principal, HttpContext http, CancellationToken cancellationToken)
    {
        var services = http.RequestServices;
        var claimType = services.GetRequiredService<IdentityCoreOptions>().Claims.UserIdClaimType;
        var user = await FindAsync(services, principal.FindFirst(claimType)?.Value, cancellationToken)
            ?? throw AppErrorFactory.Unauthorized("The account no longer exists.").ToException();
        return (user, services.GetRequiredService<UserTwoFactorService>());
    }

    private static async Task<IdentityUserEntity?> FindAsync(IServiceProvider services, string? id, CancellationToken cancellationToken)
        => TryParseKey(id, out var key)
            ? await services.GetRequiredService<UserAccountService>().FindByIdAsync(key, cancellationToken)
            : null;

    private static bool TryParseKey(string? value, out Guid key) => Guid.TryParse(value, out key);
}
