using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using WoD.Sdk.Beta.Be.Foundation.Errors;
using WoD.Sdk.Beta.Be.Identity.Core.Emails;
using WoD.Sdk.Beta.Be.Identity.Core.Endpoints;
using WoD.Sdk.Beta.Be.Identity.Core.SignIn;
using WoD.Sdk.Beta.Be.Identity.Core.SignIn.Completion;
using WoD.Sdk.Beta.Be.Identity.Core.SignInLog;

namespace WoD.Sdk.Beta.Be.Identity.Core.EmailSignIn;

/// <summary>The email sign-in routes of the account API: send a code or link, and sign in with it.</summary>
internal static class EmailSignInEndpoints
{
    private const string Email = SignInMethodOptions.EmailMethod;

    /// <summary>Maps <c>email-sign-in/send</c> and <c>email-sign-in</c> onto <paramref name="endpoints"/>.</summary>
    /// <param name="endpoints">The route builder or group.</param>
    internal static void Map(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/email-sign-in/send", SendAsync).RequireMethods(Email).LimitCredentials(endpoints);
        endpoints.MapPost("/email-sign-in", SignInAsync).RequireMethods(Email).LimitCredentials(endpoints);
    }

    private static async Task<IResult> SendAsync(
        EmailSignInSendApiRequest request,
        [FromServices] UserEmailSignInService signIn,
        [FromServices] UserAccountMailService? mail,
        CancellationToken cancellationToken)
    {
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

    // The sign-in services are nullable: they bind before the email method gate, which must answer 404 first on a host without them.
    private static async Task<IResult> SignInAsync(
        EmailSignInApiRequest request,
        bool? useCookies,
        string? clientId,
        [FromServices] UserEmailSignInService emailSignIn,
        [FromServices] SignInCompletion? completionService,
        [FromServices] SignInService? signInService,
        [FromServices] SignInLogService? log,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        var completion = Registered(completionService);
        var mode = SignInCompletion.ModeOf(useCookies);
        completion.RequireMode(mode);
        var context = new SignInContext { ClientId = clientId };
        var byLink = !string.IsNullOrWhiteSpace(request.Token);
        var logMethod = byLink ? SignInMethodConstants.EmailLink : SignInMethodConstants.EmailCode;
        var user = byLink
            ? await emailSignIn.VerifyLinkTokenAsync(request.Email, request.Token!, cancellationToken)
            : await emailSignIn.VerifyCodeAsync(request.Email, request.Code ?? string.Empty, cancellationToken);
        if (user is null)
        {
            if (log is not null)
                await log.RecordAsync(new SignInAttempt { Method = logMethod, Result = SignInResultConstants.Failed, Reason = SignInReasonConstants.InvalidLinkOrCode, Subject = request.Email, ClientId = clientId }, cancellationToken);

            throw IdentityErrors.Of(AppErrorType.Unauthorized, "The link or code is invalid or has expired.", IdentityErrorCodeConstants.InvalidEmailSignIn).ToException();
        }

        var result = await Registered(signInService).SignInAsync(user, [AuthenticationMethodConstants.OneTimePassword], logMethod, context, cancellationToken);
        var completed = await completion.CompleteAsync(
            http,
            new SignInCompletionRequest { Result = result, Mode = mode, IsPersistent = request.IsPersistent, Context = context, User = user },
            cancellationToken);
        return completed.ToResult(http);
    }

    /// <summary>A slice's service a handler needs, as the container would refuse it.</summary>
    private static T Registered<T>(T? service)
        where T : class
        => service ?? throw new InvalidOperationException($"No service for type '{typeof(T)}' has been registered.");
}
