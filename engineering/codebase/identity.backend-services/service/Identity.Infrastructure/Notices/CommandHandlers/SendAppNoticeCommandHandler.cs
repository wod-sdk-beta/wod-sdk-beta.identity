using Identity.Application.Notices.Commands;
using WoD.Sdk.Beta.Be.Identity.Notices;
using WoD.Sdk.Beta.Be.Mediator.Cqrs;
using WoD.Sdk.Beta.Be.Mediator.Result;

namespace Identity.Infrastructure.Notices.CommandHandlers;

/// <inheritdoc />
public sealed class SendAppNoticeCommandHandler(AppNoticeService notices)
    : ICommandHandler<SendAppNoticeCommand, AppResult<AppNoticeDelivery>>
{
    /// <inheritdoc />
    public async ValueTask<AppResult<AppNoticeDelivery>> HandleAsync(SendAppNoticeCommand command, CancellationToken cancellationToken)
    {
        var result = await notices.SendAsync(command.ClientId, command.Notice, cancellationToken);

        return result.Match(value => AppResult<AppNoticeDelivery>.Ok(value), error => AppResult<AppNoticeDelivery>.Fail(error));
    }
}
