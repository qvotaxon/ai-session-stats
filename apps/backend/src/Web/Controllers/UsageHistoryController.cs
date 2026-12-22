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

    /// <summary>The Clear: no body and no confirmation token, the confirmation is the screen's (#554, D11).</summary>
    [HttpDelete]
    public async Task<ActionResult<ResultDto>> Clear(CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new ClearUsageHistoryCommand(), cancellationToken));
}
