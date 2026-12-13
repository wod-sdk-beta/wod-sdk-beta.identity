using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using WoD.Sdk.Beta.Be.Identity.Bff;
using Identity.Tests.E2E.Oidc;

namespace Identity.Tests.E2E.Bff;

/// <summary>
/// An Ocharo-shaped BFF in memory, signing in through the real instance of <see cref="OidcHost"/> with the
/// <c>Client</c> package: the session routes, a page, and API routes behind a session, a permission and the route's
/// organization. Its OpenID Connect back-channel reaches the instance in memory.
/// </summary>
public sealed class BffHost : IAsyncDisposable
{
    /// <summary>The BFF's host name.</summary>
    public const string HostName = "app.example.test";

    /// <summary>The BFF's origin.</summary>
    public const string Origin = "https://" + HostName;

    /// <summary>The permission the instance grants the test client's owners (its namespace included).</summary>
    public const string GrantedPermission = "e2e:deploy";

    private readonly WebApplication _app;

    private BffHost(WebApplication app) => _app = app;

    /// <summary>Gets the BFF's services.</summary>
    public IServiceProvider Services => _app.Services;

    /// <summary>A handler into the BFF.</summary>
    public HttpMessageHandler CreateHandler() => _app.GetTestServer().CreateHandler();

    /// <summary>Start a BFF against <paramref name="identity"/>.</summary>
    /// <param name="identity">The instance.</param>
    /// <param name="configure">Code configuration of the BFF, applied after its settings.</param>
    /// <param name="time">The BFF's clock; null keeps the system clock.</param>
    /// <param name="services">More of the BFF's services.</param>
    /// <param name="routes">More of the BFF's routes.</param>
    /// <param name="store">Registers the BFF's session store and key ring (<c>AddIdentityBffStore</c>) in place of the in-memory defaults.</param>
    /// <param name="prepare">Runs on the built BFF's services before it starts, such as applying the migration sets of its store.</param>
    public static async Task<BffHost> StartAsync(
        OidcHost identity,
        Action<IdentityBffOptions>? configure = null,
        TimeProvider? time = null,
        Action<IServiceCollection>? services = null,
        Action<WebApplication>? routes = null,
        Action<IServiceCollection>? store = null,
        Func<IServiceProvider, Task>? prepare = null)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Identity:Client:Authority"] = "https://localhost/",
            ["Identity:Client:ClientId"] = OidcHost.ClientId,
            ["Identity:Client:ClientSecret"] = OidcHost.ClientSecret,
        });
        if (time is not null)
            builder.Services.AddSingleton(time);
        if (store is null)
            builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        else
            store(builder.Services);
        builder.Services.AddProblemDetails();
        builder.Services.AddIdentityBff(configure);
        builder.Services.Configure<OpenIdConnectOptions>(
            BffAuthenticationSchemeConstants.OpenIdConnect,
            options => options.BackchannelHttpHandler = identity.Host.Server.CreateHandler());

        services?.Invoke(builder.Services);

        var app = builder.Build();
        if (prepare is not null)
            await prepare(app.Services);
        app.UseIdentityBff();
        app.MapIdentityBffEndpoints();
        routes?.Invoke(app);
        app.MapGet("/desk", () => "desk").RequireAuthorization();
        var api = app.MapGroup("/api");
        api.MapGet("/me", (ClaimsPrincipal user) => Results.Ok(new { sub = user.FindFirst("sub")?.Value })).RequireAuthorization();
        // The explicit return type keeps the lambda off the RequestDelegate overload, which would drop the result.
        api.MapGet("/token", async Task<IResult> (HttpContext http) => Results.Ok(new { accessToken = await http.GetTokenAsync("access_token") })).RequireAuthorization();
        api.MapPost("/desks", () => Results.Ok()).RequirePermission(GrantedPermission);
        api.MapPost("/admin", () => Results.Ok()).RequirePermission("e2e:admin");
        api.MapGet("/orgs/{organizationId:guid}/desks", () => Results.Ok()).RequireRouteOrganization();
        await app.StartAsync();
        return new BffHost(app);
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => _app.DisposeAsync();
}
