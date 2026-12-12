using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using OpenIddict.Validation;
using OpenIddict.Validation.AspNetCore;
using WoD.Sdk.Beta.Be.Identity.Core;

namespace WoD.Sdk.Beta.Be.Identity.OidcServer;

/// <summary>Holds a service-token route's audience, bound from the route's settings section.</summary>
public sealed class ServiceTokenRouteOptions
{
    /// <summary>Gets the absolute HTTPS resource URI whose tokens the route accepts; null admits none.</summary>
    public Uri? Audience { get; set; }
}

/// <summary>Wires the routes the instance serves to other services: one policy per route over the instance's own tokens.</summary>
public static class ServiceTokenRouteExtensions
{
    /// <summary>
    /// Adds the policy <paramref name="policy"/> for a route that answers a service's own client-credentials token: the
    /// <paramref name="scope"/> and the audience bound from <paramref name="section"/>'s <c>Audience</c>
    /// (<see cref="ServiceTokenRequirement"/>). The instance's token validation is registered once for all such routes,
    /// and each audience joins its accepted audiences. A product's Identity-served route reuses it.
    /// </summary>
    /// <remarks>
    ///   - service tokens get no token entry, so entry validation is not enabled; the token's short lifetime ends it
    ///   - a section with no <c>Audience</c> makes a policy that admits no token, so a route mapped by mistake stays closed
    /// </remarks>
    /// <param name="services">The service collection.</param>
    /// <param name="section">The settings section holding <c>Audience</c>.</param>
    /// <param name="scope">The scope the route needs.</param>
    /// <param name="policy">The authorization policy to register.</param>
    /// <param name="extend">Adds the route's own requirements to the policy.</param>
    public static IServiceCollection AddServiceTokenRoute(this IServiceCollection services, string section, string scope, string policy,
        Action<AuthorizationPolicyBuilder>? extend = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(section);
        ArgumentException.ThrowIfNullOrWhiteSpace(scope);
        ArgumentException.ThrowIfNullOrWhiteSpace(policy);

        services.AddOptions<ServiceTokenRouteOptions>(policy).BindConfiguration(section);
        if (!services.Any(descriptor => descriptor.ServiceType == typeof(ValidationRegistered)))
        {
            services.AddSingleton<ValidationRegistered>();
            services.AddOpenIddict().AddValidation(options =>
            {
                options.UseLocalServer();
                options.UseAspNetCore();
            });
            services.TryAddEnumerable(ServiceDescriptor.Singleton<IAuthorizationHandler, ServiceTokenAuthorizationHandler>());
        }

        services.AddOptions<OpenIddictValidationOptions>().Configure<IOptionsMonitor<ServiceTokenRouteOptions>>((options, routes) =>
        {
            if (routes.Get(policy).Audience is { } audience)
                options.Audiences.Add(audience.AbsoluteUri);
        });
        services.AddOptions<AuthorizationOptions>().Configure<IOptionsMonitor<ServiceTokenRouteOptions>>((options, routes) =>
            options.AddPolicy(policy, builder =>
            {
                builder.AddAuthenticationSchemes(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme).RequireAuthenticatedUser();
                if (routes.Get(policy).Audience is not { } audience)
                {
                    builder.RequireAssertion(static _ => false);
                    return;
                }

                builder.AddRequirements(new ServiceTokenRequirement(scope, audience));
                extend?.Invoke(builder);
            }));
        return services;
    }

    private sealed class ValidationRegistered;
}

/// <summary>Answers a service route's refusal as one problem shape: the status, the detail and the code in <c>identityCode</c>.</summary>
public static class ServiceTokenProblem
{
    /// <summary>Builds the problem.</summary>
    /// <param name="status">The HTTP status.</param>
    /// <param name="detail">The detail text.</param>
    /// <param name="code">The code, one of the Abstractions code constants.</param>
    /// <param name="extensions">Further extensions, such as a <c>reason</c>.</param>
    public static IResult Of(int status, string detail, string? code, IDictionary<string, object?>? extensions = null)
    {
        var all = new Dictionary<string, object?>(extensions ?? new Dictionary<string, object?>(), StringComparer.Ordinal)
        {
            [IdentityErrorCodeConstants.ProblemCodeKey] = code,
        };
        return Results.Problem(detail: detail, statusCode: status, extensions: all);
    }
}
