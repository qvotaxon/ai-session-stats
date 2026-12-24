using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;
using SessionInsights.Application.Sessions;

namespace SessionInsights.Infrastructure.Terminals;

/// <summary>
/// Runs <c>claude --desktop --resume &lt;id&gt;</c> (ADR-0030). The CLI refuses <c>--desktop</c> when its output is redirected, so it
/// runs in a hidden console and only its exit code is known. The refusals checked by hand share one exit code; only a CLI that is
/// too old can be told apart, by asking for its version afterwards.
/// </summary>
internal sealed partial class ClaudeDesktopLauncher(
    IExecutableLocator locator,
    IProcessRunner processes,
    IOptions<SessionInsightsOptions> options,
    ILogger<ClaudeDesktopLauncher> logger) : IClaudeDesktopLauncher
{
    /// <summary>The first Claude Code versions with <c>--desktop</c>, per the Claude Code desktop documentation.</summary>
    public const string MinimumVersion = "2.1.285";
    public const string MinimumArm64Version = "2.1.334";

    public const string NotFound = "Claude Code was not found on this machine.";
    public const string NotOpened =
        "Claude Code did not open this session. It may still be open in a terminal or running in the background: close it there and try again. The desktop app must be installed, and Claude Code signed in with a Claude subscription.";
    public const string TimedOut =
        "Claude Code did not answer in time. It may be asking something that only a terminal can show, for example because the desktop app is not installed or Claude Code is not signed in with a Claude subscription. If the session did not open, use Continue in CLI and type /desktop there.";

    /// <summary>How long the hand-over may take. Only the tests change it.</summary>
    public TimeSpan OpenTimeout { get; init; } = TimeSpan.FromSeconds(20);

    public TimeSpan VersionTimeout { get; init; } = TimeSpan.FromSeconds(5);

    public Architecture Architecture { get; init; } = RuntimeInformation.OSArchitecture;

    public static string TooOld(string version, string minimum) =>
        $"Claude Code {version} cannot open sessions in the desktop app. Update it to {minimum} or later.";

    public async Task OpenAsync(string sessionId, string workingDirectory, CancellationToken cancellationToken)
    {
        var cli = locator.Locate(options.Value.ClaudeCliPath) ?? throw new UnprocessableException(NotFound);
        cli = Path.GetFullPath(cli);

        // Not linked to the request: leaving the page must not kill the CLI halfway through the hand-over.
        await Task.Run(() => RunAsync(cli, sessionId, workingDirectory), CancellationToken.None).WaitAsync(cancellationToken);
    }

    private async Task RunAsync(string cli, string sessionId, string workingDirectory)
    {
        int exitCode;
        try
        {
            using var timeout = new CancellationTokenSource(OpenTimeout);
            var spec = new ProcessSpec(cli, ["--desktop", "--resume", sessionId], workingDirectory, CaptureOutput: false);
            exitCode = (await processes.RunAsync(spec, timeout.Token)).ExitCode;
        }
        catch (OperationCanceledException)
        {
            logger.LogWarning("Opening a session in the Claude desktop app timed out");
            throw new UnprocessableException(TimedOut);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            // Never the text of the exception, which can hold a path.
            logger.LogWarning("Claude Code could not be started for the desktop app: {ErrorType}", ex.GetType().Name);
            throw new UnprocessableException(NotOpened);
        }

        if (exitCode == 0)
        {
            return;
        }

        logger.LogWarning("Claude Code did not open a session in the desktop app: exit code {ExitCode}", exitCode);
        var minimum = Architecture == Architecture.Arm64 ? MinimumArm64Version : MinimumVersion;
        var version = await VersionAsync(cli);
        throw new UnprocessableException(
            version is not null && SemanticVersionOrder.Instance.Compare(version, minimum) < 0 ? TooOld(version, minimum) : NotOpened);
    }

    private async Task<string?> VersionAsync(string cli)
    {
        try
        {
            using var timeout = new CancellationTokenSource(VersionTimeout);
            var result = await processes.RunAsync(new ProcessSpec(cli, ["--version"], Path.GetTempPath()), timeout.Token);
            var match = VersionPattern().Match(result.StdOut);
            return result.ExitCode == 0 && match.Success ? match.Value : null;
        }
        catch (Exception ex) when (ex is OperationCanceledException or Win32Exception or InvalidOperationException or IOException)
        {
            return null;
        }
    }

    [GeneratedRegex(@"^\d{1,6}\.\d{1,6}\.\d{1,6}\b", RegexOptions.CultureInvariant)]
    private static partial Regex VersionPattern();
}
