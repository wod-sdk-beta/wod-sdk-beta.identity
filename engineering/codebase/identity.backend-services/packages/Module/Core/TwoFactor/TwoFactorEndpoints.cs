using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using WoD.Sdk.Beta.Be.Foundation.Errors;
using WoD.Sdk.Beta.Be.Identity.Core.Endpoints;
using WoD.Sdk.Beta.Be.Identity.Core.SignIn;
using WoD.Sdk.Beta.Be.Identity.Core.SignIn.Completion;
using WoD.Sdk.Beta.Be.Identity.Core.SignInLog;
using WoD.Sdk.Beta.Be.Web.Contracts;
using FromServicesAttribute = Microsoft.AspNetCore.Mvc.FromServicesAttribute;

namespace WoD.Sdk.Beta.Be.Identity.Core.TwoFactor;

// The Auth package has a CurrentUser namespace, which an imported type would lose to.
using CurrentUser = WoD.Sdk.Beta.Be.Identity.Core.Endpoints.CurrentUser;

/// <summary>The two-factor routes of the account API: the signed-in person's <c>manage/2fa</c> routes and the second step of a sign-in.</summary>
internal static class TwoFactorEndpoints
{
    /// <summary>
    /// Maps <c>manage/2fa</c> (status, authenticator, enable, disable, recovery-codes, preferred, methods/{method}/send,
    /// methods/{method}/enable) and <c>sign-in/two-factor</c> onto <paramref name="endpoints"/>.
    /// </summary>
    /// <param name="endpoints">The route builder or group.</param>
    internal static void Map(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/manage/2fa", StatusAsync).RequireAuthorization();
        endpoints.MapPost("/manage/2fa/authenticator", ResetAuthenticatorAsync).RequireAuthorization().LimitCredentials(endpoints);
        endpoints.MapPost("/manage/2fa/enable", EnableTwoFactorAsync).RequireAuthorization().LimitCredentials(endpoints);
        endpoints.MapPost("/manage/2fa/disable", DisableAsync).RequireAuthorization().LimitCredentials(endpoints);
        endpoints.MapPost("/manage/2fa/recovery-codes", RegenerateRecoveryCodesAsync).RequireAuthorization().LimitCredentials(endpoints);
        endpoints.MapPost("/manage/2fa/preferred", SetPreferredMethodAsync).RequireAuthorization();
        endpoints.MapPost("/manage/2fa/methods/{method}/send", SendMethodCodeAsync).RequireAuthorization().LimitCredentials(endpoints);
        endpoints.MapPost("/manage/2fa/methods/{method}/enable", EnableMethodAsync).RequireAuthorization().LimitCredentials(endpoints);
        endpoints.MapPost("/sign-in/two-factor", SecondFactorSignInAsync).LimitCredentials(endpoints);
    }

