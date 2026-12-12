using System.Threading;
using System.Threading.Tasks;
using Mediator;
using Microsoft.AspNetCore.Mvc;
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
        => Ok(await mediator.Send(new ApplySettingsCommand(request.Terminal, request.NotificationsEnabled), cancellationToken));
}
