using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using WoD.Sdk.Beta.Be.Foundation.Errors;
using WoD.Sdk.Beta.Be.Identity.Core.Endpoints;
using WoD.Sdk.Beta.Be.Identity.Core.SignIn;

namespace WoD.Sdk.Beta.Be.Identity.Core.PersonalData;

// The Auth package has a CurrentUser namespace, which an imported type would lose to.
using CurrentUser = WoD.Sdk.Beta.Be.Identity.Core.Endpoints.CurrentUser;

/// <summary>The personal-data routes of the account API: export and erasure.</summary>
internal static class PersonalDataEndpoints
{
    private static readonly JsonSerializerOptions ExportJson = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    /// <summary>Maps <c>manage/personal-data</c> and <c>manage/delete-account</c> onto <paramref name="endpoints"/>.</summary>
    /// <param name="endpoints">The route builder or group.</param>
    internal static void Map(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/manage/personal-data", ExportAsync).RequireAuthorization();
        endpoints.MapPost("/manage/delete-account", DeleteAsync).RequireAuthorization().LimitCredentials(endpoints);
    }

    private static async Task<IResult> ExportAsync(CurrentUser current, [FromServices] UserPersonalDataService personalData, CancellationToken cancellationToken)
    {
        var export = await personalData.ExportAsync(current.User, cancellationToken);
        var json = JsonSerializer.SerializeToUtf8Bytes(export, ExportJson);
        return Results.File(json, "application/json", "personal-data.json");
    }

    private static async Task<IResult> DeleteAsync(
        DeleteAccountApiRequest? request,
        CurrentUser current,
        [FromServices] ReauthenticationService reauthentication,
        [FromServices] UserPersonalDataService personalData,
        [FromServices] IAuthenticationSchemeProvider schemes,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        var user = current.User;
        if (user.PasswordHash is not null)
        {
            var proof = await reauthentication.CheckPasswordAsync(user, request?.Password, cancellationToken);
            if (proof == ReauthenticationStatus.LockedOut)
                throw ReauthenticationProofs.LockedOut().ToException();
            if (proof != ReauthenticationStatus.Succeeded)
                throw IdentityErrors.Of(AppErrorType.Forbidden, "Confirm with the account's password to delete it.", IdentityErrorCodeConstants.PasswordMismatch).ToException();
        }
        else if (!await reauthentication.IsFreshSessionAsync(user.Id, current.SessionId, cancellationToken))
        {
            // No password to ask for: a second-factor code, or a session signed in moments ago, stands in.
            if (!user.IsTwoFactorEnabled)
                throw ReauthenticationProofs.ReauthenticationRequired().ToException();

            await ReauthenticationProofs.RequireSecondFactorAsync(reauthentication, user, request?.Code, request?.RecoveryCode, cancellationToken);
        }

        await personalData.DeleteAsync(user, cancellationToken);
        if (await schemes.GetSchemeAsync(CookieAuthenticationDefaults.AuthenticationScheme) is not null)
            await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);

        return Results.NoContent();
    }
}
