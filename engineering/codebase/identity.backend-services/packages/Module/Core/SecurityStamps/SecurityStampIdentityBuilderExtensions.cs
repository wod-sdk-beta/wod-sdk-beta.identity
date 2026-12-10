using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using WoD.Sdk.Beta.Be.Foundation.Options;

namespace WoD.Sdk.Beta.Be.Identity.Core.SecurityStamps;

/// <summary>Opts security-stamp revocation into an identity registration.</summary>
public static class SecurityStampIdentityBuilderExtensions
{
    /// <summary>
    /// Reject cookie and JWT bearer principals whose security stamp no longer matches the stored user's. Hooks every
    /// cookie scheme's <c>OnValidatePrincipal</c> and every bearer scheme's <c>OnTokenValidated</c>.
    /// </summary>
    /// <param name="builder">The identity builder.</param>
    /// <param name="configure">Optional interval and missing-stamp behavior.</param>
    public static IdentityBuilder AddSecurityStampValidation(
        this IdentityBuilder builder,
        Action<SecurityStampValidationOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var services = builder.Services;
        services.AddValidatedOptions(
            configure,
            options => options.Validate(o => o.ValidationInterval >= TimeSpan.Zero, "SecurityStampValidationOptions.ValidationInterval must not be negative."));
        services.AddMemoryCache();
        services.TryAddScoped<SecurityStampValidator>();

        services.PostConfigureAll<CookieAuthenticationOptions>(cookie =>
        {
            var previous = cookie.Events.OnValidatePrincipal;
            cookie.Events.OnValidatePrincipal = async context =>
            {
                await previous(context);
                if (context.Principal is null)
                    return;

                var validator = context.HttpContext.RequestServices.GetRequiredService<SecurityStampValidator>();
                if (!await validator.ValidateAsync(context.Principal, context.HttpContext.RequestAborted))
                {
                    context.RejectPrincipal();
                    await context.HttpContext.SignOutAsync(context.Scheme.Name);
                }
            };
        });

        services.PostConfigureAll<JwtBearerOptions>(bearer =>
        {
            bearer.Events ??= new JwtBearerEvents();
            var previous = bearer.Events.OnTokenValidated;
            bearer.Events.OnTokenValidated = async context =>
            {
                await previous(context);
                if (context.Principal is null || context.Result is { Failure: not null })
                    return;

                var validator = context.HttpContext.RequestServices.GetRequiredService<SecurityStampValidator>();
                if (!await validator.ValidateAsync(context.Principal, context.HttpContext.RequestAborted))
                    context.Fail("The security stamp is no longer valid.");
            };
        });

        return builder;
    }
}
