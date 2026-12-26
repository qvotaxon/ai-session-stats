using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;

namespace SessionInsights.Infrastructure.Updates;

/// <summary>
/// Starts the updater through <c>start-update.ps1</c> (ADR-0024). The tag is the only input from the request, and it must equal the
/// tag of the cached available release. The install path and the port come from the server. The script runs through the process
/// runner with an argument list, from the temporary folder, on a token the server owns with a time limit: leaving the page, or
/// any request cancellation, neither kills it between registering and starting the task nor leaves the gate set.
/// </summary>
internal sealed class AppUpdateStarter(
    IAppUpdates updates,
    IInstallLayout layout,
    IReportActivity reports,
    ISkillAnalysisActivity evolve,
    IUpdateStartGate gate,
    IProcessRunner processes,
    IOptions<SessionInsightsOptions> options,
    ILogger<AppUpdateStarter> logger) : IAppUpdateStarter
{
    public const string ScriptName = "start-update.ps1";

    /// <summary>How long the script may run. Only the tests change it.</summary>
    public TimeSpan ScriptTimeout { get; init; } = TimeSpan.FromSeconds(60);

    public async Task StartAsync(string tag, CancellationToken cancellationToken)
    {
        if (!layout.IsInstalled)
        {
            throw new ConflictException("This installation cannot update itself. Install a release build first.");
        }

        await CheckForNewerReleaseAsync(cancellationToken);

        var status = updates.Current;
        if (!status.Available || !string.Equals(status.LatestTag, tag, StringComparison.Ordinal))
        {
            throw new ConflictException("The available update changed. Check again.");
        }

        if (!gate.TryMarkStarting())
        {
            throw new ConflictException("An update is already starting.");
        }

        // The gate is set first, and a run start registers with it in one step, so a start is either seen here (in flight or
        // active) or refused by the gate: no run can begin unseen while the active ones are looked at.
        if (gate.HasStartsInFlight || reports.HasActiveRun || evolve.HasActiveAnalysis)
        {
            gate.Clear();
            throw new ConflictException("A report or Evolve run is still running. Update when it has finished.");
        }

        // Not linked to the request: the script is finished, and the gate settled, whether or not the caller waits.
        var started = await Task.Run(() => RunScriptAsync(tag), CancellationToken.None).WaitAsync(cancellationToken);
        if (!started)
        {
            throw new UnprocessableException("Could not start the update (Task Scheduler refused it). Nothing was changed.");
        }
    }

    // The live check keeps the 15-minute minimum of ADR-0024, so it can answer from the last check. A failed check does not
    // block the start: the updater asks GitHub itself and decides.
    private async Task CheckForNewerReleaseAsync(CancellationToken cancellationToken)
    {
        try
        {
            await updates.CheckNowAsync(cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("The check before the update failed: {ErrorType}", ex.GetType().Name);
        }
    }

    private async Task<bool> RunScriptAsync(string tag)
    {
        try
        {
            using var own = new CancellationTokenSource(ScriptTimeout);
            var script = Path.Combine(layout.AppPath, ScriptName);
            var spec = new ProcessSpec(
                Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
                [
                    "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass",
                    "-File", script,
                    "-ExpectedTag", tag,
                    "-InstallPath", layout.AppPath,
                    "-Port", options.Value.Port.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ],
                Path.GetTempPath());
            var result = await processes.RunAsync(spec, own.Token);
            if (result.ExitCode == 0)
            {
                return true;
            }

            logger.LogWarning("The update could not be started: the start script exited with {ExitCode}", result.ExitCode);
        }
        catch (Exception ex)
        {
            // A timeout or a failure to run the script at all; never the text of the exception, which can hold a path.
            logger.LogWarning("The update could not be started: {ErrorType}", ex.GetType().Name);
        }

        gate.Clear();
        return false;
    }
}
