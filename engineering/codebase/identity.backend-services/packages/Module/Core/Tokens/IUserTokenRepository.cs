namespace WoD.Sdk.Beta.Be.Identity.Core.Tokens;

/// <summary>Defines stored user tokens: named values per user and provider (authenticator key, recovery codes, provider tokens).</summary>
public interface IUserTokenRepository
{
    /// <summary>The stored value, or null.</summary>
    /// <param name="userId">The user id.</param>
    /// <param name="provider">The provider the value belongs to.</param>
    /// <param name="name">The value's name.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<string?> GetAsync(Guid userId, string provider, string name, CancellationToken cancellationToken = default);

    /// <summary>Store or overwrite a value.</summary>
    /// <param name="userId">The user id.</param>
    /// <param name="provider">The provider the value belongs to.</param>
    /// <param name="name">The value's name.</param>
    /// <param name="value">The value.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task SetAsync(Guid userId, string provider, string name, string value, CancellationToken cancellationToken = default);

    /// <summary>Remove a value when present.</summary>
    /// <param name="userId">The user id.</param>
    /// <param name="provider">The provider the value belongs to.</param>
    /// <param name="name">The value's name.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task RemoveAsync(Guid userId, string provider, string name, CancellationToken cancellationToken = default);
}
