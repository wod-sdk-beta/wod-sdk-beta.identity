using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using WoD.Sdk.Beta.Be.Foundation.Errors;
using WoD.Sdk.Beta.Be.Identity.Core.Endpoints;
using WoD.Sdk.Beta.Be.Identity.Core.Passwords;
using WoD.Sdk.Beta.Be.Identity.Core.RefreshTokens;
using WoD.Sdk.Beta.Be.Identity.Core.Sessions;
using WoD.Sdk.Beta.Be.Identity.Core.SignInLog;
using WoD.Sdk.Beta.Be.Identity.Core.Tokens;
using WoD.Sdk.Beta.Be.Identity.Core.TwoFactor;
using WoD.Sdk.Beta.Be.Identity.Jwt.Issuance;

namespace WoD.Sdk.Beta.Be.Identity.Core.SignIn.Completion;

/// <summary>Finishes every sign-in the same way: the session of a success, the challenge of a second factor, the ticket of a required change, or the refusal.</summary>
/// <param name="options">Identity options: the session claim and the password change confirmation.</param>
/// <param name="accounts">The core account service.</param>
/// <param name="signIn">The sign-in service, which sends a second-factor code.</param>
/// <param name="principals">The principal factory of a reissued cookie.</param>
/// <param name="handlers">The handlers a slice registered for its entries.</param>
/// <param name="sessions">The sessions slice; null starts no session.</param>
/// <param name="tokens">The token issuer; null leaves a cookie-only host.</param>
/// <param name="jwt">The issuer's options, for the access token's lifetime.</param>
/// <param name="refreshTokens">The refresh tokens; null issues none.</param>
/// <param name="twoFactorMethods">The delivered-code methods; null leaves only the authenticator.</param>
/// <param name="twoFactor">The two-factor options, for the automatic send.</param>
public sealed class SignInCompletion(
    IdentityCoreOptions options,
    UserAccountService accounts,
    SignInService signIn,
    UserClaimsPrincipalFactory principals,
    IEnumerable<ISignInCompletionHandler> handlers,
    UserSessionService? sessions = null,
    ITokenIssuer? tokens = null,
    JwtTokenIssuerOptions? jwt = null,
    RefreshTokenService? refreshTokens = null,
    UserTwoFactorMethodService? twoFactorMethods = null,
    TwoFactorOptions? twoFactor = null)
{
    private const string BearerUnsupportedMessage = "Bearer sign-in is not enabled on this instance; sign in with ?useCookies=true.";

    /// <summary>The mode <c>?useCookies=</c> asks for.</summary>
    /// <param name="useCookies">The query value.</param>
    public static SessionMode ModeOf(bool? useCookies) => useCookies == true ? SessionMode.Cookie : SessionMode.Bearer;

    /// <summary>Refuses, before any credential is checked, a bearer sign-in on a host without bearer tokens: <c>400 BearerSignInUnsupported</c>.</summary>
    /// <param name="mode">The requested mode.</param>
    public void RequireMode(SessionMode mode)
    {
        if (mode == SessionMode.Bearer && tokens is null)
            throw BearerUnsupported(BearerUnsupportedMessage).ToException();
    }

    /// <summary>Finishes <paramref name="request"/>'s result; never throws for a refusal.</summary>
    /// <param name="http">The request.</param>
    /// <param name="request">The judged sign-in.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<SignInCompletionOutcome> CompleteAsync(HttpContext http, SignInCompletionRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(request);
        var result = request.Result;
        return result switch
        {
            { Status: SignInStatus.Succeeded } => await SucceedAsync(http, request, cancellationToken),
            { Status: SignInStatus.RequiresTwoFactor, TwoFactorTicket: not null, UserId: not null } => await ChallengeAsync(request, cancellationToken),
            { Status: SignInStatus.PasswordChangeRequired, PasswordChangeTicket: { } ticket } => new SignInCompletionOutcome
            {
                Status = SignInCompletionStatus.PasswordChangeRequired,
                PasswordChange = new PasswordChangeRequiredDto { Confirmation = options.Password.Change.Confirmation.ToString(), Ticket = ticket },
            },
            _ => Refused(RefusalOf(result, request.FailedError)),
        };
    }

    /// <summary>Issues the cookie again for a session a change kept: a fresh principal with the presented <c>amr</c>, the same <c>sid</c> and expiry.</summary>
    /// <param name="http">The request.</param>
    /// <param name="user">The person whose cookie is renewed.</param>
    /// <param name="presented">The principal the request came with.</param>
    /// <param name="sessionId">The kept session.</param>
    /// <param name="cookie">The authentication of the cookie being replaced.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task ReissueCookieAsync(
        HttpContext http,
        IdentityUserEntity user,
        ClaimsPrincipal presented,
        Guid sessionId,
        AuthenticateResult cookie,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(presented);
        ArgumentNullException.ThrowIfNull(cookie);
        var fresh = await principals.CreateAsync(user, cancellationToken: cancellationToken);
        if (fresh.Identity is ClaimsIdentity identity)
        {
            foreach (var method in presented.FindAll(AuthenticationMethodConstants.ClaimType))
                identity.AddClaim(new Claim(AuthenticationMethodConstants.ClaimType, method.Value));

            identity.AddClaim(new Claim(options.Claims.SessionIdClaimType, sessionId.ToString()));
        }

        await http.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            fresh,
            new AuthenticationProperties { IssuedUtc = cookie.Properties?.IssuedUtc, ExpiresUtc = cookie.Properties?.ExpiresUtc, IsPersistent = cookie.Properties?.IsPersistent == true });
    }

    /// <summary>The bearer pair for <paramref name="principal"/>; a new refresh token for <paramref name="user"/> unless <paramref name="refreshToken"/> carries one on.</summary>
    internal async Task<AccessTokenDto> IssueBearerAsync(ClaimsPrincipal principal, IdentityUserEntity? user, string? refreshToken, bool isPersistent, CancellationToken cancellationToken)
    {
        var issuer = tokens ?? throw BearerUnsupported(BearerUnsupportedMessage).ToException();
        var lifetime = jwt?.Lifetime ?? TimeSpan.FromHours(1);
        if (refreshToken is null && user is not null && refreshTokens is not null)
            refreshToken = (await refreshTokens.IssueAsync(user, isPersistent, cancellationToken)).Token;

        return new AccessTokenDto
        {
            AccessToken = issuer.Issue(principal.Claims, new TokenIssuanceContext { Lifetime = lifetime }),
            ExpiresIn = (int)lifetime.TotalSeconds,
            RefreshToken = refreshToken,
        };
    }

    /// <summary>The coded refusal of a result that did not succeed.</summary>
    internal static AppError RefusalOf(SignInResult result, AppError? failedError) => result.Status switch
    {
        SignInStatus.LockedOut => IdentityErrors.Of(AppErrorType.TooManyRequests, "The account is temporarily locked out.", IdentityErrorCodeConstants.LockedOut),
        SignInStatus.NotAllowed => NotAllowedOf(result.UnmetPrecondition),
        SignInStatus.RequiresTwoFactor => IdentityErrors.Of(AppErrorType.Unauthorized, "Enter your two-factor code.", IdentityErrorCodeConstants.TwoFactorRequired),
        SignInStatus.PasswordChangeRequired => IdentityErrors.Of(AppErrorType.Forbidden, "Change your password to sign in.", PasswordChangeErrorCodeConstants.ChangeRequired),
        _ => failedError ?? IdentityErrors.Of(AppErrorType.Unauthorized, "The sign-in could not be completed; start again.", IdentityErrorCodeConstants.SignInFailed),
    };

    private static AppError NotAllowedOf(string? unmetPrecondition) => unmetPrecondition switch
    {
        SignInReasonConstants.UnconfirmedEmail
            => IdentityErrors.Of(AppErrorType.Forbidden, "Confirm your email to sign in: open the link we emailed you.", IdentityErrorCodeConstants.EmailConfirmationRequired),
        SignInReasonConstants.UnconfirmedPhone
            => IdentityErrors.Of(AppErrorType.Forbidden, "Confirm your phone number to sign in.", IdentityErrorCodeConstants.PhoneConfirmationRequired),
        _ => IdentityErrors.Of(AppErrorType.Forbidden, "Confirm your email or phone to sign in.", IdentityErrorCodeConstants.SignInNotAllowed),
    };

    private static AppError BearerUnsupported(string message)
        => IdentityErrors.Of(AppErrorType.Validation, message, AccountApiErrorCodeConstants.BearerSignInUnsupported);

    private static SignInCompletionOutcome Refused(AppError error) => new() { Status = SignInCompletionStatus.Refused, Error = error };

    private async Task<SignInCompletionOutcome> SucceedAsync(HttpContext http, SignInCompletionRequest request, CancellationToken cancellationToken)
    {
        var result = request.Result;
        var user = request.User ?? await FindAsync(result.UserId, cancellationToken);
        if (user is null || result.Principal is null)
            return Refused(RefusalOf(new SignInResult { Status = SignInStatus.Failed }, failedError: null));

        if (request.Mode == SessionMode.Bearer && tokens is null)
            return Refused(BearerUnsupported(BearerUnsupportedMessage));

        var completed = new SignInCompletedContext { Http = http, User = user, Mode = request.Mode, SignIn = request.Context };
        foreach (var handler in handlers)
            await handler.OnSucceededAsync(completed, cancellationToken);

        if (request.Mode == SessionMode.Bearer)
        {
            var pair = await IssueBearerAsync(result.Principal, user, refreshToken: null, request.IsPersistent, cancellationToken);
            return new SignInCompletionOutcome { Status = SignInCompletionStatus.SessionStarted, BearerTokens = pair };
        }

        var principal = result.Principal;
        var properties = new AuthenticationProperties();
        Guid? sessionId = null;
        if (sessions is not null && principal.Identity is ClaimsIdentity identity)
        {
            var methods = principal.FindAll(AuthenticationMethodConstants.ClaimType).Select(claim => claim.Value);
            var session = await sessions.StartAsync(user, methods, result.SignInLogEntryId, request.IsPersistent, request.Context.TrustedContactUserId, cancellationToken);
            identity.AddClaim(new Claim(options.Claims.SessionIdClaimType, session.Id.ToString()));
            properties.IssuedUtc = session.CreatedAt;
            properties.ExpiresUtc = session.ExpiresAt;
            properties.IsPersistent = sessions.IsCookiePersistent(request.IsPersistent);
            sessionId = session.Id;
        }

        await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal, properties);
        return new SignInCompletionOutcome { Status = SignInCompletionStatus.SessionStarted, SessionId = sessionId };
    }

    private async Task<SignInCompletionOutcome> ChallengeAsync(SignInCompletionRequest request, CancellationToken cancellationToken)
    {
        var result = request.Result;
        var ticket = result.TwoFactorTicket!;
        var method = request.ChosenTwoFactorMethod ?? result.TwoFactorMethod ?? TwoFactorMethodNameConstants.Authenticator;
        IReadOnlyList<string>? methods = null;
        bool? isCodeSent = null;
        DateTimeOffset? codeExpiresAt = null;
        if (twoFactorMethods is not null && (request.User ?? await FindAsync(result.UserId, cancellationToken)) is { } user)
        {
            methods = await twoFactorMethods.GetAvailableMethodsAsync(user, cancellationToken);
            var isDelivered = !string.Equals(method, TwoFactorMethodNameConstants.Authenticator, StringComparison.OrdinalIgnoreCase);
            if (isDelivered && (request.ChosenTwoFactorMethod is not null || twoFactor?.IsCodeSentAutomatically == true))
            {
                var sent = await signIn.SendTwoFactorCodeAsync(user.Id, ticket, method, cancellationToken: cancellationToken);
                if (sent.Status is not TwoFactorCodeStatus.Sent and not TwoFactorCodeStatus.RateLimited)
                    return Refused(TwoFactorErrors.FailureOf(sent));

                isCodeSent = sent.IsSent;
                codeExpiresAt = sent.ExpiresAt;
            }
        }

        return new SignInCompletionOutcome
        {
            Status = SignInCompletionStatus.TwoFactorRequired,
            Challenge = new TwoFactorChallenge
            {
                UserId = result.UserId!,
                Ticket = ticket,
                Method = method,
                Methods = methods,
                IsCodeSent = isCodeSent,
                CodeExpiresAt = codeExpiresAt,
            },
        };
    }

    private async Task<IdentityUserEntity?> FindAsync(string? id, CancellationToken cancellationToken)
        => Guid.TryParse(id, out var key) ? await accounts.FindByIdAsync(key, cancellationToken) : null;
}
