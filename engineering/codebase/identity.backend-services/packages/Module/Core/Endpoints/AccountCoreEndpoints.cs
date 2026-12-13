using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using WoD.Sdk.Beta.Be.Foundation.Errors;
using WoD.Sdk.Beta.Be.Identity.Core.Emails;
using WoD.Sdk.Beta.Be.Identity.Core.Invitations;
using WoD.Sdk.Beta.Be.Identity.Core.Passwords;
using WoD.Sdk.Beta.Be.Identity.Core.RefreshTokens;
using WoD.Sdk.Beta.Be.Identity.Core.Sessions;
using WoD.Sdk.Beta.Be.Identity.Core.SignIn;
using WoD.Sdk.Beta.Be.Identity.Core.SignIn.Completion;
using WoD.Sdk.Beta.Be.Identity.Core.TwoFactor;
using WoD.Sdk.Beta.Be.Identity.Jwt.Issuance;
using WoD.Sdk.Beta.Be.Web.Contracts;

namespace WoD.Sdk.Beta.Be.Identity.Core.Endpoints;

/// <summary>The account API's core routes: sign-up, password sign-in, refresh, sign-out, email confirmation, password reset and the account's own info.</summary>
internal static class AccountCoreEndpoints
{
    private const string Password = SignInMethodOptions.PasswordMethod;

    private const string Email = SignInMethodOptions.EmailMethod;

    /// <summary>Maps the core routes onto <paramref name="endpoints"/>.</summary>
    /// <param name="endpoints">The route builder or group.</param>
    internal static void Map(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/sign-up", SignUpAsync).RequireMethods(Password, Email).LimitCredentials(endpoints);
        endpoints.MapPost("/sign-in", SignInAsync).RequireMethods(Password).LimitCredentials(endpoints);
        endpoints.MapPost("/refresh", RefreshAsync);
        endpoints.MapPost("/sign-out", SignOutAsync);
        endpoints.MapPost("/confirm-email", ConfirmEmailAsync).RequireMethods(Email);
        endpoints.MapGet("/confirm-email", ConfirmEmailFromQueryAsync).RequireMethods(Email);
        endpoints.MapPost("/resend-confirmation-email", ResendConfirmationAsync).RequireMethods(Email).LimitCredentials(endpoints);
        endpoints.MapPost("/forgot-password", ForgotPasswordAsync).RequireMethods(Password, Email).LimitCredentials(endpoints);
        endpoints.MapPost("/reset-password", ResetPasswordAsync).RequireMethods(Password, Email).LimitCredentials(endpoints);
        endpoints.MapGet("/manage/info", Info).RequireAuthorization();
    }

    /// <summary>The refusal of a wrong second-factor or recovery code, which carries <paramref name="code"/>.</summary>
    /// <param name="code">The identity code, such as <see cref="IdentityErrorCodeConstants.InvalidTwoFactorCode"/>.</param>
    internal static AppError InvalidCodeError(string code)
        => IdentityErrors.Of(AppErrorType.Unauthorized, "The code is invalid or has expired.", code);

    // The password and email slices are optional while their methods may be off: a missing one is refused in the handler, after the method gate answers.
    private static async Task<IResult> SignUpAsync(
        SignUpApiRequest request,
        [FromServices] UserPasswordService? passwords,
        [FromServices] InvitationService? invitations,
        [FromServices] IOptionsMonitor<SignUpOptions>? signUp,
        [FromServices] UserEmailService? emails,
        [FromServices] UserAccountMailService? mail,
        CancellationToken cancellationToken)
    {
        var invitation = await InvitationEndpoints.InvitationOfAsync(invitations, request.InvitationToken, request.Email, phoneNumber: null, cancellationToken);
        if (invitation is null && signUp?.CurrentValue.IsOpen != true)
            throw IdentityErrors.Of(AppErrorType.Forbidden, "Sign-up is by invitation only; ask an admin for a link.", IdentityErrorCodeConstants.SignUpClosed).ToException();

        var user = new IdentityUserEntity { UserName = string.IsNullOrWhiteSpace(request.UserName) ? request.Email : request.UserName, Email = request.Email };
        var create = Registered(passwords);
        IdentityResult created;
        if (invitation is null)
        {
            created = await create.CreateWithPasswordAsync(user, request.Password, cancellationToken);
        }
        else
        {
            // An invitation resolves only with the invitations slice on.
            (created, var redemption) = await invitations!.RedeemWithAsync(
                invitation,
                token => create.CreateWithPasswordAsync(user, request.Password, token),
                result => result.IsSuccess ? user : null,
                cancellationToken);
            if (redemption is { IsSuccess: false })
                throw InvitationErrors.Of(redemption).ToException();
        }

        if (!created.IsSuccess)
            throw IdentityErrors.Validation(created).ToException();

        var isConfirmationSent = await SendConfirmationAsync(emails, mail, user, request.ReturnUrl, cancellationToken);
        return Results.Ok(ApiResponse<SignedUpAccountDto>.Ok(new SignedUpAccountDto { UserId = user.Id.ToString(), IsConfirmationSent = isConfirmationSent }));
    }

