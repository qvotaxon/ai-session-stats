using System.Threading;
using System.Threading.Tasks;
using Mediator;
using Microsoft.AspNetCore.Mvc;
using SessionInsights.Application.UsageHistory;

namespace SessionInsights.Web.Controllers;

[ApiController]
[Route("api/v1/usage-history")]
[Produces("application/json")]
public sealed class UsageHistoryController(IMediator mediator) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<UsageHistoryDto>> Get(CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new GetUsageHistoryQuery(), cancellationToken));
}
