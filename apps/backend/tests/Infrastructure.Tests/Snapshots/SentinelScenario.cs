using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Domain.Sessions;
using SessionInsights.Infrastructure.Consent;
using SessionInsights.Infrastructure.Sessions;
using SessionInsights.Infrastructure.Snapshots;
using SessionInsights.Infrastructure.Tests.Consent;
using static SessionInsights.Infrastructure.Tests.ClaudeTranscriptRows;

namespace SessionInsights.Infrastructure.Tests.Snapshots;

/// <summary>
/// The made-up strings that the never-stored scan looks for (ADR-0008, "Never stored"; #553). Each is unique, so a hit names its source.
/// Every one except the two name sentinels must be found nowhere in the stored files, the logs or the export; a name sentinel may be
/// found only under <c>snapshots/names/</c> and only while <c>agent-names</c> is given.
/// </summary>
internal static class Sentinels
{
    public const string Prompt = "SNTL-PROMPT-4f1c9a";
    public const string Response = "SNTL-RESPONSE-82b7d3";
    public const string ToolCommand = "SNTL-BASHCMD-1d6e55";
    public const string ToolFilePath = "SNTL-READPATH-9a03fc";
    public const string ToolOutput = "SNTL-TOOLOUT-3c8b71";
    public const string FileContent = "SNTL-FILEBODY-60e2a8";
    public const string Recap = "SNTL-RECAP-b5d914";
    public const string Project = "SNTL-PROJECT-27f6e0";
    public const string User = "SNTL-USER-c3a498";
    public const string ApiKey = "sk-sntl-APIKEY-d81f37e6";
    public const string NameSkill = "SNTL-SKILLNAME-5e7b02";
    public const string NameAgent = "SNTL-AGENTNAME-a94c68";

    /// <summary>The two strings that are names the user chose to share while <c>agent-names</c> is given.</summary>
    public static readonly string[] Names = [NameSkill, NameAgent];

    /// <summary>The strings that are never stored in any state.</summary>
    public static readonly string[] NeverStored = [Prompt, Response, ToolCommand, ToolFilePath, ToolOutput, FileContent, Recap, Project, User, ApiKey];

    public static readonly string[] All = [.. NeverStored, .. Names];
}

/// <summary>
/// The real consent layer, store, Claude reader and usage history pass on a mock file system, over transcripts that hold every sentinel
/// and under a data root and a Claude root whose paths hold the user sentinel. Every logger of the components is kept, so that the scan
/// reads what they wrote. The Copilot reader joins in step 9 of #553.
/// </summary>
internal sealed class SentinelScenario
{
    private readonly bool names;
    private readonly bool failingRead;

    public SentinelScenario(bool names, bool failingRead)
    {
        this.names = names;
        this.failingRead = failingRead;
        DataRoot = $@"C:\Users\{Sentinels.User}\AppData\si";
        ClaudeRoot = $@"C:\Users\{Sentinels.User}\.claude\projects";
        Fx = new ConsentFixture(root: DataRoot);
        var options = Options.Create(new SessionInsightsOptions { DataRoot = DataRoot, ClaudeRoot = ClaudeRoot });
        Reader = new ClaudeSessionReader(Fx.Fs, options, ClaudeLogger, Clock, new ContributionIdBuilder());
        Index.GetAllAsync(Arg.Any<CancellationToken>()).Returns(_ => new ValueTask<IReadOnlyList<Session>>([.. Listed]));
        Pass = new UsageHistoryPass(Startup, Fx.Gate, Fx.Snapshots, Fx.Store, Index, Excluded, [Reader], Fx.Fs, new HeldSessionTracker(), Clock, PassLogger);
        StartupService = new ConsentStartup(Fx.Service, Startup, StartupLogger);
        WriteTranscripts();
    }

    public string DataRoot { get; }

    public string ClaudeRoot { get; }

    public ConsentFixture Fx { get; }

    public SettableClock Clock { get; } = new(PassHarness.Start);

    public ClaudeSessionReader Reader { get; }

    public ISessionIndex Index { get; } = Substitute.For<ISessionIndex>();

    public FakeExcludedList Excluded { get; } = new();

    public ConsentStartupState Startup { get; } = new();

    public ConsentStartup StartupService { get; }

    public UsageHistoryPass Pass { get; }

    public ListLogger<UsageHistoryPass> PassLogger { get; } = new();

    public ListLogger<ClaudeSessionReader> ClaudeLogger { get; } = new();

    public ListLogger<ConsentStartup> StartupLogger { get; } = new();

