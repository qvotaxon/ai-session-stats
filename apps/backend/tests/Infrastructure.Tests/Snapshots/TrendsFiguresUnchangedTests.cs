using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Application.Trends;
using SessionInsights.Domain.Reports;
using SessionInsights.Domain.Sessions;
using SessionInsights.Infrastructure.Consent;
using SessionInsights.Infrastructure.Sessions;
using SessionInsights.Infrastructure.Snapshots;
using SessionInsights.Infrastructure.Tests.Consent;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.ClaudeTranscriptRows;
using static SessionInsights.Infrastructure.Tests.TestSupport;

namespace SessionInsights.Infrastructure.Tests.Snapshots;

/// <summary>
/// The Trends figures of made-up transcripts, read by the real readers, stored by the real pass and store and summed by
/// <see cref="TrendRules"/> (#728). The stored history changes what it keeps; these literal values must not move, so this file
/// is not edited by that change. The page has no hook figures yet, so hook runs and failures are sums over the stored slices.
/// </summary>
public sealed class TrendsFiguresUnchangedTests
{
    private const string Contract = "msdc-harness-version: msdc-harness@0.34.1";

    // Weeks of 2026: W48 from 23 November, W49 from 30 November, W50 from 7 December, W51 from 14 December.
    private static readonly DateOnly Today = new(2026, 12, 20);
    private static readonly DateTimeOffset ClockStart = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    private readonly ConsentFixture _fx = new();
    private readonly SettableClock _clock = new(ClockStart);
    private readonly UsageHistoryPass _pass;

    private sealed record Week(
        string Label,
        int? Sessions,
        long? Input,
        long? Output,
        long? CacheRead,
        long? CacheWrite,
        long? Reasoning,
        string Models,
        long? ToolCalls,
        long? ToolFailures,
        long? Skills,
        int? SessionsWithSkills,
        long? Subagents,
        int? SessionsWithSubagents,
        int? HarnessSessions);

