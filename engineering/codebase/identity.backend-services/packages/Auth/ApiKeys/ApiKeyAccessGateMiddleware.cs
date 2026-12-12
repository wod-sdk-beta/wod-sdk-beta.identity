using System.Net;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using WoD.Sdk.Beta.Be.Foundation.Errors;
using WoD.Sdk.Beta.Be.Web.ExceptionHandling.Factories;

namespace WoD.Sdk.Beta.Be.Identity.ApiKeys;

/// <summary>Guards the configured paths: everyone presents a live key, and this machine passes only when <see cref="ApiKeyAccessGateOptions.IsLocalAllowedWithoutKey"/> says so.</summary>
/// <remarks>
/// A presented key is always checked — a revoked or unknown key is 401, even from this machine. Local-only paths
/// answer 403 to a key. Open paths pass untouched. Failures render as ProblemDetails.
/// </remarks>
/// <param name="next">The next middleware.</param>
/// <param name="options">The gate's paths and local pass.</param>
/// <param name="reader">The reader of a presented secret.</param>
/// <param name="forwarded">The forwarded-headers options, read for the name of the header that middleware leaves behind.</param>
public sealed class ApiKeyAccessGateMiddleware(
    RequestDelegate next,
    IOptions<ApiKeyAccessGateOptions> options,
    ApiKeySecretReader reader,
    IOptions<ForwardedHeadersOptions> forwarded)
{
    private const string ForwardedPrefix = "X-Forwarded-";

    private static readonly string[] ProxyHeaders =
    [
        "Forwarded", "X-Original-For", "X-Real-IP", "X-Client-IP", "CF-Connecting-IP", "True-Client-IP", "Fastly-Client-IP", "X-Cluster-Client-IP",
    ];

    /// <summary>Lets the request through, or answers 401 or 403 with a problem.</summary>
    /// <param name="context">The request context.</param>
    /// <returns>A task that completes when the request is handled.</returns>
    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var gate = options.Value;
        var path = context.Request.Path;
        if (!gate.GuardedPaths.Any(path.StartsWithSegments) || gate.OpenPaths.Any(path.StartsWithSegments))
        {
            await next(context);
            return;
        }

        if (reader.Read(context.Request) is not null)
        {
            var result = await context.AuthenticateAsync(ApiKeyAuthenticationDefaults.Scheme);
            if (!result.Succeeded)
            {
                await WriteProblemAsync(context, AppErrorFactory.Unauthorized("The API key is not valid or was revoked."));
                return;
            }

            if (gate.LocalOnlyPaths.Any(path.StartsWithSegments))
            {
                await WriteProblemAsync(context, AppErrorFactory.Forbidden("This is managed from the app's own machine, not with a key."));
                return;
            }

            context.User = result.Principal;
            await next(context);
            return;
        }

        if ((gate.IsLocalAllowedWithoutKey && IsLocal(context)) || context.User.Identity?.IsAuthenticated == true)
        {
            await next(context);
            return;
        }

        await WriteProblemAsync(
            context,
            AppErrorFactory.Unauthorized("An API key is required; send it as a Bearer token or in the key header."));
    }

    /// <summary>Checks whether a request comes from this machine: a loopback remote address and no proxy header at all.</summary>
    /// <remarks>
    /// The address is the one the forwarded-headers middleware left. A header can be sent by anyone, and a same-host proxy
    /// forwards remote callers from loopback, so any proxy header marks a proxied caller: <c>Forwarded</c>, every
    /// <c>X-Forwarded-*</c>, the client-address headers of common proxies and CDNs, and the header the forwarded-headers
    /// middleware leaves for the address it replaced (<see cref="ForwardedHeadersOptions.OriginalForHeaderName"/>, renamed or not).
    /// Loopback is <see cref="IPAddress.IsLoopback"/>'s answer: <c>127.0.0.0/8</c>, <c>::1</c> and <c>::ffff:127.0.0.1</c>, not other mapped addresses.
    /// </remarks>
    /// <param name="context">The request context.</param>
    /// <returns><c>true</c> for a loopback address with no proxy header; an absent address is not local.</returns>
    private bool IsLocal(HttpContext context)
    {
        var originalFor = forwarded.Value.OriginalForHeaderName;
        return context.Connection.RemoteIpAddress is { } address
            && IPAddress.IsLoopback(address)
            && !context.Request.Headers.Keys.Any(header => IsProxyHeader(header, originalFor));
    }

    /// <summary>Whether a request header name is one a proxy adds.</summary>
    /// <param name="header">The header name.</param>
    /// <param name="originalFor">The configured name of the forwarded-headers middleware's original-address header.</param>
    private static bool IsProxyHeader(string header, string originalFor)
        => header.StartsWith(ForwardedPrefix, StringComparison.OrdinalIgnoreCase)
            || string.Equals(header, originalFor, StringComparison.OrdinalIgnoreCase)
            || ProxyHeaders.Contains(header, StringComparer.OrdinalIgnoreCase);

    /// <summary>Answers with the SDK's ProblemDetails rendering of an error, or a plain problem without the SDK web floor.</summary>
    /// <param name="context">The request context.</param>
    /// <param name="error">The error to render.</param>
    /// <returns>A task that completes when the response is written.</returns>
    private static async Task WriteProblemAsync(HttpContext context, AppError error)
    {
        var factory = context.RequestServices.GetService<IAppErrorProblemDetailsFactory>();
        var problem = factory?.Create(error, context) ?? new ProblemDetails
        {
            Status = error.Type == AppErrorType.Forbidden ? StatusCodes.Status403Forbidden : StatusCodes.Status401Unauthorized,
            Title = error.Type.ToString(),
            Detail = error.Message,
        };
        context.Response.StatusCode = problem.Status ?? StatusCodes.Status401Unauthorized;

        var writer = context.RequestServices.GetService<IProblemDetailsService>();
        if (writer is not null && await writer.TryWriteAsync(new ProblemDetailsContext { HttpContext = context, ProblemDetails = problem }))
            return;

        await context.Response.WriteAsJsonAsync(problem, (System.Text.Json.JsonSerializerOptions?)null, "application/problem+json");
    }
}
