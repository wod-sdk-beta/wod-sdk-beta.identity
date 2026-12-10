using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using WoD.Sdk.Beta.Be.Foundation.Options;

namespace WoD.Sdk.Beta.Be.Identity.Core.Tokens;

/// <summary>Opts stateless purpose tokens into an identity registration.</summary>
public static class TokenIdentityBuilderExtensions
{
    /// <summary>Register <see cref="UserTokenIssuer"/>; password reset and the email slice issue through it.</summary>
    /// <param name="builder">The identity builder.</param>
    /// <param name="configure">Sets the signing key and optional lifetimes.</param>
    public static IdentityBuilder AddUserTokens(this IdentityBuilder builder, Action<UserTokenOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);

        builder.Services.AddValidatedOptions(
            configure,
            options => options
                .Validate(o => SecretKeyEncoding.DecodedLength(o.SigningKey) >= 32, "UserTokenOptions.SigningKey must be base64 or base64url of at least 32 bytes.")
                .Validate(o => o.DefaultLifetime > TimeSpan.Zero, "UserTokenOptions.DefaultLifetime must be positive.")
                .Validate(o => o.Lifetimes.Values.All(lifetime => lifetime > TimeSpan.Zero), "UserTokenOptions.Lifetimes must be positive."));
        builder.Services.TryAddSingleton(TimeProvider.System);
        builder.Services.TryAddSingleton<UserTokenIssuer>();
        return builder;
    }
}
