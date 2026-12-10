using WoD.Sdk.Beta.Be.Identity.Notices;
using WoD.Sdk.Beta.Be.Mediator.Cqrs;
using WoD.Sdk.Beta.Be.Mediator.Result;

namespace Identity.Application.Notices.Commands;

/// <summary>Delivers a notice on behalf of the authenticated app.</summary>
public sealed record SendAppNoticeCommand(string ClientId, AppNotice Notice) : ICommand<AppResult<AppNoticeDelivery>>;
