using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using WoD.Sdk.Beta.Be.Identity.Core.EmailSignIn;
using WoD.Sdk.Beta.Be.Identity.Core.Invitations;
using WoD.Sdk.Beta.Be.Identity.Core.Passkeys;
using WoD.Sdk.Beta.Be.Identity.Core.PersonalData;
using WoD.Sdk.Beta.Be.Identity.Core.Passwords;
using WoD.Sdk.Beta.Be.Identity.Core.ProfilePictures;
using WoD.Sdk.Beta.Be.Identity.Core.Sessions;
using WoD.Sdk.Beta.Be.Identity.Core.TwoFactor;
using WoD.Sdk.Beta.Be.Identity.Jwt.Issuance;

namespace WoD.Sdk.Beta.Be.Identity.Core.Endpoints;

/// <summary>Maps the account HTTP API over the registered identity slices, one endpoint class per slice (see <c>endpoints.md</c>).</summary>
public static class UserAccountEndpointRouteBuilderExtensions
{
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
            PasswordChangeEndpoints.Map(endpoints);

        if (endpoints.ServiceProvider.GetService<IServiceProviderIsService>()?.IsService(typeof(InvitationService)) == true)
            InvitationEndpoints.Map(endpoints);

        if (endpoints.ServiceProvider.GetService<IServiceProviderIsService>()?.IsService(typeof(UserTwoFactorService)) == true)
            TwoFactorEndpoints.Map(endpoints);

        if (endpoints.ServiceProvider.GetService<IServiceProviderIsService>()?.IsService(typeof(UserPersonalDataService)) == true)
            PersonalDataEndpoints.Map(endpoints);

        if (endpoints.ServiceProvider.GetService<IServiceProviderIsService>()?.IsService(typeof(UserEmailSignInService)) == true)
            EmailSignInEndpoints.Map(endpoints);

        if (endpoints.ServiceProvider.GetService<IServiceProviderIsService>()?.IsService(typeof(UserPasskeyService)) == true)
            PasskeyEndpoints.Map(endpoints);

        if (endpoints.ServiceProvider.GetService<IServiceProviderIsService>()?.IsService(typeof(IProfilePictureStore)) == true)
            endpoints.MapProfilePictureEndpoint();

        if (endpoints.ServiceProvider.GetService<IServiceProviderIsService>()?.IsService(typeof(UserSessionService)) == true)
            SessionEndpoints.Map(endpoints);

        return endpoints;
    }
}
