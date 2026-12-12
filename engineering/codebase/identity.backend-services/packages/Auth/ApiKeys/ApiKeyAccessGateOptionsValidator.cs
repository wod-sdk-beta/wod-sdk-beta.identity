using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using WoD.Sdk.Beta.Be.Foundation.Configuration;

namespace WoD.Sdk.Beta.Be.Identity.ApiKeys;

/// <summary>Refuses, outside a local run, a local pass without a key on a host that has not said no reverse proxy stands in front of it.</summary>
/// <remarks>A same-host proxy forwards remote callers from loopback, and a trusted proxy or network does not change that, so only <see cref="ApiKeyAccessGateOptions.NoReverseProxy"/> lifts the refusal.</remarks>
/// <param name="environment">The host environment.</param>
/// <param name="configuration">The host configuration, read with the environment for <c>DEPLOY_ENVIRONMENT</c>.</param>
internal sealed class ApiKeyAccessGateOptionsValidator(IHostEnvironment environment, IConfiguration configuration) : IValidateOptions<ApiKeyAccessGateOptions>
{
    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, ApiKeyAccessGateOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!options.IsLocalAllowedWithoutKey || options.NoReverseProxy || environment.IsLocalRun(configuration))
            return ValidateOptionsResult.Success;

        return ValidateOptionsResult.Fail(
            "ApiKeyAccessGateOptions.IsLocalAllowedWithoutKey is on outside a local run, where a same-host proxy forwards remote callers from " +
            "loopback and a trusted proxy or network does not change that: set ApiKeyAccessGateOptions.NoReverseProxy to true only when no " +
            "reverse proxy stands in front of this host; a host behind any proxy must send a key, so leave IsLocalAllowedWithoutKey off.");
    }
}
