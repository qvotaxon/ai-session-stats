using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;

namespace SessionInsights.Infrastructure.Insights;

/// <summary>
/// Repairs at start what a crash left of a rename aside, and gives a renamed-aside database without a notice one. It opens no
/// database, and does nothing when there is no <c>insights</c> folder.
/// </summary>
internal sealed class InsightsDatabaseStartup(InsightsDatabase database) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        database.Repair();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
