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

    /// <summary>The consent questions, their texts and what the own sessions need (#555). It writes nothing.</summary>
    [HttpGet("consent")]
    public async Task<ActionResult<ConsentViewDto>> GetConsent(CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new GetUsageHistoryConsentQuery(), cancellationToken));

    /// <summary>
    /// The answer to a consent question (#555), the one route here with a body: it names the question and the text the screen showed.
    /// Only a withdrawal deletes, and it answers with the counts.
    /// </summary>
    [HttpPut("consent")]
    public async Task<ActionResult<ConsentAnswerDto>> AnswerConsent([FromBody] AnswerConsentCommand command, CancellationToken cancellationToken) =>
        Ok(await mediator.Send(command, cancellationToken));

    /// <summary>The Clear: no body and no confirmation token, the confirmation is the screen's (#554, D11).</summary>
    [HttpDelete]
    public async Task<ActionResult<ResultDto>> Clear(CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new ClearUsageHistoryCommand(), cancellationToken));

    /// <summary>The user's copy of everything stored (#553): a JSON attachment, in every consent state and while a Clear is not finished (#554, D7).</summary>
    [HttpGet("export")]
    public async Task<IActionResult> Export(CancellationToken cancellationToken)
    {
        var file = await mediator.Send(new ExportUsageHistoryQuery(), cancellationToken);
        return File(file.Content, "application/json", file.FileName);
    }

    /// <summary>Starts a new project key while none exists: no body, the choice is the screen's (#554, D15).</summary>
    [HttpPost("project-key")]
    public async Task<ActionResult<ResultDto>> StartNewProjectKey(CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new StartNewProjectKeyCommand(), cancellationToken));
}