    public TrendsFiguresUnchangedTests()
    {
        var zone = new SwitchableZone();
        var builder = new ContributionIdBuilder();
        ISessionSourceReader[] readers =
        [
            new ClaudeSessionReader(_fx.Fs, Options(), NullLogger<ClaudeSessionReader>.Instance, zone, builder),
            new CopilotSessionReader(_fx.Fs, Options(), NullLogger<CopilotSessionReader>.Instance, zone, builder),
        ];
        var index = new SessionIndex(
            readers, Substitute.For<IExcludedSessions>(), Substitute.For<IReportActivity>(), Substitute.For<ISkillAnalysisActivity>(),
            Options(), _clock, NullLogger<SessionIndex>.Instance);
        var startup = new ConsentStartupState();
        startup.MarkFinished();
        _pass = new UsageHistoryPass(
            startup, _fx.Gate, _fx.Snapshots, _fx.Store, index, index, readers, _fx.Fs, new HeldSessionTracker(), _clock,
            NullLogger<UsageHistoryPass>.Instance);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private MockFileSystem Fs => _fx.Rows.Mock!;

    // ---- transcripts ------------------------------------------------------------------------------------------------

    private static string At12(int day, int hour = 10, int minute = 0) => D(day, hour, minute, month: 12);

    private static string At11(int day, int minute = 0) => D(day, 10, minute, month: 11);

    private void Put(string path, TimeSpan age, params string[] lines)
    {
        WriteLines(Fs, path, lines.SelectMany(l => l.Split('\n')));
        Fs.File.SetLastWriteTimeUtc(path, (_clock.GetUtcNow() - age).UtcDateTime);
    }

    private static string MainPath(string id) => $@"{ClaudeRoot}\proj\{id}.jsonl";

    private string Claude(params string[] lines)
    {
        var id = NewId();
        Put(MainPath(id), TimeSpan.FromHours(1), lines);
        return id;
    }

    private void Copilot(params string[] lines) =>
        Put(Path.Combine(CopilotRoot, NewId(), "events.jsonl"), TimeSpan.FromHours(1), lines);

    private static string Blocked(string timestamp) =>
        $$$"""{"type":"attachment","timestamp":"{{{timestamp}}}","attachment":{"type":"hook_blocking_error","hookEvent":"Stop","hookName":"Stop","durationMs":12}}""";

    private static string SessionStart(string timestamp, string? startTime = null) =>
        Json("session.start", timestamp, $$$"""{"copilotVersion":"1.0.117","startTime":"{{{startTime ?? timestamp}}}"}""");

    private static string User(string timestamp, string content = "hello") => Json("user.message", timestamp, $$"""{"content":"{{content}}"}""");

    private static string Shutdown(string timestamp, string data) => Json("session.shutdown", timestamp, data);

    private static string Usage(string timestamp, string? model, int input, int output)
    {
        var name = model is null ? "" : $"\"model\":\"{model}\",";
        return Json("session.usage_record", timestamp, $$$"""{"usage":{{{{name}}}"inputTokens":{{{input}}},"outputTokens":{{{output}}},"cacheReadTokens":0,"cacheWriteTokens":0}}""");
    }

    private static string CopilotHook(string timestamp, string id, bool success) =>
        Json("hook.start", timestamp, $$$"""{"hookInvocationId":"{{{id}}}","hookType":"preToolUse"}""") + "\n"
        + Json("hook.end", timestamp, $$$"""{"hookInvocationId":"{{{id}}}","hookType":"preToolUse","success":{{{(success ? "true" : "false")}}}}""");

    private static string Tool(string timestamp, string id) =>
        Json("tool.execution_start", timestamp, $$$"""{"toolCallId":"{{{id}}}","toolName":"view"}""") + "\n"
        + Json("tool.execution_complete", timestamp, $$$"""{"toolCallId":"{{{id}}}","success":true}""");

    private void ArrangeClaude()
    {
        // Only a blocking hook, in a week of its own.
        Claude(Blocked(At11(24)));

        // Only a user turn; only a denial; only hooks, one of them failed.
        Claude(Usr(At12(1)));
        Claude(Denial(At12(1)));
        Claude(Hook(At12(2)), Hook(At12(2, 11), exit: "1"));

        // A harness activation.
        Claude(Activation(At12(8), Contract), Asst(At12(8, 11), "h1", input: 10, output: 1));

        // A subagent transcript that no Agent call matches.
        var unmatched = Claude(Usr(At12(9)));
        Put($@"{ClaudeRoot}\proj\{unmatched}\subagents\agent-1.jsonl", TimeSpan.FromHours(1), Asst(At12(9, 11), "s1", "claude-y", input: 100, output: 5));

        // Two weeks: a failed tool call in the first, a skill and a subagent in the second.
        Claude(
            Asst(At12(4), "w1", input: 1000, output: 10, cacheRead: 7, thinking: 3, tools: Use("t1", "Bash")),
            Res(At12(4, 11), "t1", error: true),
            Asst(At12(7), "w2", input: 2000, output: 20, tools: Tools(SkillUse("t2", "skill-a"), AgentUse("t3", "reviewer"))),
            Res(At12(7, 11), "t2"),
            Res(At12(7, 11), "t3"));
    }

    private void ArrangeCopilot()
    {
        // Only a user message; only hooks, one of them failed; usage without a model.
        Copilot(User(At12(1)));
        Copilot(CopilotHook(At12(1), "h1", success: true), CopilotHook(At12(1, 11), "h2", success: false));
        Copilot(Usage(At12(2), null, 50, 5));

        // A shutdown with only model figures; a shutdown with only premium requests and usage units.
        Copilot(
            SessionStart(At12(8)),
            Shutdown(At12(8, 11), """{"modelMetrics":{"gpt-a":{"requests":{"count":2},"usage":{"inputTokens":200,"outputTokens":20}}}}"""));
        Copilot(SessionStart(At12(9)), Shutdown(At12(9, 11), """{"totalPremiumRequests":3,"totalNanoAiu":7}"""));

        // Started on Sunday, first event on Monday.
        Copilot(
            SessionStart(At12(14, 0, 5), startTime: At12(13, 23, 55)),
            User(At12(14)),
            Shutdown(At12(14, 11), """{"totalPremiumRequests":1}"""));

        // A harness skill.
        Copilot(Json("skill.invoked", At12(15), """{"name":"test","pluginName":"msdc-harness","pluginVersion":"0.34.1"}"""));

        // A report turn, which is left out.
        Copilot(
            User(At12(16)),
            Tool(At12(16, 10, 1), "a"),
            Usage(At12(16, 10, 2), "gpt-a", 100, 10),
            User(At12(16, 11), ReportConstants.Prompt),
            Tool(At12(16, 11, 1), "b"),
            Usage(At12(16, 11, 2), "gpt-a", 1000, 100));
    }

    // ---- figures ----------------------------------------------------------------------------------------------------

    private async Task<IReadOnlyList<ContributionRecord>> StoredAsync() => (await _fx.Snapshots.ReadAsync(Ct)).Rows;

    private static TrendSourceDto Source(IReadOnlyList<ContributionRecord> rows, string source) =>
        TrendRules.Build(rows, new TrendFilter(), [], Today).Sources.Single(s => s.Source == source);

    private static List<Week> Weeks(TrendSourceDto source) =>
    [
        .. source.Weeks.Select(w => new Week(
            w.Week, w.Sessions, w.InputTokens, w.OutputTokens, w.CacheReadTokens, w.CacheWriteTokens, w.ReasoningTokens,
            string.Join(';', w.Models.OrderBy(m => m.Model, StringComparer.Ordinal).Select(m => $"{m.Model ?? "-"}:{m.Tokens?.ToString() ?? "-"}:{m.Sessions}")),
            w.ToolCalls, w.ToolFailures, w.SkillInvocations, w.SessionsWithSkills, w.SubagentInvocations, w.SessionsWithSubagents,
            w.HarnessSessions)),
    ];

    private static List<ContributionRecord> Slices(IReadOnlyList<ContributionRecord> rows, string source, int month, int monday) =>
        [.. rows.Where(r => r.Source == source && !r.IsSessionTotal
            && r.Day >= new DateOnly(2026, month, monday) && r.Day < new DateOnly(2026, month, monday).AddDays(7))];

    /// <summary>The sum of the values that are there; null when there is none, as <see cref="TrendRules"/> sums.</summary>
    private static long? Sum(IEnumerable<long?> values) =>
        values.Aggregate((long?)null, (sum, value) => value is null ? sum : (sum ?? 0) + value);

    private static long? HookRuns(IReadOnlyList<ContributionRecord> rows, string source, int month, int monday) =>
        Sum(Slices(rows, source, month, monday).Select(r => r.Hooks));

    private static long? HookFailures(IReadOnlyList<ContributionRecord> rows, string source, int month, int monday) =>
        Sum(Slices(rows, source, month, monday).Select(r => r.HookFailures));

    [Fact]
    public async Task Trends_MadeUpTranscripts_KeepTheirFigures()
    {
        await _fx.GiveHistoryAsync();
        ArrangeClaude();
        ArrangeCopilot();

        // A session read while its transcript is still being written, then read again complete.
        var growing = NewId();
        string[] first =
        [
            Asst(At12(15), "i1", input: 300, output: 30, tools: Use("t9", "Bash")),
            Res(At12(15, 10, 1), "t9"),
        ];
        Put(MainPath(growing), TimeSpan.FromMinutes(1), first);
        await _pass.RunAsync(Ct);

        var incomplete = await StoredAsync();
        Weeks(Source(incomplete, "claude"))[^1].ShouldBe(
            new Week("2026-W51", 1, 300, 30, 0, 0, null, "claude-x:330:1", 1, 0, 0, 0, 0, 0, 0));
        HookRuns(incomplete, "claude", 12, 14).ShouldBeNull(); // no row without a model yet

        _clock.Advance(TimeSpan.FromHours(1));
        Put(MainPath(growing), TimeSpan.FromMinutes(30), [.. first, Asst(At12(15, 11), "i2", input: 400, output: 40), Hook(At12(15, 11, 1))]);
        await _pass.RunAsync(Ct);

        var rows = await StoredAsync();

        var claude = Source(rows, "claude");
        claude.HistoryFrom.ShouldBe(new DateOnly(2026, 11, 24));
        Weeks(claude).ShouldBe(
        [
            new Week("2026-W48", 1, null, null, null, null, null, "", 0, 0, 0, 0, 0, 0, 0),
            new Week("2026-W49", 4, 1000, 10, 7, 0, 3, "claude-x:1017:1", 1, 1, 0, 0, 0, 0, 0),
            new Week("2026-W50", 3, 2110, 26, 0, 0, null, "claude-x:2031:2;claude-y:105:1", 2, 0, 1, 1, 2, 2, 1),
            new Week("2026-W51", 1, 700, 70, 0, 0, null, "claude-x:770:1", 1, 0, 0, 0, 0, 0, 0),
        ]);

        // The week of the blocking hook: the session counts and has one hook run. Its failures are not asserted here: step 9 of
        // #728 counts a block apart from a failure and has its own tests for that.
        HookRuns(rows, "claude", 11, 23).ShouldBe(1);

        (HookRuns(rows, "claude", 11, 30), HookFailures(rows, "claude", 11, 30)).ShouldBe((2L, 1L));
        (HookRuns(rows, "claude", 12, 7), HookFailures(rows, "claude", 12, 7)).ShouldBe((0L, 0L));
        (HookRuns(rows, "claude", 12, 14), HookFailures(rows, "claude", 12, 14)).ShouldBe((1L, 0L));

        var copilot = Source(rows, "copilot");
        copilot.HistoryFrom.ShouldBe(new DateOnly(2026, 12, 1));
        Weeks(copilot).ShouldBe(
        [
            new Week("2026-W49", 3, 50, 5, 0, 0, 0, "-:55:1", 0, 0, 0, 0, 0, 0, 0),
            new Week("2026-W50", 3, null, null, null, null, null, "gpt-a:-:1", null, null, null, null, null, null, 0),
            new Week("2026-W51", 3, 100, 10, 0, 0, 0, "gpt-a:110:1", 1, 0, 1, 1, 0, 0, 1),
        ]);

        (HookRuns(rows, "copilot", 11, 30), HookFailures(rows, "copilot", 11, 30)).ShouldBe((2L, 1L));
        (HookRuns(rows, "copilot", 12, 7), HookFailures(rows, "copilot", 12, 7)).ShouldBe(((long?)null, (long?)null));
        (HookRuns(rows, "copilot", 12, 14), HookFailures(rows, "copilot", 12, 14)).ShouldBe((0L, 0L));
    }
}
