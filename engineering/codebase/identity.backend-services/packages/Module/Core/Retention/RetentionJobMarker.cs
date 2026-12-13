using Microsoft.Extensions.DependencyInjection;

namespace WoD.Sdk.Beta.Be.Identity.Core.Retention;

/// <summary>Marks that a periodic job of this name was registered, so a second registration call adds none (<c>AddPeriodicJob</c> refuses a duplicate name).</summary>
/// <param name="Name">The job's name.</param>
internal sealed record RetentionJobMarker(string Name)
{
    /// <summary>Marks the job; false when an earlier call already did, so the caller skips its registration.</summary>
    /// <param name="services">The service collection.</param>
    /// <param name="name">The job's name.</param>
    public static bool TryMark(IServiceCollection services, string name)
    {
        var marker = new RetentionJobMarker(name);
        if (services.Any(descriptor => descriptor.ServiceType == typeof(RetentionJobMarker) && Equals(descriptor.ImplementationInstance, marker)))
            return false;

        services.AddSingleton(marker);
        return true;
    }
}
