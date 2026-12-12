using System.Text.Json;
using Identity.Api.Console.Models;
using WoD.Sdk.Beta.Be.Foundation.Errors;
using WoD.Sdk.Beta.Be.Foundation.Serialization;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Core.Organizations;
using WoD.Sdk.Beta.Be.Identity.Core.Roles;
using WoD.Sdk.Beta.Be.Mediator.Result;
using WoD.Sdk.Beta.Be.Web.Contracts;
using WoD.Sdk.Beta.Be.Web.ExceptionHandling.Factories;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Identity.Api.Console;

/// <summary>
/// Exposes the console's session at <c>/api/console</c>: who is signed in, which instance roles open its areas, and the
/// organizations they manage; and, for the instance's admins, organization creation. The console opens to a person holding an
/// instance role or owning or administering an organization; its instance-wide parts stay behind the instance role. Roles and
/// memberships are read from the store on every request, never from the cookie, so a grant or revoke counts from the next request.
/// </summary>
/// <remarks>
///   - <c>GET session</c>: <c>401</c> without a sign-in, <c>403</c> for a person who neither holds an instance role nor owns or
///     administers an organization
///   - <c>POST organizations</c> (policy <see cref="Identity.Api.Configurations.HostConfiguration.ConsoleAdminPolicy"/>): creates an
///     organization with the admin as its owner; a preset id keeps a product's existing key; refusals carry their code in
///     <c>identityCode</c>: <c>400</c> <c>OrganizationNameRequired</c> or <c>InvalidOrganizationSlug</c>, <c>409</c>
///     <c>DuplicateOrganizationSlug</c> or <c>DuplicateOrganizationId</c>; an empty, <c>null</c> or malformed JSON body answers a
///     <c>400</c> validation problem (<c>errors</c> names the field), a body that is not JSON <c>415</c>
/// </remarks>
internal static class ConsoleRoute
{
    internal static WebApplicationBuilder AddConsoleRoute(this WebApplicationBuilder builder)
    {
        builder.Services.AddScoped<ConsoleService>();
        return builder;
    }

    internal static WebApplication MapConsole(this WebApplication app)
    {
        var console = app.MapGroup("/api/console").RequireAuthorization();
        console.MapGet("session", SessionAsync);
        console.MapPost("organizations", CreateOrganizationAsync).RequireAuthorization(Identity.Api.Configurations.HostConfiguration.ConsoleAdminPolicy);
        return app;
    }

    private static async Task<IResult> SessionAsync(HttpContext http, IdentityCoreOptions core, ConsoleService console, CancellationToken cancellationToken)
    {
        var result = await console.GetSessionAsync(CallerId(http, core), cancellationToken);
        return result.Match<IResult>(success => Json(ApiResponse<ConsoleSessionDto>.Ok(success.Data)), failure => Answer(failure.Error));
    }

    private static async Task<IResult> CreateOrganizationAsync(HttpRequest request, IdentityCoreOptions core, ConsoleService console, CancellationToken cancellationToken)
    {
        // The body is read here, not bound as a parameter: a bound body the framework refuses throws, which this core pin answers 500.
        if (!request.HasJsonContentType())
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);

        CreateOrganizationApiRequest? body;
        try
        {
            body = await request.ReadFromJsonAsync<CreateOrganizationApiRequest>(cancellationToken);
        }
        catch (JsonException exception)
        {
            return BodyProblem(exception.Path ?? "$", "The request body is not valid JSON for this request.");
        }

        if (body is null)
            return BodyProblem(string.Empty, "A non-empty request body is required.");

        var result = await console.CreateOrganizationAsync(CallerId(request.HttpContext, core), body.Id, body.Name, body.Slug, cancellationToken);
        return result.Match<IResult>(
            success => Json(ApiResponse<ConsoleOrganizationDto>.Ok(success.Data), StatusCodes.Status201Created),
            failure => Answer(failure.Error));
    }

    private static Guid? CallerId(HttpContext http, IdentityCoreOptions core)
        => Guid.TryParse(http.User.FindFirst(core.Claims.UserIdClaimType)?.Value, out var id) ? id : null;

    private static IResult BodyProblem(string field, string message)
        => Results.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });

    private static IResult Answer(AppError error) => error.Type switch
    {
        AppErrorType.Unauthorized => Results.Unauthorized(),
        AppErrorType.Forbidden => Results.Forbid(),
        _ => throw error.ToException(),
    };

    private static IResult Json(object body, int status = StatusCodes.Status200OK)
        => Results.Json(body, JsonOptionsConstants.Default, statusCode: status);
}

