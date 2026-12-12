using System.Reflection;
using Identity.Api.Status.Models;
using WoD.Sdk.Beta.Be.Foundation.Serialization;
using WoD.Sdk.Beta.Be.Web.Contracts;

namespace Identity.Api.Status;

/// <summary>Exposes service liveness at <c>GET /api/system/status</c>, anonymous: the service name, <c>ok</c> and the running version.</summary>
internal static class SystemStatusRoute
{
    private const string ServiceName = "identity";

    /// <summary>The informational version of the running build, with its commit; read once.</summary>
    private static readonly string Version = typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";

    internal static WebApplication MapSystemStatus(this WebApplication app)
    {
        app.MapGet("/api/system/status", () => Results.Json(
                ApiResponse<SystemStatusDto>.Ok(new SystemStatusDto { Service = ServiceName, Status = "ok", Version = Version }),
                JsonOptionsConstants.Default))
            .AllowAnonymous();
        return app;
    }
}
