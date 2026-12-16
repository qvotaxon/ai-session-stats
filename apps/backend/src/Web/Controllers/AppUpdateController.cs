using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using SessionInsights.Application.Common;

namespace SessionInsights.Web.Controllers;

[ApiController]
[Route("api/v1/app/update")]
[Produces("application/json")]
public sealed class AppUpdateController(IAppUpdates updates, IInstallLayout layout) : ControllerBase
{
    [HttpGet]
    public ActionResult<AppUpdateStateDto> Get()
    {
        Response.Headers.CacheControl = "no-store";
        return Ok(AppUpdateStateDto.From(updates.Current, layout.IsInstalled));
    }

    [HttpPost("check")]
    public async Task<ActionResult<AppUpdateCheckDto>> Check(CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        var result = await updates.CheckNowAsync(cancellationToken);
        return Ok(AppUpdateCheckDto.From(result, layout.IsInstalled));
    }
}
