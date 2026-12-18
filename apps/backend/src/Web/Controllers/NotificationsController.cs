using System.Threading;
using System.Threading.Tasks;
using Mediator;
using Microsoft.AspNetCore.Mvc;
using SessionInsights.Application.Notifications;

namespace SessionInsights.Web.Controllers;

[ApiController]
[Route("api/v1/notifications")]
[Produces("application/json")]
public sealed class NotificationsController(IMediator mediator) : ControllerBase
{
    /// <summary>The pending incidents the tray polls for, with the global notifications switch. Read-only: nothing is acknowledged here.</summary>
    [HttpGet("pending")]
    public async Task<ActionResult<PendingNotificationsDto>> GetPending(CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        return Ok(await mediator.Send(new GetPendingNotificationsQuery(), cancellationToken));
    }
}
