using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using SessionInsights.Application.Common;

namespace SessionInsights.Web.Controllers;

[ApiController]
[Route("api/v1/app/update")]
[Produces("application/json")]
public sealed partial class AppUpdateController(IAppUpdates updates, IAppUpdateStarter starter, IInstallLayout layout) : ControllerBase
{
    public sealed record StartRequest(string? Tag);

    [GeneratedRegex(@"^v[0-9]{1,9}\.[0-9]{1,9}\.[0-9]{1,9}\z")]
    private static partial Regex StableTag();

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

    /// <summary>Starts the update to the available release. The tag is the only input and must be the available one.</summary>
    [HttpPost]
    public async Task<IActionResult> Start([FromBody] StartRequest request, CancellationToken cancellationToken)
    {
        if (request.Tag is not { } tag || !StableTag().IsMatch(tag))
        {
            throw new RequestValidationException("tag must be a stable release tag such as v1.2.3.");
        }

        await starter.StartAsync(tag, cancellationToken);
        return Accepted();
    }
}
