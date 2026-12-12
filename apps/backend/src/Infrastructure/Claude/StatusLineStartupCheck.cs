using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SessionInsights.Application.Common;

namespace SessionInsights.Infrastructure.Claude;

/// <summary>Checks the status line integration once at startup and logs the status. The dashboard asks again on each visit; nothing is stored, and only the status value is logged, never the settings path or the command.</summary>
internal sealed class StatusLineStartupCheck(IClaudeStatusLineChecker checker, ILogger<StatusLineStartupCheck> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        var result = checker.Check();
        if (result.Status is StatusLineStatus.Ok or StatusLineStatus.NotInstalled)
        {
            logger.LogInformation("Status line check: {Status}", result.Status);
        }
        else
        {
            logger.LogWarning("Status line check: {Status}", result.Status);
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
