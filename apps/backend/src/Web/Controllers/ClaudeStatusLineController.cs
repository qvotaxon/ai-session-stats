using Microsoft.AspNetCore.Mvc;
using SessionInsights.Application.Common;

namespace SessionInsights.Web.Controllers;

[ApiController]
[Route("api/v1/claude/statusline")]
[Produces("application/json")]
public sealed class ClaudeStatusLineController(IClaudeStatusLineChecker checker) : ControllerBase
{
    [HttpGet]
    public ActionResult<ClaudeStatusLineCheckDto> Get()
    {
        Response.Headers.CacheControl = "no-store";
        return Ok(checker.Check());
    }
}
