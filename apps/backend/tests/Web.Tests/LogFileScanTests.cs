using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SessionInsights.Application.Common;
using SessionInsights.Infrastructure.Security;
using SessionInsights.Infrastructure.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Web.Tests;

/// <summary>Made-up strings that must never reach the app's log (ADR-0008 "Never stored", updated by ADR-0021 item 7; #668).</summary>
internal static class LogSentinels
{
    public const string Prompt = "SNTL-PROMPT-6d02b1";
    public const string Response = "SNTL-RESPONSE-f4a9c7";
    public const string ToolCommand = "SNTL-BASHCMD-31be08";
    public const string ToolFilePath = "SNTL-READPATH-c75d40";
    public const string ToolOutput = "SNTL-TOOLOUT-0e9a63";
    public const string FileContent = "SNTL-FILEBODY-b18f2c";
    public const string Recap = "SNTL-RECAP-97c4e5";
    public const string Project = "SNTL-PROJECT-52a1df";
    public const string User = "SNTL-USER-e83b16";
    public const string ApiKey = "sk-sntl-APIKEY-4a7c90d2";
    public const string Title = "SNTL-TITLE-28f6ab";
    public const string Summary = "SNTL-SUMMARY-d03e74";
    public const string Skill = "SNTL-SKILLNAME-7b41c9";
    public const string Agent = "SNTL-AGENTNAME-1c85fe";

    public static readonly string[] All =
        [Prompt, Response, ToolCommand, ToolFilePath, ToolOutput, FileContent, Recap, Project, User, ApiKey, Title, Summary, Skill, Agent];
}

/// <summary>
/// A Production host over made-up folders under one temp root, whose path holds the user sentinel, so that a logged path of the data or a
/// transcript folder is found. It is not an <see cref="IsolatedHostFactory"/>: that one lists the default data folder of the machine to
/// prove it stays untouched, and a check of the log has no reason to look at anything outside its own temp root. Nothing here replaces
/// the logging that <c>Program</c> configures, which is what the tests read.
/// </summary>
public sealed class LogScanHostFactory : WebApplicationFactory<Program>
{
    private readonly Dictionary<string, string?> previous = [];

    /// <param name="refusedClaudeRoot">
    /// Set the Claude folder to a relative path, which the start limit of issue #511 refuses, so that only the error host runs.
    /// </param>
    public LogScanHostFactory(bool refusedClaudeRoot = false)
    {
        Root = Path.Combine(Path.GetTempPath(), $"si-log-{LogSentinels.User}-{Guid.NewGuid():N}");
        DataRoot = Path.Combine(Root, "data");
        ClaudeRoot = Path.Combine(Root, "claude");
        CopilotRoot = Path.Combine(Root, "copilot");
        var staticRoot = Path.Combine(Root, "static");
        foreach (var folder in new[] { ClaudeRoot, CopilotRoot, staticRoot, Path.Combine(Root, "claude-config"), Path.Combine(Root, "copilot-home") })
        {
            Directory.CreateDirectory(folder);
        }

        File.WriteAllText(Path.Combine(staticRoot, "index.html"), "<html><head></head><body>spa</body></html>");

        // The composition root reads configuration eagerly, so every root is set before the host exists.
        Set("SessionInsights__DataRoot", DataRoot);
        Set("SessionInsights__ClaudeRoot", refusedClaudeRoot ? "relative-claude" : ClaudeRoot);
        Set("SessionInsights__CopilotRoot", CopilotRoot);
        Set("SessionInsights__ClaudeConfigDir", Path.Combine(Root, "claude-config"));
        Set("SessionInsights__CopilotHome", Path.Combine(Root, "copilot-home"));
        Set("SessionInsights__StaticFilesPath", staticRoot);
        Set("SessionInsights__Port", FreeLoopbackPort().ToString(CultureInfo.InvariantCulture));
    }

    public string Root { get; }

    public string DataRoot { get; }

    public string ClaudeRoot { get; }

    public string CopilotRoot { get; }