    private static async Task<IResult> SignInAsync(
        SignInApiRequest request,
        bool? useCookies,
        string? clientId,
        [FromServices] SignInCompletion? completionService,
        [FromServices] SignInService? signInService,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        var completion = Registered(completionService);
        var signIn = Registered(signInService);
        var mode = SignInCompletion.ModeOf(useCookies);
        completion.RequireMode(mode);
        var context = new SignInContext { ClientId = clientId };
        var result = await signIn.PasswordSignInAsync(request.Identifier, request.Password, context, cancellationToken);
        var failedError = IdentityErrors.Of(AppErrorType.Unauthorized, "The user name, email or password is incorrect.", IdentityErrorCodeConstants.SignInFailed);
        if (result is { Status: SignInStatus.RequiresTwoFactor, TwoFactorTicket: { } ticket } && Guid.TryParse(result.UserId, out var userId))
        {
            var method = request.TwoFactorMethod ?? result.TwoFactorMethod ?? TwoFactorMethodNameConstants.Authenticator;
            if (!string.IsNullOrWhiteSpace(request.TwoFactorCode))
            {
                result = await signIn.TwoFactorSignInAsync(userId, ticket, method, request.TwoFactorCode, context, cancellationToken);
                failedError = InvalidCodeError(IdentityErrorCodeConstants.InvalidTwoFactorCode);
            }
            else if (!string.IsNullOrWhiteSpace(request.RecoveryCode))
            {
                result = await signIn.RecoveryCodeSignInAsync(userId, ticket, request.RecoveryCode, context, cancellationToken);
                failedError = InvalidCodeError(IdentityErrorCodeConstants.InvalidRecoveryCode);
            }
        }

        var completed = await completion.CompleteAsync(
            http,
            new SignInCompletionRequest { Result = result, Mode = mode, IsPersistent = request.IsPersistent, Context = context, ChosenTwoFactorMethod = request.TwoFactorMethod, FailedError = failedError },
            cancellationToken);
        return completed.ToResult(http);
    }

    private static async Task<IResult> RefreshAsync(
        RefreshAccessApiRequest request,
        [FromServices] RefreshTokenService? refreshTokens,
        [FromServices] ITokenIssuer? issuer,
        [FromServices] SignInService? signInService,
        [FromServices] SignInCompletion? completionService,
        CancellationToken cancellationToken)
    {
        var refresh = refreshTokens is not null && issuer is not null
            ? refreshTokens
            : throw IdentityErrors.Of(AppErrorType.Validation, "Refreshing is not enabled on this instance; sign in with ?useCookies=true.", AccountApiErrorCodeConstants.BearerSignInUnsupported).ToException();
        var signIn = Registered(signInService);
        var completion = Registered(completionService);
        var redeemed = await refresh.RedeemAsync(request.RefreshToken, cancellationToken);
        if (!redeemed.IsSuccess)
            throw IdentityErrors.Of(AppErrorType.Unauthorized, "The session has expired; sign in again.", IdentityErrorCodeConstants.InvalidRefreshToken).ToException();

        var renewed = await signIn.RenewAsync(redeemed.User!, cancellationToken);
        if (!renewed.IsSuccess)
        {
            await refresh.RevokeAsync(redeemed.Token!.Token, cancellationToken);
            throw SignInCompletion.RefusalOf(renewed, failedError: null).ToException();
        }

        var tokens = await completion.IssueBearerAsync(renewed.Principal!, redeemed.User, redeemed.Token!.Token, isPersistent: false, cancellationToken);
        return Results.Ok(ApiResponse<AccessTokenDto>.Ok(tokens));
    }

    /// <summary>
    /// Ends the caller's session. The body is optional, so a browser signs out with an empty <c>POST</c>; a bearer client
    /// sends <c>{ refreshToken }</c> as JSON to revoke it too.
    /// </summary>
    private static async Task<IResult> SignOutAsync(
        ClaimsPrincipal principal,
        HttpContext http,
        [FromServices] RefreshTokenService? refreshTokens,
        [FromServices] UserSessionService? sessions,
        [FromServices] IdentityCoreOptions options,
        [FromServices] IAuthenticationSchemeProvider schemes,
        CancellationToken cancellationToken)
    {
        var request = await ReadOptionalBodyAsync<SignOutApiRequest>(http, cancellationToken);
        if (!string.IsNullOrWhiteSpace(request?.RefreshToken) && refreshTokens is not null)
            await refreshTokens.RevokeAsync(request.RefreshToken, cancellationToken);

        // The cookie's session ends with it, and with it every OIDC token issued under it.
        if (sessions is not null && CurrentUser.SessionOf(principal, options.Claims) is var (userId, sessionId))
            await sessions.RevokeAsync(userId, sessionId, SessionRevokeReasonConstants.SignOut, cancellationToken);

        if (await schemes.GetSchemeAsync(CookieAuthenticationDefaults.AuthenticationScheme) is not null)
            await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);

