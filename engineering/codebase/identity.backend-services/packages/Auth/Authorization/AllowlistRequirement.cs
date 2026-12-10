using Microsoft.AspNetCore.Authorization;

namespace WoD.Sdk.Beta.Be.Identity.Authorization;

/// <summary>Authorization requirement evaluated by <see cref="AllowlistAuthorizationHandler"/> against the configured allowlist.</summary>
public sealed class AllowlistRequirement : IAuthorizationRequirement;