    /// <summary>
    /// The log files the app has written, by the naming its file sink uses (one per day), read while the sink still holds them open.
    /// </summary>
    public IReadOnlyDictionary<string, string> ReadLogFiles()
    {
        var files = new Dictionary<string, string>();
        foreach (var path in Directory.GetFiles(Path.Combine(DataRoot, "logs")))
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream);
            files[Path.GetFileName(path)] = reader.ReadToEnd();
        }

        return files;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder) => builder.UseEnvironment("Production");

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing)
        {
            return;
        }

        foreach (var (name, value) in previous)
        {
            Environment.SetEnvironmentVariable(name, value);
        }

        try
        {
            Directory.Delete(Root, true);
        }
        catch (IOException)
        {
            // Best effort: the temp folder is not important.
        }
    }

    private static int FreeLoopbackPort()
    {
        using var probe = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        probe.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)probe.LocalEndPoint!).Port;
    }

    private void Set(string name, string value)
    {
        previous.TryAdd(name, Environment.GetEnvironmentVariable(name));
        Environment.SetEnvironmentVariable(name, value);
    }
}

/// <summary>
/// The never-stored scan of the log file that the running app writes itself (#668): the configured sink and file naming, after a run that
/// reads session data, stores usage history and fails to read a locked transcript. It stands next to the scan of #553, which reads the
/// stored files, the captured loggers and the export, and replaces nothing of it. A failure names the sentinel and the log file, never a
/// line of the log.
/// </summary>
[Collection("IsolatedHost")]
public sealed class LogFileScanTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task LogFile_AfterARunOverSessionData_HoldsNothingThatIsNeverStored()
    {
        using var factory = new LogScanHostFactory();
        var session = Guid.NewGuid().ToString("D");
        var lockedClaude = Guid.NewGuid().ToString("D");
        var copilotSession = Guid.NewGuid().ToString("D");
        var lockedCopilot = Guid.NewGuid().ToString("D");
        var at = DateTimeOffset.UtcNow.AddDays(-2);
        using var claudeLock = new HeldFile(WriteClaude(factory, lockedClaude, at));
        using var copilotLock = new HeldFile(WriteCopilot(factory, lockedCopilot, at));
        WriteClaude(factory, session, at);
        WriteCopilot(factory, copilotSession, at);
        claudeLock.Hold();
        copilotLock.Hold();

        using var client = await factory.CreateReadyClientAsync(Ct);
        var writer = factory.Services.GetServices<IHostedService>().OfType<UsageHistoryWriter>().Single();
        await writer.FirstPassEnded.WaitAsync(Limit, Ct);
        client.DefaultRequestHeaders.Add("X-Session-Insights-Token", factory.Services.GetRequiredService<IApiTokenProvider>().Token);
        await ConsentPutWeb.ShouldBeOkAsync(await ConsentPutWeb.AnswerShownAsync(client, ConsentPutWeb.History, "give", Ct), Ct);
        await ConsentPutWeb.ShouldBeOkAsync(await ConsentPutWeb.AnswerShownAsync(client, ConsentPutWeb.Names, "give", Ct), Ct);
        foreach (var path in new[] { "/api/v1/sessions", "/api/v1/sessions/" + session, "/api/v1/sessions/" + copilotSession })
        {
            (await client.GetAsync(path, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK, path);
        }

        // The writer's next pass is a minute away, so this is the pass that stores what the consents allow.
        await factory.Services.GetRequiredService<UsageHistoryPass>().RunAsync(Ct);

        Directory.GetFiles(Path.Combine(factory.DataRoot, SnapshotFiles.FolderName), "*.jsonl", SearchOption.AllDirectories)
            .ShouldNotBeEmpty("the pass stored the sessions");
        var logs = factory.ReadLogFiles();
        logs.Keys.ShouldNotBeEmpty();
        logs.Keys.ShouldAllBe(name => Regex.IsMatch(name, @"^session-insights-\d{8}(_\d{3})?\.log$"));
        var all = string.Concat(logs.Values);

        // Without these the scan could pass over a log that never saw the session data.
        all.Contains("Session index refreshed", StringComparison.Ordinal).ShouldBeTrue("the sessions were indexed");
        all.Contains("Usage history pass:", StringComparison.Ordinal).ShouldBeTrue("a usage history pass was logged");
        all.Contains("Could not read Claude session " + lockedClaude, StringComparison.Ordinal).ShouldBeTrue("the locked Claude read was logged");
        all.Contains("Could not read Copilot session " + lockedCopilot, StringComparison.Ordinal).ShouldBeTrue("the locked Copilot read was logged");

        // The user sentinel is part of the temp root, so a logged path of it is a hit too, and a failure prints no real path.
        Hits(logs, LogSentinels.All).ShouldBeEmpty("a never-stored value is in the app's log file");
        AbsolutePathLines(logs).ShouldBeEmpty("an absolute file path is in the app's log file");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LogFileScan_FindsAValueTheAppWrites(bool inException)
    {
        using var factory = new LogScanHostFactory();
        using var client = await factory.CreateReadyClientAsync(Ct);
        var logger = factory.Services.GetRequiredService<ILogger<LogFileScanTests>>();

        if (inException)
        {
            logger.LogWarning(new IOException("Cannot read " + LogSentinels.ToolFilePath), "A read failed");
        }
        else
        {
            logger.LogWarning("A read failed for {Value}", LogSentinels.ToolFilePath);
        }

        var hit = Hits(factory.ReadLogFiles(), LogSentinels.All).ShouldHaveSingleItem();
        hit.ShouldStartWith(LogSentinels.ToolFilePath + " in session-insights-");
    }

    /// <summary>
    /// The lines that the console lifetime writes at start and stop, from a real start on a loopback socket (#668). The full host and the
    /// error host each configure their own logger. The content root is an absolute path, which on an installed app holds the profile name.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LogFile_HostStartAndStop_KeepsTheLifetimeLinesWithoutTheContentRoot(bool errorHost)
    {
        using var factory = new LogScanHostFactory(errorHost);
        factory.UseKestrel();
        factory.StartServer();
        var contentRoot = factory.Services.GetRequiredService<IHostEnvironment>().ContentRootPath.TrimEnd('\\', '/');
        var lifetime = factory.Services.GetRequiredService<IHostApplicationLifetime>();
        await WaitForLogAsync(factory, "Application started. Press Ctrl+C to shut down.");

        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = lifetime.ApplicationStopped.Register(stopped.SetResult);

        lifetime.StopApplication();
        await stopped.Task.WaitAsync(Limit, Ct);

        var logs = factory.ReadLogFiles();
        LinesWith(logs, "Application is shutting down").ShouldNotBeEmpty("the stop line is kept");
        LinesWith(logs, "Now listening on: http://127.0.0.1:").ShouldNotBeEmpty("the port line is kept");
        LinesWith(logs, "Application started. Press Ctrl+C to shut down.").ShouldNotBeEmpty("the start line is kept");
        LinesWith(logs, "Hosting environment: ").ShouldNotBeEmpty("the environment line is kept");
        LinesWith(logs, "Only the error screen is served.").Count.ShouldBe(errorHost ? 1 : 0, "the expected host ran");
        LinesWith(logs, "Content root path").ShouldBeEmpty("the content root is in the app's log file");
        Hits(logs, PathForms(contentRoot)).Count.ShouldBe(0, "the content root is in the app's log file");
        AbsolutePathLines(logs).ShouldBeEmpty("an absolute file path is in the app's log file");
        Hits(logs, LogSentinels.All).ShouldBeEmpty("a never-stored value is in the app's log file");
    }

    /// <summary>
    /// Under the Windows service manager the start is one event with the content root in it. A test cannot run as a service, so this
    /// writes that event, with the template of <c>WindowsServiceLifetime</c>, to the logger of each host.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LogFile_WindowsServiceStartedEvent_IsNotWritten(bool errorHost)
    {
        using var factory = new LogScanHostFactory(errorHost);
        factory.UseKestrel();
        factory.StartServer();
        var logger = factory.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Microsoft.Hosting.Lifetime");

        logger.LogInformation(
            "Application started. Hosting environment: {EnvName}; Content root path: {ContentRoot}",
            "Production",
            LogSentinels.ToolFilePath);
        logger.LogInformation("Control event after the service start event");

        var logs = await WaitForLogAsync(factory, "Control event after the service start event");
        Hits(logs, [LogSentinels.ToolFilePath]).ShouldBeEmpty("the content root is in the app's log file");
    }

    /// <summary>
    /// An access token file that the app cannot read or create stops the start (#807). The log names the file, the type of the error and
    /// what to do, never its path. Only the user sentinel is looked for: the stack trace of a startup error holds source file paths.
    /// </summary>
    [Theory]
    [InlineData("locked", nameof(IOException))]
    [InlineData("locked-without-marker", nameof(IOException))]
    [InlineData("read-only", nameof(UnauthorizedAccessException))]
    [InlineData("folder", nameof(UnauthorizedAccessException))]
    public async Task LogFile_TokenFileFault_AppDoesNotStartAndTheLogHoldsNoPath(string fault, string errorType)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows file locks and attributes only.");
        using var factory = new LogScanHostFactory();
        Directory.CreateDirectory(factory.DataRoot);
        var token = Path.Combine(factory.DataRoot, "token");
        using var held = new HeldFile(token);
        try
        {
            if (fault == "folder")
            {
                Directory.CreateDirectory(token);
            }
            else
            {
                File.WriteAllText(token, new string('a', 43));
            }

            if (fault == "locked")
            {
                File.WriteAllText(token + ".v2", string.Empty);
            }

            if (fault is "locked" or "locked-without-marker")
            {
                held.Hold();
            }
            else if (fault == "read-only")
            {
                File.SetAttributes(token, FileAttributes.ReadOnly);
            }

            factory.UseKestrel();
            var failure = Record.Exception(() => factory.StartServer());

            (failure is not null).ShouldBeTrue("the app must not start");
            var logs = await WaitForLogAsync(factory, "Hosting failed to start");
            Hits(logs, [LogSentinels.User]).ShouldBeEmpty("the path of the access token file is in the app's log file");
            LinesWith(logs, $"The access token file 'token' in the data folder could not be read or created ({errorType}, 0x")
                .ShouldNotBeEmpty("the log names the file and the type of the error");
            LinesWith(logs, "check that it is not read-only").ShouldNotBeEmpty("the log says what to do");
        }
        finally
        {
            // A read-only file cannot be deleted with the temp folder.
            if (fault == "read-only")
            {
                File.SetAttributes(token, FileAttributes.Normal);
            }
        }
    }

    /// <summary>
    /// A request that fails in the configuration-error host is handled by the same error middleware as in the full app (#807), so the
    /// log holds the type of the error and not the path of the file that failed.
    /// </summary>
    [Fact]
    public async Task LogFile_FailedRequestInTheErrorHost_IsLoggedWithoutThePath()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows file locks only.");
        using var factory = new LogScanHostFactory(refusedClaudeRoot: true);
        using var index = new HeldFile(Path.Combine(factory.Root, "static", "index.html"));
        index.Hold();
        factory.UseKestrel();
        factory.StartServer();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        var logs = await WaitForLogAsync(factory, nameof(IOException));
        LinesWith(logs, "Only the error screen is served.").ShouldNotBeEmpty("the error host ran");
        Hits(logs, [LogSentinels.User]).ShouldBeEmpty("the path of the failed file is in the app's log file");
        LinesWith(logs, "Unhandled exception while processing request (IOException at ")
            .ShouldNotBeEmpty("the error middleware logged the failed request");
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
    }

    /// <summary>The log files once they hold <paramref name="expected"/>; the lifetime writes its lines from callbacks of the host.</summary>
    private static async Task<IReadOnlyDictionary<string, string>> WaitForLogAsync(LogScanHostFactory factory, string expected)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(Limit);
        var logs = factory.ReadLogFiles();
        while (LinesWith(logs, expected).Count == 0)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(50), timeout.Token);
            logs = factory.ReadLogFiles();
        }

        return logs;
    }

    /// <summary>The log file and line number of each line that holds the text, without the line itself.</summary>
    private static List<string> LinesWith(IReadOnlyDictionary<string, string> logs, string text) =>
        [.. from log in logs
            from line in log.Value.Split('\n').Select((content, index) => (content, Number: index + 1))
            where line.content.Contains(text, StringComparison.Ordinal)
            select $"{log.Key} line {line.Number}"];

    private static List<string> Hits(IReadOnlyDictionary<string, string> logs, IEnumerable<string> sentinels) =>
        [.. from log in logs
            from sentinel in sentinels
            where log.Value.Contains(sentinel, StringComparison.OrdinalIgnoreCase)
            select $"{sentinel} in {log.Key}"];

    private static string[] PathForms(string path) => [path, path.Replace('\\', '/'), path.Replace("\\", "\\\\")];

    /// <summary>The log file and line number of each line that holds a drive path, without the line itself.</summary>
    private static List<string> AbsolutePathLines(IReadOnlyDictionary<string, string> logs) =>
        [.. from log in logs
            from line in log.Value.Split('\n').Select((text, index) => (text, Number: index + 1))
            where Regex.IsMatch(line.text, @"(?<![A-Za-z])[A-Za-z]:[\\/](?!/)")
            select $"{log.Key} line {line.Number}"];

    private static string WriteClaude(LogScanHostFactory factory, string id, DateTimeOffset at)
    {
        string At(int minute) => at.AddMinutes(minute).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
        var cwd = $"C:/work/{LogSentinels.Project}/app";
        var text = string.Join('\n',
            $$$"""{"type":"user","timestamp":"{{{At(0)}}}","cwd":"{{{cwd}}}","origin":{"kind":"human"},"message":{"role":"user","content":"{{{LogSentinels.Prompt}}}"}}""",
            $$$"""{"type":"assistant","timestamp":"{{{At(1)}}}","message":{"id":"m1","model":"claude-x","usage":{"input_tokens":5,"output_tokens":10,"cache_read_input_tokens":0},"content":[{"type":"text","text":"{{{LogSentinels.Response}}}"},{"type":"tool_use","id":"t1","name":"Bash","input":{"command":"{{{LogSentinels.ToolCommand}}} export KEY={{{LogSentinels.ApiKey}}}"}},{"type":"tool_use","id":"t2","name":"Read","input":{"file_path":"{{{LogSentinels.ToolFilePath}}}"}},{"type":"tool_use","id":"t3","name":"Skill","input":{"skill":"{{{LogSentinels.Skill}}}"}},{"type":"tool_use","id":"t4","name":"Agent","input":{"subagent_type":"{{{LogSentinels.Agent}}}"}}]}}""",
            $$$"""{"type":"user","timestamp":"{{{At(2)}}}","message":{"content":[{"type":"tool_result","tool_use_id":"t1","content":"{{{LogSentinels.ToolOutput}}}","is_error":false},{"type":"tool_result","tool_use_id":"t2","content":"{{{LogSentinels.FileContent}}}","is_error":false}]}}""",
            $$"""{"type":"system","subtype":"away_summary","content":"{{LogSentinels.Recap}}","timestamp":"{{At(3)}}"}""") + "\n";
        var folder = Path.Combine(factory.ClaudeRoot, "proj");
        Directory.CreateDirectory(folder);
        return Write(Path.Combine(folder, id + ".jsonl"), text, at);
    }

    private static string WriteCopilot(LogScanHostFactory factory, string id, DateTimeOffset at)
    {
        string Line(string type, int minute, string data) =>
            $$"""{"type":"{{type}}","timestamp":"{{at.AddMinutes(minute).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture)}}","data":{{data}}}""";
        var events = string.Join('\n',
            Line("session.start", 0, """{"copilotVersion":"1.0.117"}"""),
            Line("user.message", 1, $$"""{"content":"{{LogSentinels.Prompt}}"}"""),
            Line("assistant.turn_start", 2, "{}"),
            Line("assistant.message", 3, $$"""{"content":"{{LogSentinels.Response}}"}"""),
            Line("tool.execution_start", 4, $$$"""{"toolCallId":"t1","toolName":"view","arguments":{"path":"{{{LogSentinels.ToolFilePath}}}"}}"""),
            Line("tool.execution_complete", 5, $$$"""{"toolCallId":"t1","success":true,"result":{"content":"{{{LogSentinels.FileContent}}}"}}"""),
            Line("skill.invoked", 6, $$"""{"name":"{{LogSentinels.Skill}}"}"""),
            Line("subagent.started", 7, $$"""{"agentName":"{{LogSentinels.Agent}}"}"""),
            Line("session.compaction_complete", 8, $$"""{"summaryContent":"<overview>{{LogSentinels.Recap}}</overview>"}"""),
            Line("session.usage_record", 9, """{"usage":{"model":"m1","inputTokens":100,"outputTokens":10,"cacheReadTokens":0,"cacheWriteTokens":0,"cost":1}}""")) + "\n";
        var folder = Path.Combine(factory.CopilotRoot, id);
        Directory.CreateDirectory(folder);
        Write(
            Path.Combine(folder, "workspace.yaml"),
            $"cwd: \"C:/work/{LogSentinels.Project}/app\"\nname: \"{LogSentinels.Title}\"\nsummary: \"{LogSentinels.Summary}\"\n",
            at);
        return Write(Path.Combine(folder, "events.jsonl"), events, at);
    }

    private static string Write(string path, string text, DateTimeOffset at)
    {
        File.WriteAllText(path, text);
        File.SetLastWriteTimeUtc(path, at.UtcDateTime);
        return path;
    }

    /// <summary>A file that nobody else can open while it is held, so that the app's read of it fails as a real sharing violation does.</summary>
    private sealed class HeldFile(string path) : IDisposable
    {
        private FileStream? stream;

        public void Hold() => stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);

        public void Dispose() => stream?.Dispose();
    }
}
