using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WoD.Sdk.Beta.Be.Foundation.Options;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Core.PersonalData;

namespace WoD.Sdk.Beta.Be.Identity.AccountDeletion;

/// <summary>Registers the service account deletion slice.</summary>
public static class AccountDeletionIdentityBuilderExtensions
{
    /// <summary>
    /// Adds <see cref="ServiceAccountDeletionService"/> and its settings from <c>Identity:AccountDeletion</c>: the dedicated
    /// HTTPS audience (null maps no route) and, for each deletion client, the product clients it owns. Needs the sign-in log,
    /// the personal-data slice and OpenIddict's managers (the Server's stores).
    /// </summary>
    /// <param name="builder">The identity builder.</param>
    /// <param name="configuration">The configuration holding the section.</param>
    public static IdentityBuilder AddServiceAccountDeletion(this IdentityBuilder builder, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configuration);
        builder.Services.AddValidatedSettings<AccountDeletionSettings>(configuration, AccountDeletionSettings.SectionName,
            rules => rules.ValidateSetting(nameof(AccountDeletionSettings.Audience), "deletion-client", HasValidClients,
                "Account deletion requires a dedicated HTTPS audience and, for each deletion client, the product clients it owns."));
        builder.Services.AddKeyedScoped<UserPersonalDataService>(ServiceAccountDeletionService.PersonalDataKey);
        builder.Services.AddScoped<ServiceAccountDeletionService>();
        return builder;
    }

    private static bool HasValidClients(AccountDeletionSettings settings)
        => settings.Audience is null
            ? settings.Clients.Count == 0
            : ServiceAudienceRule.IsResourceUri(settings.Audience)
                && settings.Clients.Count > 0
                && settings.Clients.All(pair => !string.IsNullOrWhiteSpace(pair.Key)
                    && pair.Value is { ProductClientIds.Length: > 0 }
                    && pair.Value.ProductClientIds.All(id => !string.IsNullOrWhiteSpace(id)));
}