    /// <summary>The session that reads; the second one is locked in the failing-read row.</summary>
    public string Id { get; } = TestSupport.NewId();

    public string LockedId { get; } = TestSupport.NewId();

    private List<Session> Listed =>
        [.. new[] { Id, LockedId }.Select(id => new Session { Id = id, Source = SessionSource.Claude, Cwd = ProjectPath, StartedAt = PassHarness.Start.AddDays(-1) })];

    public static string ProjectPath => $"C:/work/{Sentinels.Project}/app";

    public string MainPath(string id) => $@"{ClaudeRoot}\proj\{id}.jsonl";

    /// <summary>The logs of every component, as lists of entries, for the scan.</summary>
    public IReadOnlyList<IReadOnlyList<LogEntry>> Logs =>
        [PassLogger.Entries, ClaudeLogger.Entries, Fx.SnapshotsLogger.Entries, StartupLogger.Entries];

    /// <summary>The text of each transcript the fixture wrote (both hold the same rows; the locked one cannot be read back).</summary>
    public string TranscriptText { get; private set; } = string.Empty;

    /// <summary>What the real Claude reader parses of the readable session: the working folder that the pass hashes.</summary>
    public string? ParsedCwd()
    {
        var group = Reader.Discover().Single(g => g.SessionId == Id);
        return Reader.Parse(group, Clock.GetUtcNow())?.Cwd;
    }

    /// <summary>Starts the consent layer, gives the consents the row asks for and runs one pass.</summary>
    public async Task RunAsync()
    {
        await StartupService.StartAsync(CancellationToken.None);
        if (names)
        {
            await Fx.GiveBothAsync();
        }
        else
        {
            await Fx.GiveHistoryAsync();
        }

        await Pass.RunAsync(CancellationToken.None);
    }

    /// <summary>An unreadable consent record that the next consent change renames aside, so that the export holds an aside file.</summary>
    public async Task PlantAsideFileAsync()
    {
        Fx.WriteRoot("consents.json", "{\"schemaVersion\":1,\"kinds\":{\"usage-history\":{\"answers\":[ broken");
        (await Fx.Service.GiveAsync(ConsentKinds.UsageHistory, CancellationToken.None)).ShouldBeDone();
    }

    private static string Row(string type, string at, string message, string cwd = "") =>
        $$"""{"type":"{{type}}","timestamp":"{{at}}",{{cwd}}"message":{{message}}}""";

    private void WriteTranscripts()
    {
        var at = (int minute) => D(20, 10, minute, 12);
        var human = Row("user", at(0), $$"""{"role":"user","content":"{{Sentinels.Prompt}}"}""", $"\"cwd\":\"{ProjectPath}\",\"origin\":{{\"kind\":\"human\"}},");
        var tools = Tools(
            $$"""{"type":"text","text":"{{Sentinels.Response}}"}""",
            Use("t1", "Bash", $"\"command\":\"{Sentinels.ToolCommand}\""),
            Use("t2", "Read", $"\"file_path\":\"{Sentinels.ToolFilePath}\""),
            Use("t3", "Bash", $"\"command\":\"export KEY={Sentinels.ApiKey}\""),
            SkillUse("t4", Sentinels.NameSkill),
            AgentUse("t5", Sentinels.NameAgent));
        var results = Row(
            "user",
            at(2),
            $$"""{"content":[{"type":"tool_result","tool_use_id":"t1","content":"{{Sentinels.ToolOutput}}","is_error":false},{"type":"tool_result","tool_use_id":"t2","content":"{{Sentinels.FileContent}}","is_error":false}]}""");
        var recap = $$"""{"type":"system","subtype":"away_summary","content":"{{Sentinels.Recap}}","timestamp":"{{at(3)}}"}""";
        var text = string.Join('\n', human, Asst(at(1), "m1", tools: tools), results, recap) + "\n";
        var written = PassHarness.Start.AddDays(-2);
        TranscriptText = text;

        Fx.Fs.Directory.CreateDirectory(Fx.Fs.Path.GetDirectoryName(MainPath(Id))!);
        Fx.Rows.Mock!.AddFile(MainPath(Id), new MockFileData(text) { LastWriteTime = written });
        if (failingRead)
        {
            // The mock's own sharing violation: its message holds the full path of the transcript, and the path holds the user sentinel.
            Fx.Rows.Mock.AddFile(MainPath(LockedId), new MockFileData(text) { LastWriteTime = written, AllowedFileShare = FileShare.None });
        }
        else
        {
            Fx.Rows.Mock.AddFile(MainPath(LockedId), new MockFileData(text) { LastWriteTime = written });
        }
    }
}
