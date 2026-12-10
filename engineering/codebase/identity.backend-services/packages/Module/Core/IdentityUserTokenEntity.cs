using WoD.Sdk.Beta.Be.Data.Abstractions;

namespace WoD.Sdk.Beta.Be.Identity.Core;

/// <summary>A token held for a user against one provider (composite key user + provider + name).</summary>
public sealed class IdentityUserTokenEntity : IEntityWithCompositeKey
{
    /// <summary>The owning user.</summary>
    public Guid UserId { get; set; }

    /// <summary>Token provider (e.g. <c>Default</c>, <c>Authenticator</c>).</summary>
    public string Provider { get; set; } = string.Empty;

    /// <summary>Token name (e.g. <c>ResetPassword</c>).</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Token value.</summary>
    public string? Value { get; set; }
}
