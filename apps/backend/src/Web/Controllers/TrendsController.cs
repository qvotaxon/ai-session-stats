using System.Threading;
using System.Threading.Tasks;
using Mediator;
using Microsoft.AspNetCore.Mvc;
using SessionInsights.Application.Trends;

namespace SessionInsights.Web.Controllers;

[ApiController]
[Route("api/v1/trends")]
[Produces("application/json")]
public sealed class TrendsController(IMediator mediator) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<TrendsDto>> Get(
        [FromQuery] string? from,
        [FromQuery] string? to,
        [FromQuery] string? source,
        [FromQuery] string? project,
        CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new GetTrendsQuery(from, to, source, project), cancellationToken));

    [HttpGet("names")]
    public async Task<ActionResult<TrendNamesDto>> GetNames(
        [FromQuery] string? from,
        [FromQuery] string? to,
        [FromQuery] string? source,
        [FromQuery] string? project,
        CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new GetTrendNamesQuery(from, to, source, project), cancellationToken));
}