    // SignInService is nullable: a refusal before it is asked (a bad ticket) answers 401 on a host without it, as the container-based handler did.
    private static async Task<IResult> SecondFactorSignInAsync(
        TwoFactorSignInApiRequest request,
        bool? useCookies,
        string? clientId,
        [FromServices] SignInCompletion completion,
        [FromServices] SignInService? signInService,
        [FromServices] SignInLogService? log,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        var mode = SignInCompletion.ModeOf(useCookies);
        completion.RequireMode(mode);
        var context = new SignInContext { ClientId = clientId };
        var method = request.TwoFactorMethod ?? TwoFactorMethodNameConstants.Authenticator;
        if (!Guid.TryParse(request.UserId, out var userId))
        {
            if (log is not null)
                await log.RecordAsync(new SignInAttempt { Method = SignInMethodConstants.SecondFactor(method), Result = SignInResultConstants.Failed, Reason = SignInReasonConstants.InvalidTicket, ClientId = clientId }, cancellationToken);

            throw IdentityErrors.Of(AppErrorType.Unauthorized, "The sign-in has expired; start again.", IdentityErrorCodeConstants.SignInFailed).ToException();
        }

        var signIn = Registered(signInService);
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

    private static async Task<IResult> StatusAsync(
        CurrentUser current,
        [FromServices] UserTwoFactorService twoFactor,
        [FromServices] UserTwoFactorMethodService? methods,
        CancellationToken cancellationToken)
    {
        var user = current.User;
        return Results.Ok(ApiResponse<TwoFactorStatusDto>.Ok(new TwoFactorStatusDto
        {
            IsEnabled = user.IsTwoFactorEnabled,
            HasAuthenticator = await twoFactor.GetAuthenticatorKeyAsync(user, cancellationToken) is not null,
            RecoveryCodesLeft = await twoFactor.CountRecoveryCodesAsync(user, cancellationToken),
            Methods = methods is null ? [] : await methods.GetAvailableMethodsAsync(user, cancellationToken),
            PreferredMethod = methods is null ? null : await methods.GetPreferredMethodAsync(user, cancellationToken),
        }));
    }

    private static async Task<IResult> ResetAuthenticatorAsync(
        TwoFactorProofApiRequest? request,
        CurrentUser current,
        [FromServices] UserTwoFactorService twoFactor,
        [FromServices] ReauthenticationService reauthentication,
        CancellationToken cancellationToken)
    {
        var user = current.User;
        await ReauthenticationProofs.RequireSecondFactorAsync(reauthentication, user, request?.Code, request?.RecoveryCode, cancellationToken);
        var key = await twoFactor.ResetAuthenticatorKeyAsync(user, cancellationToken);
        var uri = await twoFactor.GetAuthenticatorUriAsync(user, key, cancellationToken);
        return Results.Ok(ApiResponse<AuthenticatorSetupDto>.Ok(new AuthenticatorSetupDto { SharedKey = key, AuthenticatorUri = uri!.ToString() }));
    }

    private static Task<IResult> EnableTwoFactorAsync(
        EnableTwoFactorApiRequest request,
        CurrentUser current,
        [FromServices] UserTwoFactorService twoFactor,
        [FromServices] ReauthenticationService reauthentication,
        [FromServices] UserTwoFactorMethodService? methods,
        CancellationToken cancellationToken)
        => EnableAsync(null, request, current, twoFactor, reauthentication, methods, cancellationToken);

    private static Task<IResult> EnableMethodAsync(
        string method,
        EnableTwoFactorApiRequest request,
        CurrentUser current,
        [FromServices] UserTwoFactorService twoFactor,
        [FromServices] ReauthenticationService reauthentication,
        [FromServices] UserTwoFactorMethodService? methods,
        CancellationToken cancellationToken)
        => EnableAsync(method, request, current, twoFactor, reauthentication, methods, cancellationToken);

    /// <summary>Turns two-factor on with the authenticator's pending key (<paramref name="method"/> null) or with a method's code, behind one proof: the password or a fresh sign-in while it is off, a code judged against the lockout while it is on.</summary>
    private static async Task<IResult> EnableAsync(
        string? method,
        EnableTwoFactorApiRequest request,
        CurrentUser current,
        UserTwoFactorService twoFactor,
        ReauthenticationService reauthentication,
        UserTwoFactorMethodService? methods,
        CancellationToken cancellationToken)
    {
        var user = current.User;
        IdentityResult enabled;
        if (user.IsTwoFactorEnabled)
        {
            // Already on, so this swaps in the pending key or adds a method: its code is judged against the lockout like any second-factor proof.
            var (status, result) = await reauthentication.EnableTwoFactorAsync(user, request.Code, method, cancellationToken);
            if (status == ReauthenticationStatus.LockedOut)
                throw ReauthenticationProofs.LockedOut().ToException();

            enabled = result;
        }
        else
        {
            await ReauthenticationProofs.RequireEnrollmentAsync(reauthentication, user, request.Password, current.SessionId, cancellationToken);
            enabled = method is null
                ? await twoFactor.EnableAsync(user, request.Code, cancellationToken)
                : await Registered(methods).EnableAsync(user, method, request.Code, cancellationToken);
        }

        if (!enabled.IsSuccess)
            throw IdentityErrors.Validation(enabled).ToException();

        var codes = await twoFactor.GenerateRecoveryCodesAsync(user, cancellationToken);
        return Results.Ok(ApiResponse<RecoveryCodesDto>.Ok(new RecoveryCodesDto { RecoveryCodes = codes }));
    }

    private static async Task<IResult> DisableAsync(
        TwoFactorProofApiRequest? request,
        CurrentUser current,
        [FromServices] UserTwoFactorService twoFactor,
        [FromServices] ReauthenticationService reauthentication,
        CancellationToken cancellationToken)
    {
        await ReauthenticationProofs.RequireSecondFactorAsync(reauthentication, current.User, request?.Code, request?.RecoveryCode, cancellationToken);
        await twoFactor.DisableAsync(current.User, cancellationToken);
        return Results.NoContent();
    }

    private static async Task<IResult> RegenerateRecoveryCodesAsync(
        TwoFactorProofApiRequest? request,
        CurrentUser current,
        [FromServices] UserTwoFactorService twoFactor,
        [FromServices] ReauthenticationService reauthentication,
        CancellationToken cancellationToken)
    {
        var user = current.User;
        if (!user.IsTwoFactorEnabled)
            throw IdentityErrors.Of(AppErrorType.Conflict, "Enable two-factor before generating recovery codes.", IdentityErrorCodeConstants.AuthenticatorNotConfigured).ToException();

        await ReauthenticationProofs.RequireSecondFactorAsync(reauthentication, user, request?.Code, request?.RecoveryCode, cancellationToken);

        var codes = await twoFactor.GenerateRecoveryCodesAsync(user, cancellationToken);
        return Results.Ok(ApiResponse<RecoveryCodesDto>.Ok(new RecoveryCodesDto { RecoveryCodes = codes }));
    }

    private static async Task<IResult> SetPreferredMethodAsync(
        TwoFactorMethodApiRequest request,
        CurrentUser current,
        [FromServices] UserTwoFactorMethodService methods,
        CancellationToken cancellationToken)
    {
        var chosen = await methods.SetPreferredMethodAsync(current.User, request.Method, cancellationToken);
        if (!chosen.IsSuccess)
            throw IdentityErrors.Validation(chosen).ToException();

        return Results.NoContent();
    }

    private static async Task<IResult> SendMethodCodeAsync(
        string method,
        CurrentUser current,
        [FromServices] UserTwoFactorMethodService methods,
        CancellationToken cancellationToken)
    {
        var sent = await methods.SendCodeAsync(current.User, method, cancellationToken: cancellationToken);
        return sent.IsSent
            ? Results.Ok(ApiResponse<TwoFactorCodeSentDto>.Ok(new TwoFactorCodeSentDto { Method = sent.Method, ExpiresAt = sent.ExpiresAt }))
            : throw TwoFactorErrors.FailureOf(sent).ToException();
    }

    /// <summary>A slice's service a handler needs, as the container would refuse it.</summary>
    private static T Registered<T>(T? service)
        where T : class
        => service ?? throw new InvalidOperationException($"No service for type '{typeof(T)}' has been registered.");
}
