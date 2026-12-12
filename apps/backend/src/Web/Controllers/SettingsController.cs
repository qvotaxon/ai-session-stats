using System.Threading;
using System.Threading.Tasks;
using Mediator;
using Microsoft.AspNetCore.Mvc;
using SessionInsights.Application.Notifications;
using SessionInsights.Application.Terminals;

namespace SessionInsights.Web.Controllers;

/// <summary>Each field is applied only when it is present, so a request that sets one leaves the other as it is.</summary>
public sealed record UpdateSettingsRequest(string? Terminal, bool? NotificationsEnabled);

[ApiController]
[Route("api/v1/settings")]
[Produces("application/json")]
public sealed class SettingsController(IMediator mediator) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<SettingsDto>> Get(CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new GetSettingsQuery(), cancellationToken));

    [HttpPut]
    public async Task<ActionResult<SettingsDto>> Update([FromBody] UpdateSettingsRequest request, CancellationToken cancellationToken)
    {
        if (request.Terminal is null && request.NotificationsEnabled is null)
        {
            // Nothing to set: the terminal command with an empty value keeps the answer this endpoint always gave (a validation error).
            return Ok(await mediator.Send(new UpdateSettingsCommand(string.Empty), cancellationToken));
        }

        // The terminal goes first so an unsupported terminal is rejected before the switch changes.
        if (request.Terminal is not null)
        {
            await mediator.Send(new UpdateSettingsCommand(request.Terminal), cancellationToken);
        }

        if (request.NotificationsEnabled is { } enabled)
        {
            await mediator.Send(new UpdateNotificationSettingsCommand(enabled), cancellationToken);
        }

        return Ok(await mediator.Send(new GetSettingsQuery(), cancellationToken));
    }
}
