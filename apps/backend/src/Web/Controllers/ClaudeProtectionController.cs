using Microsoft.AspNetCore.Mvc;
using SessionInsights.Application.Common;

namespace SessionInsights.Web.Controllers;

/// <summary>
/// The opt-in deny rules for Claude Code's settings. POST and DELETE take no body, path or rule from the request: what is written
/// is decided by the server from its own install layout and the resolved settings file, so a caller can only switch the fixed set on or off.
/// </summary>
[ApiController]
[Route("api/v1/claude/protection")]
[Produces("application/json")]
public sealed class ClaudeProtectionController(IClaudeProtection protection) : ControllerBase
{
    [HttpGet]
    public ActionResult<ClaudeProtectionDto> Get() => Respond(protection.Get);

    [HttpPost]
    public ActionResult<ClaudeProtectionDto> Enable() => Respond(protection.Enable);

    [HttpDelete]
    public ActionResult<ClaudeProtectionDto> Disable() => Respond(protection.Disable);

    private ActionResult<ClaudeProtectionDto> Respond(System.Func<ClaudeProtectionDto> action)
    {
        Response.Headers.CacheControl = "no-store";
        return Ok(action());
    }
}
