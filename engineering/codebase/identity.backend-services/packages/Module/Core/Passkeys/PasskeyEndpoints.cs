using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using WoD.Sdk.Beta.Be.Foundation.Errors;
using WoD.Sdk.Beta.Be.Identity.Core.Endpoints;
using WoD.Sdk.Beta.Be.Identity.Core.SignIn;
using WoD.Sdk.Beta.Be.Identity.Core.SignIn.Completion;
using WoD.Sdk.Beta.Be.Web.Contracts;

namespace WoD.Sdk.Beta.Be.Identity.Core.Passkeys;

// The Auth package has a CurrentUser namespace, which an imported type would lose to.
using CurrentUser = WoD.Sdk.Beta.Be.Identity.Core.Endpoints.CurrentUser;

/// <summary>The passkey routes of the account API: sign-in, and the signed-in person's list, add and remove.</summary>
internal static class PasskeyEndpoints
{
    /// <summary>Maps <c>passkeys/sign-in/options</c>, <c>passkeys/sign-in</c> and <c>manage/passkeys</c> (list, options, add, remove) onto <paramref name="endpoints"/>.</summary>
    /// <param name="endpoints">The route builder or group.</param>
    internal static void Map(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/passkeys/sign-in/options", SignInOptions);
        endpoints.MapPost("/passkeys/sign-in", SignInAsync).LimitCredentials(endpoints);
        endpoints.MapGet("/manage/passkeys", ListAsync).RequireAuthorization();
        endpoints.MapPost("/manage/passkeys/options", CreationOptionsAsync).RequireAuthorization();
        endpoints.MapPost("/manage/passkeys", AddAsync).RequireAuthorization();
        endpoints.MapDelete("/manage/passkeys/{id:guid}", RemoveAsync).RequireAuthorization();
    }

    private static IResult SignInOptions([FromServices] UserPasskeyService passkeys)
        => Results.Ok(ApiResponse<PasskeyCeremonyDto>.Ok(CeremonyOf(passkeys.BeginSignIn())));

    private static async Task<IResult> SignInAsync(
        PasskeySignInApiRequest request,
        bool? useCookies,
        string? clientId,
        [FromServices] SignInCompletion completion,
        [FromServices] SignInService signIn,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        var mode = SignInCompletion.ModeOf(useCookies);
        completion.RequireMode(mode);
        var context = new SignInContext { ClientId = clientId };
        var result = await signIn.PasskeySignInAsync(request.State, request.Credential.GetRawText(), context, cancellationToken);
        var completed = await completion.CompleteAsync(
            http,
            new SignInCompletionRequest
            {
                Result = result,
                Mode = mode,
                IsPersistent = request.IsPersistent,
                Context = context,
                FailedError = IdentityErrors.Of(AppErrorType.Unauthorized, "The passkey could not be verified; try again.", IdentityErrorCodeConstants.InvalidPasskey),
            },
            cancellationToken);
        return completed.ToResult(http);
    }

    private static async Task<IResult> ListAsync(CurrentUser current, [FromServices] UserPasskeyService passkeys, CancellationToken cancellationToken)
    {
        var listed = await passkeys.ListAsync(current.User, cancellationToken);
        return Results.Ok(ApiResponse<IReadOnlyList<PasskeyDto>>.Ok([.. listed.Select(passkey => new PasskeyDto
        {
            Id = passkey.Id,
            Name = passkey.Name,
            CreatedAt = passkey.CreatedAt,
            LastUsedAt = passkey.LastUsedAt,
        })]));
    }

    private static async Task<IResult> CreationOptionsAsync(CurrentUser current, [FromServices] UserPasskeyService passkeys, CancellationToken cancellationToken)
        => Results.Ok(ApiResponse<PasskeyCeremonyDto>.Ok(CeremonyOf(await passkeys.BeginCreationAsync(current.User, cancellationToken))));

    private static async Task<IResult> AddAsync(PasskeyCreationApiRequest request, CurrentUser current, [FromServices] UserPasskeyService passkeys, CancellationToken cancellationToken)
    {
        var registered = await passkeys.CompleteCreationAsync(current.User, request.State, request.Credential.GetRawText(), request.Name, cancellationToken);
        if (!registered.IsSuccess)
            throw IdentityErrors.Validation(registered).ToException();

        return Results.NoContent();
    }

    private static async Task<IResult> RemoveAsync(Guid id, CurrentUser current, [FromServices] UserPasskeyService passkeys, CancellationToken cancellationToken)
        => await passkeys.RemoveAsync(current.User, id, cancellationToken)
            ? Results.NoContent()
            : throw AppErrorFactory.NotFound("The account has no such passkey.").ToException();

    private static PasskeyCeremonyDto CeremonyOf(PasskeyCeremonyModel ceremony)
        => new() { Options = JsonSerializer.Deserialize<JsonElement>(ceremony.OptionsJson), State = ceremony.State };
}
