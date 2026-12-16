using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using SessionInsights.Application.Common;

namespace SessionInsights.Web.Controllers;

/// <summary>
/// The two anonymous loopback endpoints the tray uses (ADR-0024). They sit outside /api, so the Host and Origin checks apply
/// and the API token does not. The GET has no side effects. The POST needs a custom header that no HTML form can set and that
/// a cross-site fetch cannot send without a preflight (there is no CORS), takes no body, and never causes a GitHub call
/// within the interval.
/// </summary>
[ApiController]
[Route("update-status")]
[Produces("application/json")]
public sealed class UpdateStatusController(IAppUpdates updates) : ControllerBase
{
    public const string ClientHeaderName = "X-Session-Insights-Client";
    public const string ClientHeaderValue = "tray";

    [HttpGet]
    public ActionResult<AppUpdatePublicDto> Get()
    {
        Response.Headers.CacheControl = "no-store";
        return Ok(AppUpdatePublicDto.From(updates.Current));
    }

    [HttpPost("check")]
    public async Task<ActionResult<AppUpdatePublicCheckDto>> Check(CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        if (Request.Headers[ClientHeaderName].ToString() != ClientHeaderValue)
        {
            throw new RequestValidationException($"The {ClientHeaderName} header is required.");
        }

        // No body is expected. A chunked body has no Content-Length, so it is refused too.
        if (Request.ContentLength is > 0 || (Request.ContentLength is null && Request.Headers.ContainsKey("Transfer-Encoding")))
        {
            throw new RequestValidationException("The request must have no body.");
        }

        return Ok(AppUpdatePublicCheckDto.From(await updates.CheckNowAsync(cancellationToken)));
    }
}