/// <summary>Reads the console's session and creates its organizations from the store.</summary>
internal sealed class ConsoleService(UserAccountService accounts, InstanceRoleService instanceRoles, OrganizationService organizations)
{
    private const string DuplicateOrganizationId = "DuplicateOrganizationId";

    /// <summary>The signed-in person's instance roles now and the organizations they own or administer.</summary>
    public async Task<AppResult<ConsoleSessionDto>> GetSessionAsync(Guid? callerId, CancellationToken cancellationToken)
    {
        if (callerId is not { } id || await accounts.FindByIdAsync(id, cancellationToken) is not { } user)
            return AppResult<ConsoleSessionDto>.Fail(AppErrorFactory.Unauthorized());

        var roles = await instanceRoles.GetAsync(user, cancellationToken);
        IReadOnlyList<ConsoleOrganizationDto> managed = [.. (await organizations.ListForUserAsync(user, cancellationToken))
            .Where(membership => membership.Role is OrganizationRoleConstants.Owner or OrganizationRoleConstants.Admin)
            .OrderBy(membership => membership.JoinedAt)
            .Select(membership => ToDto(membership.OrganizationId, membership.Name, membership.Slug, membership.Role))];

        if (roles.Count == 0 && managed.Count == 0)
            return AppResult<ConsoleSessionDto>.Fail(AppErrorFactory.Forbidden());

        var name = new[] { user.DisplayName, user.PhoneNumber, user.UserName }
            .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? user.Id.ToString("D");
        return AppResult<ConsoleSessionDto>.Ok(new ConsoleSessionDto { UserId = user.Id.ToString("D"), Name = name.Trim(), Roles = roles, Organizations = managed });
    }

    /// <summary>Creates an organization with the signed-in admin as its owner.</summary>
    public async Task<AppResult<ConsoleOrganizationDto>> CreateOrganizationAsync(Guid? callerId, Guid? organizationId, string? name, string? slug, CancellationToken cancellationToken)
    {
        if (callerId is not { } userId || await accounts.FindByIdAsync(userId, cancellationToken) is not { } user)
            return AppResult<ConsoleOrganizationDto>.Fail(AppErrorFactory.Unauthorized());

        var id = organizationId ?? Guid.Empty;
        if (id != Guid.Empty && await organizations.FindByIdAsync(id, cancellationToken) is { } holder)
        {
            var conflict = Coded(AppErrorType.Conflict, $"Organization {id} already exists, with the handle '{holder.Slug}'.", DuplicateOrganizationId);
            return AppResult<ConsoleOrganizationDto>.Fail(conflict);
        }

        var organization = new IdentityOrganizationEntity { Id = id, Name = name ?? string.Empty, Slug = slug ?? string.Empty };
        var created = await organizations.CreateAsync(organization, user, cancellationToken);
        if (!created.IsSuccess)
        {
            var refusal = created.Errors[0];
            var type = refusal.Code == IdentityErrorCodeConstants.DuplicateOrganizationSlug ? AppErrorType.Conflict : AppErrorType.Validation;
            return AppResult<ConsoleOrganizationDto>.Fail(Coded(type, refusal.Description, refusal.Code));
        }

        var role = await organizations.GetRoleAsync(organization, user, cancellationToken) ?? OrganizationRoleConstants.Owner;
        return AppResult<ConsoleOrganizationDto>.Ok(ToDto(organization.Id, organization.Name, organization.Slug, role));
    }

    private static ConsoleOrganizationDto ToDto(Guid id, string name, string slug, string role)
        => new() { Id = id.ToString("D"), Name = name, Slug = slug, Role = role };

    private static AppError Coded(AppErrorType type, string message, string code)
    {
        var metadata = new Dictionary<string, object?>(StringComparer.Ordinal) { ["messageKey"] = code, [IdentityErrorCodeConstants.ProblemCodeKey] = code };
        metadata[AppErrorProblemDetailsFactory.ExtensionsMetadataKey] = new Dictionary<string, object?> { [IdentityErrorCodeConstants.ProblemCodeKey] = code };
        return AppError.Of(type, message, metadata);
    }
}
