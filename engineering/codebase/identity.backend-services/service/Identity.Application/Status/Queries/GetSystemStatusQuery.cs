using Identity.Application.Status.Models;
using WoD.Sdk.Beta.Be.Mediator.Cqrs;
using WoD.Sdk.Beta.Be.Mediator.Result;

namespace Identity.Application.Status.Queries;

/// <summary>Reads the identity host's build status.</summary>
public sealed record GetSystemStatusQuery : IQuery<AppResult<IdentitySystemStatus>>;