        return Results.NoContent();
    }

    private static Task<IResult> ConfirmEmailAsync(
        ConfirmEmailApiRequest request,
        [FromServices] UserAccountService accounts,
        [FromServices] UserEmailService? emails,
        CancellationToken cancellationToken)
        => ConfirmAsync(request.UserId, request.Token, accounts, emails, cancellationToken);

    /// <summary>Deprecated: the token in the query lands in service and proxy logs. Kept for one release for older fe-identity clients; remove after the next deploy.</summary>
    private static Task<IResult> ConfirmEmailFromQueryAsync(
        string userId,
        string token,
        [FromServices] UserAccountService accounts,
        [FromServices] UserEmailService? emails,
        CancellationToken cancellationToken)
        => ConfirmAsync(userId, token, accounts, emails, cancellationToken);

    private static async Task<IResult> ConfirmAsync(string userId, string token, UserAccountService accounts, UserEmailService? emails, CancellationToken cancellationToken)
    {
        var user = Guid.TryParse(userId, out var key) ? await accounts.FindByIdAsync(key, cancellationToken) : null;
        var confirmed = user is null
            ? IdentityResult.Failed(new IdentityError { Code = IdentityErrorCodeConstants.InvalidToken, Description = "The link is invalid or has expired." })
            : await Registered(emails).ConfirmEmailAsync(user, token, cancellationToken);
        if (!confirmed.IsSuccess)
            throw IdentityErrors.Validation(confirmed).ToException();

        return Results.NoContent();
    }

    private static async Task<IResult> ResendConfirmationAsync(
        EmailAddressApiRequest request,
        [FromServices] UserAccountService accounts,
        [FromServices] UserEmailService? emails,
        [FromServices] UserAccountMailService? mail,
        CancellationToken cancellationToken)
    {
        var user = await accounts.FindByEmailAsync(request.Email, cancellationToken);
        if (user is { IsEmailConfirmed: false })
            await SendConfirmationAsync(emails, mail, user, request.ReturnUrl, cancellationToken);

        return Results.NoContent();
    }

    private static async Task<IResult> ForgotPasswordAsync(
        EmailAddressApiRequest request,
        [FromServices] UserAccountService accounts,
        [FromServices] UserPasswordService? passwords,
        [FromServices] UserAccountMailService? mail,
        CancellationToken cancellationToken)
    {
        var user = await accounts.FindByEmailAsync(request.Email, cancellationToken);
        if (user is not null && mail is not null)
        {
            var token = Registered(passwords).IssuePasswordResetToken(user);
            await mail.SendPasswordResetAsync(user, token, AccountReturnUrl.LocalOrNull(request.ReturnUrl), cancellationToken);
        }

        return Results.NoContent();
    }

    private static async Task<IResult> ResetPasswordAsync(
        ResetPasswordApiRequest request,
        [FromServices] UserAccountService accounts,
        [FromServices] UserPasswordService? passwords,
        CancellationToken cancellationToken)
    {
        var user = await accounts.FindByEmailAsync(request.Email, cancellationToken);
        var reset = user is null
            ? IdentityResult.Failed(new IdentityError { Code = IdentityErrorCodeConstants.InvalidToken, Description = "The reset link is invalid or has expired." })
            : await Registered(passwords).ResetPasswordAsync(user, request.ResetToken, request.NewPassword, cancellationToken);
        if (!reset.IsSuccess)
            throw IdentityErrors.Validation(reset).ToException();

        return Results.NoContent();
    }

    private static IResult Info(CurrentUser current)
        => Results.Ok(ApiResponse<AccountInfoDto>.Ok(new AccountInfoDto
        {
            UserId = current.User.Id.ToString(),
            UserName = current.User.UserName,
            Email = current.User.Email,
            IsEmailConfirmed = current.User.IsEmailConfirmed,
            IsTwoFactorEnabled = current.User.IsTwoFactorEnabled,
        }));

    private static async Task<bool> SendConfirmationAsync(UserEmailService? emails, UserAccountMailService? mail, IdentityUserEntity user, string? returnUrl, CancellationToken cancellationToken)
        => emails is not null
            && mail is not null
            && await mail.SendConfirmationAsync(user, emails.IssueConfirmationToken(user), AccountReturnUrl.LocalOrNull(returnUrl), cancellationToken);

    /// <summary>A slice's service a handler needs, as the container would refuse it.</summary>
    private static T Registered<T>(T? service)
        where T : class
        => service ?? throw new InvalidOperationException($"No service for type '{typeof(T)}' has been registered.");

    /// <summary>A JSON body when the request carries one, else null; malformed JSON answers <c>400</c>.</summary>
    private static async Task<T?> ReadOptionalBodyAsync<T>(HttpContext http, CancellationToken cancellationToken)
        where T : class
    {
        if (!http.Request.HasJsonContentType() || http.Request.ContentLength == 0)
            return null;

        try
        {
            return await http.Request.ReadFromJsonAsync<T>(cancellationToken);
        }
        catch (JsonException)
        {
            throw AppError.Of(AppErrorType.Validation, "The request body is not valid JSON.").ToException();
        }
    }
}
