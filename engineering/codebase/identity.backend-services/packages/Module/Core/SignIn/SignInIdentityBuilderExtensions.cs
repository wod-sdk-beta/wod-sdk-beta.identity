using Microsoft.Extensions.DependencyInjection.Extensions;
using WoD.Sdk.Beta.Be.Identity.Core.SignIn.Completion;

namespace WoD.Sdk.Beta.Be.Identity.Core.SignIn;

/// <summary>Opts sign-in orchestration into an identity registration.</summary>
public static class SignInIdentityBuilderExtensions
{
    /// <summary>
    /// Register <see cref="SignInService"/> and <see cref="SignInCompletion"/>. The service composes whichever of the password,
    /// lockout, token and two-factor slices are registered; preconditions come from <see cref="IdentityCoreOptions.SignIn"/>.
    /// </summary>
    /// <param name="builder">The identity builder.</param>
    public static IdentityBuilder AddSignIn(this IdentityBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.TryAddScoped<SignInService>();
        builder.Services.TryAddScoped<SignInCompletion>();
        return builder;
    }
}
