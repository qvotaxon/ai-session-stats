using System;
using System.Collections.Generic;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using SessionInsights.Application.Snapshots;
using SessionInsights.Domain.Reports;
using SessionInsights.Domain.Sessions;
using SessionInsights.Infrastructure.Sessions;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.TestSupport;

namespace SessionInsights.Infrastructure.Tests;

/// <summary>Rows of the snapshot store from a Claude Code session (#547). Every transcript here is made up.</summary>
public sealed class ClaudeContributionTests
{
    private static readonly ContributionIdBuilder s_ids = new();
    private static readonly ParseOptions s_all = new() { Contributions = true, Names = true };
    private static readonly string s_subKey = s_ids.FileKey("subagents/agent-1.jsonl");

    private readonly MockFileSystem _fs = new();
    private readonly string _id = NewId();

    private sealed class FixedZone(TimeZoneInfo zone) : TimeProvider
    {
        public override TimeZoneInfo LocalTimeZone => zone;
    }

    // ---- transcript lines -------------------------------------------------------------------------------------------

    private static string D(int day, int hour, int minute, int month = 1) => $"2026-{month:00}-{day:00}T{hour:00}:{minute:00}:00.000Z";

    private static string At(string? ts) => ts is null ? "" : $"\"timestamp\":\"{ts}\",";

    private static string Asst(string? ts, string id, string model = "claude-x", int input = 5, int output = 10, int cacheRead = 0, string tools = "", string extra = "", int? thinking = null) =>
        $$$"""{"type":"assistant",{{{At(ts)}}}{{{extra}}}"message":{"id":"{{{id}}}","model":"{{{model}}}","usage":{"input_tokens":{{{input}}},"output_tokens":{{{output}}},"cache_read_input_tokens":{{{cacheRead}}}{{{Details(thinking)}}}},"content":[{{{tools}}}]}}""";

    // A row's own Claude Code version field, written with single quotes to keep the literal short.
    private static string Ver(string version) => $"'version':'{version}',".Replace("'", ((char)34).ToString());

    private static string Details(int? thinking) => thinking is null ? "" : $",\"output_tokens_details\":{{\"thinking_tokens\":{thinking}}}";

    private static string Usr(string? ts, string text = "hello") =>
        $$$"""{"type":"user",{{{At(ts)}}}"origin":{"kind":"human"},"message":{"role":"user","content":"{{{text}}}"}}""";

    private static string Res(string? ts, string toolId, bool error = false) =>
        $$$"""{"type":"user",{{{At(ts)}}}"message":{"content":[{"type":"tool_result","tool_use_id":"{{{toolId}}}","is_error":{{{(error ? "true" : "false")}}}}]}}""";

    private static string Use(string toolId, string name, string input = "") =>
        $$$"""{"type":"tool_use","id":"{{{toolId}}}","name":"{{{name}}}"{{{(input.Length == 0 ? "" : $",\"input\":{{{input}}}")}}}}""";

    private static string SkillUse(string toolId, string? skill = null) => Use(toolId, "Skill", skill is null ? "" : $"\"skill\":\"{skill}\"");

    private static string AgentUse(string toolId, string type, string name = "Agent") => Use(toolId, name, $"\"subagent_type\":\"{type}\"");

    private static string Tools(params string[] uses) => string.Join(',', uses);

    private static string Hook(string? ts, string exit = "0") =>
        $$$"""{"type":"attachment",{{{At(ts)}}}"attachment":{"type":"hook_success","hookEvent":"Stop","hookName":"Stop","exitCode":"{{{exit}}}","durationMs":12}}""";

    private static string Denial(string? ts, string? uuid = null) =>
        $$$"""{"type":"user",{{{At(ts)}}}{{{(uuid is null ? "" : $"\"uuid\":\"{uuid}\",")}}}"isMeta":true,"permissionDecision":{"decision":"reject"},"message":{"content":"x"}}""";

    private const string Contract = "msdc-harness-version: msdc-harness@0.34.1";
    private const string OtherContract = "msdc-harness-version: msdc-harness@0.35.0";

    private static string Activation(string ts, string content = Contract) =>
        JsonSerializer.Serialize(new { type = "attachment", timestamp = ts, version = "2.1.302", attachment = new { type = "hook_additional_context", hookEvent = "SessionStart", hookName = "SessionStart:startup", content } });

    // ---- files ------------------------------------------------------------------------------------------------------

    private string MainPath => $@"{ClaudeRoot}\proj\{_id}.jsonl";

    private string SubPath(string name) => $@"{ClaudeRoot}\proj\{_id}\subagents\agent-{name}.jsonl";

    private void Put(string path, IEnumerable<string> lines)
    {
        WriteLines(_fs, path, lines);
        _fs.File.SetLastWriteTimeUtc(path, Now.AddHours(-1).UtcDateTime);
    }

    private void Main(params string[] lines) => Put(MainPath, lines);

    private void Sub(string name, params string[] lines) => Put(SubPath(name), lines);

    private ClaudeSessionReader Reader(TimeZoneInfo? zone = null) =>
        new(_fs, Options(), NullLogger<ClaudeSessionReader>.Instance, new FixedZone(zone ?? TimeZoneInfo.Utc), s_ids);

    private SessionFileGroup Group() => Reader().Discover().Single(g => g.SessionId == _id);

    private ParseResult Read(ParseOptions? options = null, TimeZoneInfo? zone = null, SessionFileGroup? group = null) =>
        Reader(zone).ParseWithContributions(group ?? Group(), Now, options ?? s_all).ShouldNotBeNull();

    private static IReadOnlyList<ContributionRecord> Rows(ParseResult result) => result.Contributions.ShouldNotBeNull();

    private static ContributionRecord Slice(ParseResult result, string fileKey, string? model) =>
        Rows(result).Single(c => c.FileKey == fileKey && c.Model == model);

    private static long Sum(ParseResult result, Func<ContributionRecord, long?> field) => Rows(result).Sum(c => field(c) ?? 0);

    private static string Main_ => ContributionId.MainFileKey;

    // ---- sums and separate slices -----------------------------------------------------------------------------------

    [Fact]
    public void Contributions_SumEqualsSessionTotals()
    {
        Main(
            Usr(Ts(0)),
            Asst(Ts(1), "m1", "claude-x", 5, 10, 7, Tools(Use("t1", "Bash"), SkillUse("t2", "s1"), AgentUse("t3", "reviewer"))),
            Res(Ts(2), "t1"), Res(Ts(3), "t2", error: true),
            Hook(Ts(4)), Hook(Ts(5), exit: "1"), Denial(Ts(6)), Usr(Ts(7), "again"),
            Asst(Ts(8), "m2", "claude-y", 3, 4, 1));
        Sub("1", Asst(Ts(9), "m3", "claude-x", 1, 2, 2));

        var result = Read();
        var s = result.Session;

        Sum(result, c => c.InputTokens).ShouldBe(s.Tokens.Input);
        Sum(result, c => c.OutputTokens).ShouldBe(s.Tokens.Output);
        Sum(result, c => c.CacheReadTokens).ShouldBe(s.Tokens.CacheRead);
        Sum(result, c => c.ToolCalls).ShouldBe(s.ToolCallsSucceeded + s.ToolCallsFailed);
        Sum(result, c => c.ToolFailures).ShouldBe(s.ToolCallsFailed);
        Sum(result, c => c.SkillInvocations).ShouldBe(s.Skills.Sum(x => x.Count));
        Sum(result, c => c.SubagentInvocations).ShouldBe(s.SubagentTotal);
        Sum(result, c => c.Hooks).ShouldBe(s.HookTotal);
        Sum(result, c => c.HookFailures).ShouldBe(s.HookFailed);
        Sum(result, c => c.PermissionDenials).ShouldBe(s.Guards.Where(g => g.Kind == GuardKind.PermissionDenial).Sum(g => g.Count));
        Sum(result, c => c.UserTurns).ShouldBe(s.UserTurns);
        Sum(result, c => c.AssistantTurns).ShouldBe(s.AssistantTurns);
        Sum(result, c => c.SubagentAssistantTurns).ShouldBe(s.SubagentAssistantTurns);
        s.ToolCallsFailed.ShouldBe(1);
        s.SubagentTotal.ShouldBe(1);
    }

    [Fact]
    public void Contributions_MainAndSubagentFile_SeparateSlices()
    {
        Main(Asst(Ts(1), "m1", output: 10));
        Sub("1", Asst(Ts(2), "m2", output: 2));

        var result = Read();

        Slice(result, Main_, "claude-x").OutputTokens.ShouldBe(10);
        Slice(result, s_subKey, "claude-x").OutputTokens.ShouldBe(2);
        Slice(result, s_subKey, "claude-x").ContributionId.ShouldNotBe(Slice(result, Main_, "claude-x").ContributionId);
    }

    [Fact]
    public void Contributions_StreamedRevisions_KeepWholeRowWithLargestTotal()
    {
        Main(Asst(Ts(1), "m1", input: 100, output: 5), Asst(Ts(2), "m1", input: 1, output: 50), Asst(Ts(3), "m1", input: 20, output: 20));

        var slice = Slice(Read(), Main_, "claude-x");

        slice.InputTokens.ShouldBe(100);
        slice.OutputTokens.ShouldBe(5);
        slice.AssistantTurns.ShouldBe(1);
    }

    [Fact]
    public void Contributions_SameMessageIdInTwoFilesOfOneSession_CountedOnce()
    {
        Main(Usr(Ts(0)), Asst(Ts(1), "m1"));
        Sub("1", Asst(Ts(2), "m1"));

        var result = Read();

        Sum(result, c => c.OutputTokens).ShouldBe(10);
        result.Session.Tokens.Output.ShouldBe(10);
        Rows(result).Where(c => c.Model is not null).ShouldHaveSingleItem().FileKey.ShouldBe(s_subKey);
        Slice(result, s_subKey, "claude-x").SubagentAssistantTurns.ShouldBe(1);
        Sum(result, c => c.AssistantTurns).ShouldBe(0);
    }

    [Fact]
    public void Contributions_FilesListedInAnotherOrder_SameSlicesAndSameLiveValues()
    {
        Main(Usr(Ts(0)), Asst(Ts(1), "m1"));
        Sub("1", Asst(Ts(2), "m1"));
        Sub("2", Asst(Ts(3), "m2", output: 4));
        var ordered = Group();
        var shuffled = new SessionFileGroup(_id, "", [SubPath("2"), ordered.Files[0], SubPath("1")]);

        var a = Read(group: ordered);
        var b = Read(group: shuffled);

        Rows(b).Select(c => (c.ContributionId, c.OutputTokens, c.AssistantTurns, c.SubagentAssistantTurns))
            .ShouldBe(Rows(a).Select(c => (c.ContributionId, c.OutputTokens, c.AssistantTurns, c.SubagentAssistantTurns)));
        b.Session.Tokens.ShouldBe(a.Session.Tokens);
        b.Session.SubagentAssistantTurns.ShouldBe(a.Session.SubagentAssistantTurns);
        b.Session.AssistantTurns.ShouldBe(a.Session.AssistantTurns);
        b.FilesRead.Select(f => f.FileKey).ShouldBe(a.FilesRead.Select(f => f.FileKey));
    }

    [Fact]
    public void Contributions_DenialRowInTwoFiles_CountedOnceOnFirstFile()
    {
        Main(Usr(Ts(0)), Asst(Ts(1), "m1"), Denial(Ts(2), "row-1"));
        Sub("1", Asst(Ts(3), "m2"), Denial(Ts(2), "row-1"), Denial(Ts(4), "row-2"));

        var result = Read();

        Slice(result, Main_, null).PermissionDenials.ShouldBe(1);
        Slice(result, s_subKey, null).PermissionDenials.ShouldBe(1, "only the row of the subagent file that the main file does not hold");
        Sum(result, c => c.PermissionDenials).ShouldBe(result.Session.Guards.Where(g => g.Kind == GuardKind.PermissionDenial).Sum(g => g.Count));
        result.Session.GuardTotal.ShouldBe(2);
    }

    [Fact]
    public void Contributions_UserTurnsHooksDenials_OnModellessSlice()
    {
        Main(Usr(Ts(0)), Asst(Ts(1), "m1"), Hook(Ts(2), exit: "1"), Denial(Ts(3)));

        var result = Read();
        var modelless = Slice(result, Main_, null);

        modelless.UserTurns.ShouldBe(1);
        modelless.Hooks.ShouldBe(1);
        modelless.HookFailures.ShouldBe(1);
        modelless.PermissionDenials.ShouldBe(1);
        var model = Slice(result, Main_, "claude-x");
        (model.UserTurns, model.Hooks, model.HookFailures, model.PermissionDenials).ShouldBe((null, null, null, null));
    }

    [Fact]
    public void Contributions_SubagentFileWithoutAgentCall_OnModellessMainSlice()
    {
        Main(Usr(Ts(0)), Asst(Ts(1), "m1"));
        Sub("1", Asst(Ts(5), "m2"));
        Sub("2", Asst(Ts(6), "m3"));

        var result = Read();
        var padded = Slice(result, Main_, null);

        padded.SubagentInvocations.ShouldBe(2);
        Sum(result, c => c.SubagentInvocations).ShouldBe(result.Session.SubagentTotal);
        result.Names.ShouldNotBeNull().Single(n => n.ContributionId == padded.ContributionId && n.Kind == NameKinds.Subagent).ShouldBe(new NameRecord(padded.ContributionId, NameKinds.Subagent, "unknown", 2));
    }

    [Fact]
    public void Contributions_FieldNotAvailable_IsNullNotZero()
    {
        Main(Usr(Ts(0)), Asst(Ts(1), "m1"), Hook(Ts(2)));

        var result = Read();
        var modelless = Slice(result, Main_, null);

        (modelless.InputTokens, modelless.OutputTokens, modelless.AssistantTurns, modelless.SubagentAssistantTurns).ShouldBe((null, null, null, null));
        Rows(result).ShouldAllBe(c => c.CostUsd == null && c.CostNanoAiu == null && c.CostPremiumRequests == null && c.CostLabel == "tokens-only");
        Slice(result, Main_, "claude-x").Hooks.ShouldBeNull();
        Slice(result, Main_, "claude-x").ReasoningTokens.ShouldBeNull();
        result.Session.Tokens.Reasoning.ShouldBe(0, "the live figure keeps reading an absent detail as 0");
    }

    [Theory]
    [InlineData(7)]
    [InlineData(0)]
    public void Contributions_ReasoningDetailPresent_IsStoredIncludingARealZero(int thinking)
    {
        Main(Usr(Ts(0)), Asst(Ts(1), "m1", thinking: thinking), Asst(Ts(2), "m2"));

        var slice = Slice(Read(), Main_, "claude-x");

        slice.ReasoningTokens.ShouldBe(thinking);
    }

    // ---- names ------------------------------------------------------------------------------------------------------

    [Fact]
    public void Names_PerSlice_SkillCountsSumToSkillInvocations()
    {
        Main(Usr(Ts(0)), Asst(Ts(1), "m1", tools: Tools(SkillUse("t1", "s1"), SkillUse("t2", "s1"), SkillUse("t3", "s2"), SkillUse("t4"))), Asst(Ts(2), "m2", "claude-y", tools: SkillUse("t5", "s2")));

        var result = Read();

        foreach (var slice in Rows(result).Where(c => c.SkillInvocations > 0))
        {
            result.Names!.Where(n => n.ContributionId == slice.ContributionId && n.Kind == NameKinds.Skill).Sum(n => n.Count).ShouldBe(slice.SkillInvocations!.Value);
        }

        result.Names!.Where(n => n.Kind == NameKinds.Skill).Sum(n => n.Count).ShouldBe(5);
        result.Names!.ShouldContain(n => n.Name == "unknown" && n.Kind == NameKinds.Skill && n.Count == 1);
        result.Names!.ShouldNotContain(n => n.Kind == NameKinds.Plugin || n.Kind == NameKinds.Agent);
    }

    [Fact]
    public void Names_PerSlice_SubagentCountsSumToSubagentInvocations()
    {
        Main(Usr(Ts(0)), Asst(Ts(1), "m1", tools: Tools(AgentUse("t1", "reviewer"), AgentUse("t2", "reviewer", "Task"), AgentUse("t3", "planner"), Use("t4", "Agent"))));
        Sub("1", Asst(Ts(2), "m2"));
        Sub("2", Asst(Ts(3), "m3"));
        Sub("3", Asst(Ts(4), "m4"));
        Sub("4", Asst(Ts(5), "m5"));

        var result = Read();

        foreach (var slice in Rows(result).Where(c => c.SubagentInvocations > 0))
        {
            result.Names!.Where(n => n.ContributionId == slice.ContributionId && n.Kind == NameKinds.Subagent).Sum(n => n.Count).ShouldBe(slice.SubagentInvocations!.Value);
        }

        Sum(result, c => c.SubagentInvocations).ShouldBe(4);
        result.Names!.ShouldContain(n => n.Name == "reviewer" && n.Count == 2);
        result.Names!.ShouldContain(n => n.Name == "unknown" && n.Count == 1);
    }

    [Fact]
    public void Contributions_NamesOff_NoNameInAnyRecord()
    {
        Main(Usr(Ts(0)), Asst(Ts(1), "m1", tools: Tools(SkillUse("t1", "made-up-skill-name"), AgentUse("t2", "made-up-agent-name"))));
        Sub("1", Asst(Ts(2), "m2"));

        var result = Read(new ParseOptions { Contributions = true });

        result.Names.ShouldBeNull();
        var text = JsonSerializer.Serialize(new object?[] { result.Contributions, result.FilesRead });
        text.ShouldNotContain("made-up-skill-name");
        text.ShouldNotContain("made-up-agent-name");
        Sum(result, c => c.SkillInvocations).ShouldBe(1);
    }

    // ---- CLI version -----------------------------------------------------------------------------------------------------

    [Fact]
    public void CliVersion_RowsAgree_IsSet_AndIsNotTheHarnessVersion()
    {
        Main(Usr(Ts(0)), Asst(Ts(1), "m1", extra: Ver("9.8.7")), Asst(Ts(2), "m2", extra: Ver("9.8.7")));

        var slice = Slice(Read(), Main_, "claude-x");

        slice.CliVersion.ShouldBe("9.8.7");
        slice.HarnessVersion.ShouldBeNull();
    }

    [Fact]
    public void CliVersion_RowsDisagree_IsNull()
    {
        Main(Usr(Ts(0)), Asst(Ts(1), "m1", extra: Ver("9.8.7")), Asst(Ts(2), "m2", extra: Ver("9.8.8")));

        Slice(Read(), Main_, "claude-x").CliVersion.ShouldBeNull();
    }

    [Fact]
    public void CliVersion_NoRowRecordsOne_IsNull()
    {
        Main(Usr(Ts(0)), Asst(Ts(1), "m1"));

        Rows(Read()).ShouldAllBe(c => c.CliVersion == null);
    }

    [Fact]
    public void CliVersion_RowWithoutVersionDoesNotCountAgainstTheOthers()
    {
        Main(Usr(Ts(0)), Asst(Ts(1), "m1", extra: Ver("9.8.7")), Asst(Ts(2), "m2"));

        Slice(Read(), Main_, "claude-x").CliVersion.ShouldBe("9.8.7");
    }

    // ---- harness ----------------------------------------------------------------------------------------------------

    [Fact]
    public void Harness_TwoVersionsInSlice_VersionNullEvidenceStrongest()
    {
        Main(Activation(Ts(1)), Usr(Ts(2)), Activation(Ts(5), OtherContract), Usr(Ts(6), "later"));

        var modelless = Slice(Read(), Main_, null);

        modelless.HarnessVersion.ShouldBeNull();
        modelless.HarnessEvidence.ShouldBe(HarnessEvidenceLevel.Activation);
    }

    [Fact]
    public void Harness_UnattributedEventInSlice_VersionNull()
    {
        Main(Activation(Ts(1)), Usr(Ts(2)), Asst(D(11, 9, 0), "m1"), Usr(D(11, 9, 1)), Usr(null, "no time"));

        var result = Read();

        // One event of the day has no time, so no version window holds it.
        var modelless = Rows(result).Single(c => c.Model is null && c.Day == new DateOnly(2026, 1, 11));
        modelless.HarnessVersion.ShouldBeNull();
        modelless.HarnessEvidence.ShouldBe(HarnessEvidenceLevel.Activation);
    }

    [Fact]
    public void Harness_AllEventsSameAttributedVersion_VersionSet()
    {
        Main(Activation(Ts(1)), Usr(Ts(2)), Asst(D(11, 9, 0), "m1"));

        var model = Slice(Read(), Main_, "claude-x");

        model.HarnessVersion.ShouldBe("0.34.1");
        model.HarnessEvidence.ShouldBe(HarnessEvidenceLevel.Activation);
    }

    [Fact]
    public void Harness_NoHarnessEvidence_NoneAndNullVersion()
    {
        Main(Usr(Ts(0)), Asst(Ts(1), "m1"));

        var model = Slice(Read(), Main_, "claude-x");

        model.HarnessEvidence.ShouldBe(HarnessEvidenceLevel.None);
        model.HarnessVersion.ShouldBeNull();
    }

    // ---- report turns, read kind, day -------------------------------------------------------------------------------

    [Fact]
    public void Contributions_ReportTurnsExcluded()
    {
        Main(Usr(Ts(0)), Asst(Ts(1), "m1"), Usr(Ts(2), ReportConstants.Prompt), Asst(Ts(3), "m2", tools: SkillUse("t1", "in-report")), Hook(Ts(4)), Usr(Ts(5), "next"));

        var result = Read();

        Sum(result, c => c.OutputTokens).ShouldBe(10);
        Sum(result, c => c.SkillInvocations).ShouldBe(0);
        Sum(result, c => c.Hooks).ShouldBe(0);
        Sum(result, c => c.UserTurns).ShouldBe(2);
        result.Names!.ShouldBeEmpty();
        Sum(result, c => c.OutputTokens).ShouldBe(result.Session.Tokens.Output);
    }

    [Fact]
    public void ReadKind_TornLastLine_Incomplete()
    {
        Main(Usr(Ts(0)), Asst(Ts(1), "m1"), """{"type":"assistant","timestamp":"2026-01""");
        Sub("1", Asst(Ts(2), "m2"));

        var result = Read();

        result.FilesRead.ShouldAllBe(f => f.ReadKind == ReadKind.Incomplete);
        Rows(result).ShouldAllBe(c => c.ReadKind == ReadKind.Incomplete);
    }

    [Fact]
    public void ReadKind_CompleteWhenNothingIsTornOrActive()
    {
        Main(Usr(Ts(0)), Asst(Ts(1), "m1"));

        var result = Read();

        result.FilesRead.ShouldAllBe(f => f.ReadKind == ReadKind.Complete);
        Rows(result).ShouldAllBe(c => c.ReadKind == ReadKind.Complete);
    }

    [Fact]
    public void ReadKind_OneFileActive_AllFilesIncomplete()
    {
        Main(Usr(Ts(0)), Asst(Ts(1), "m1"));
        Sub("1", Asst(Ts(2), "m2"));
        _fs.File.SetLastWriteTimeUtc(SubPath("1"), Now.AddMinutes(-1).UtcDateTime);

        var result = Read();

        result.FilesRead.Count.ShouldBe(2);
        result.FilesRead.ShouldAllBe(f => f.ReadKind == ReadKind.Incomplete);
        Rows(result).ShouldAllBe(c => c.ReadKind == ReadKind.Incomplete);
    }

    private static TimeZoneInfo Plus1 => TimeZoneInfo.CreateCustomTimeZone("test-plus-one", TimeSpan.FromHours(1), "test", "test");

    [Fact]
    public void Day_2330LocalDec31_IsDec31Month12()
    {
        Main(Usr(D(31, 22, 30, 12)), Asst(D(31, 22, 30, 12), "m1"));

        var row = Slice(Read(zone: Plus1), Main_, "claude-x");

        row.Day.ShouldBe(new DateOnly(2026, 12, 31));
    }

    [Fact]
    public void Day_0030LocalJan1_Is2330UtcDec31_IsJan1Month01()
    {
        Main(Usr(D(31, 23, 30, 12)), Asst(D(31, 23, 30, 12), "m1"));

        var row = Slice(Read(zone: Plus1), Main_, "claude-x");

        row.Day.ShouldBe(new DateOnly(2027, 1, 1));
    }

    [Fact]
    public void Day_MessageCrossingMidnight_UsesEarliestCountedRow()
    {
        Main(Asst(D(10, 23, 50), "m1", output: 5), Asst(D(11, 0, 10), "m1", output: 50));

        var row = Slice(Read(), Main_, "claude-x");

        row.Day.ShouldBe(new DateOnly(2026, 1, 10));
        row.OutputTokens.ShouldBe(50);
    }

    [Fact]
    public void Day_EarliestCountedRowInLaterFile_UsesIt()
    {
        Main(Asst(D(11, 10, 0), "m1"));
        Sub("1", Asst(D(10, 10, 0), "m1"));

        var row = Slice(Read(), s_subKey, "claude-x");

        row.Day.ShouldBe(new DateOnly(2026, 1, 10));
    }

    [Theory]
    [InlineData("<synthetic>", "")]
    [InlineData("claude-x", "\"isApiErrorMessage\":true,")]
    public void Day_SyntheticOrErrorRowEarlier_Ignored(string model, string extra)
    {
        Main(Asst(D(9, 10, 0), "m1", model, extra: extra), Asst(D(10, 10, 0), "m1"));

        var row = Slice(Read(), Main_, "claude-x");

        row.Day.ShouldBe(new DateOnly(2026, 1, 10));
    }

    [Fact]
    public void Day_RowWithoutTimeAtFileStart_TakesFirstTimestampedRowOfFile()
    {
        Main(Asst(null, "m1"), Usr(D(12, 10, 0)));

        Slice(Read(), Main_, "claude-x").Day.ShouldBe(new DateOnly(2026, 1, 12));
    }

    [Fact]
    public void Day_RowWithoutTimeTakesTheRowBeforeIt()
    {
        Main(Usr(D(10, 10, 0)), Usr(D(12, 10, 0), "b"), Asst(null, "m1"));

        Slice(Read(), Main_, "claude-x").Day.ShouldBe(new DateOnly(2026, 1, 12));
    }

    [Fact]
    public void Day_SubagentFileWithoutAnyTime_TakesTheFirstTimestampedRowOfMain()
    {
        Main(Usr(D(10, 10, 0)), Usr(D(12, 10, 0), "b"));
        Sub("1", Asst(null, "m1"));

        Slice(Read(), s_subKey, "claude-x").Day.ShouldBe(new DateOnly(2026, 1, 10));
    }

    [Fact]
    public void Day_NoTimestampedRow_NoContributions()
    {
        Main(Usr(null), Asst(null, "m1"));

        var result = Read();

        Rows(result).ShouldBeEmpty();
        result.Names.ShouldNotBeNull().ShouldBeEmpty();
        result.FilesRead.ShouldHaveSingleItem().FileKey.ShouldBe(Main_);
    }

    // ---- identity ---------------------------------------------------------------------------------------------------

    [Fact]
    public void FileKey_RelativeName_GoldenValue()
    {
        Main(Usr(Ts(0)));
        Put($@"{ClaudeRoot}\proj\{_id}\subagents\agent-1a2b.jsonl", [Asst(Ts(2), "m1")]);

        var result = Read();

        result.FilesRead.Select(f => f.FileKey).ShouldBe([Main_, "304d3464c3b4bd17eee6780917907ac7c63955c4bbb057e5bc7f928bebbefc86"]);
        Slice(result, "304d3464c3b4bd17eee6780917907ac7c63955c4bbb057e5bc7f928bebbefc86", "claude-x").ShouldNotBeNull();
    }

    [Fact]
    public void Discover_SessionInTwoProjectFolders_FolderCountTwo()
    {
        Main(Usr(Ts(0)), Asst(Ts(1), "m1"));
        Put($@"{ClaudeRoot}\other\{_id}.jsonl", [Usr(Ts(0)), Asst(Ts(1), "m1"), Asst(Ts(2), "m2")]);
        Put($@"{ClaudeRoot}\proj\{NewId()}.jsonl", [Usr(Ts(0))]);

        var groups = Reader().Discover();

        groups.Single(g => g.SessionId == _id).FolderCount.ShouldBe(2);
        groups.Where(g => g.SessionId != _id).ShouldAllBe(g => g.FolderCount == 1);
    }

    [Fact]
    public void Contributions_SliceRows_CarryNoSessionTotalKindNorRequests()
    {
        Main(Usr(Ts(0)), Asst(Ts(1), "m1"), Hook(Ts(2)));

        var rows = Rows(Read());

        rows.ShouldAllBe(c => c.SessionTotalKind == null && !c.IsSessionTotal && c.Requests == null);
        rows.ShouldAllBe(c => c.ContributionId == s_ids.ForSlice("claude", _id, c.FileKey!, c.Day, c.Model));
    }

    [Fact]
    public void Contributions_NoPromptToolInputOrPathInAnyField()
    {
        Main(
            Usr(Ts(0), "secret-prompt-text"),
            Asst(Ts(1), "m1", tools: Tools(Use("t1", "Bash", "\"command\":\"cat /secret/file-name\""), SkillUse("t2", "made-up-skill"))),
            Res(Ts(2), "t1"));
        Sub("1", Asst(Ts(3), "m2"));

        var result = Read();
        var text = JsonSerializer.Serialize(new object?[] { result.Contributions, result.Names, result.FilesRead });

        foreach (var forbidden in new[] { "secret-prompt-text", "cat /secret", "file-name", "agent-1", "subagents", "demo", ClaudeRoot.Replace("\\", "\\\\") })
        {
            text.ShouldNotContain(forbidden);
        }
    }

    [Fact]
    public void Contributions_ResumedSessionCopiedRows_CountedUnderNewSession()
    {
        var copy = NewId();
        var lines = new[] { Usr(Ts(0)), Asst(Ts(1), "m1") };
        Main(lines);
        Put($@"{ClaudeRoot}\proj\{copy}.jsonl", lines);

        var original = Read();
        var resumed = Read(group: Reader().Discover().Single(g => g.SessionId == copy));

        // The known limit (ADR-0008, amendment of #562): nothing is de-duplicated across session ids.
        Sum(original, c => c.OutputTokens).ShouldBe(10);
        Sum(resumed, c => c.OutputTokens).ShouldBe(10);
        Rows(resumed).Select(c => c.ContributionId).ShouldNotBe(Rows(original).Select(c => c.ContributionId));
    }

    // ---- one message, call or invocation in two files ---------------------------------------------------------------

    [Fact]
    public void Contributions_IdInMainAndSubagentEqualTokens_PerFieldSumsMatchSession()
    {
        Main(Usr(Ts(0)), Asst(Ts(1), "m1", input: 5, output: 10, cacheRead: 3));
        Sub("1", Asst(Ts(2), "m1", input: 5, output: 10, cacheRead: 3));

        var result = Read();

        Sum(result, c => c.InputTokens).ShouldBe(result.Session.Tokens.Input);
        Sum(result, c => c.OutputTokens).ShouldBe(result.Session.Tokens.Output);
        Sum(result, c => c.CacheReadTokens).ShouldBe(result.Session.Tokens.CacheRead);
        Sum(result, c => c.CacheReadTokens).ShouldBe(3);
    }

    [Fact]
    public void Contributions_IdInMainAndSubagentMainLarger_OnMainSliceAsMainTurn()
    {
        Main(Usr(Ts(0)), Asst(Ts(1), "m1", output: 50));
        Sub("1", Asst(Ts(2), "m1", output: 10));

        var result = Read();

        Slice(result, Main_, "claude-x").OutputTokens.ShouldBe(50);
        Slice(result, Main_, "claude-x").AssistantTurns.ShouldBe(1);
        Rows(result).Where(c => c.FileKey == s_subKey && c.Model is not null).ShouldBeEmpty();
        result.Session.SubagentAssistantTurns.ShouldBe(0);
    }

    [Fact]
    public void Contributions_ToolResultInTwoFiles_CountedOnceOnFirstResultFileAndDay()
    {
        Main(Asst(D(10, 10, 0), "m1", tools: Use("t1", "Bash")), Res(D(10, 10, 1), "t1"));
        Sub("1", Res(D(11, 10, 0), "t1", error: true), Asst(D(11, 10, 1), "m2"));

        var result = Read();

        Sum(result, c => c.ToolCalls).ShouldBe(1);
        Sum(result, c => c.ToolFailures).ShouldBe(0);
        var counted = Rows(result).Single(c => c.ToolCalls > 0);
        (counted.FileKey, counted.Day, counted.Model).ShouldBe((Main_, new DateOnly(2026, 1, 10), "claude-x"));
    }

    [Fact]
    public void Contributions_ToolUseInTwoFiles_InvocationAndNameOnFirstUseFile()
    {
        Main(Asst(Ts(1), "m1", tools: SkillUse("t1", "s1")));
        Sub("1", Asst(Ts(2), "m2", tools: SkillUse("t1", "s1")));

        var result = Read();

        Sum(result, c => c.SkillInvocations).ShouldBe(1);
        var counted = Rows(result).Single(c => c.SkillInvocations > 0);
        counted.FileKey.ShouldBe(Main_);
        result.Names!.Single(n => n.Kind == NameKinds.Skill).ShouldBe(new NameRecord(counted.ContributionId, NameKinds.Skill, "s1", 1));
    }

    [Fact]
    public void Contributions_ResultBeforeItsUseInReadOrder_ModellessUnknown()
    {
        Main(Usr(Ts(0)), Res(Ts(1), "t1"));
        Sub("1", Asst(Ts(2), "m1", tools: Use("t1", "Bash")));

        var result = Read();

        Slice(result, Main_, null).ToolCalls.ShouldBe(1);
        Sum(result, c => c.ToolCalls).ShouldBe(result.Session.ToolCallsSucceeded + result.Session.ToolCallsFailed);
        Rows(result).Where(c => c.Model is not null).ShouldAllBe(c => c.ToolCalls == 0);
    }

    [Fact]
    public void Contributions_PaddedSubagents_ByCountOnMainFirstDay()
    {
        Main(Usr(D(10, 10, 0)), Asst(D(10, 10, 1), "m1"));
        Sub("1", Asst(D(12, 10, 0), "m2"));
        Sub("2", Asst(D(12, 10, 1), "m3"));

        var padded = Slice(Read(), Main_, null);

        padded.SubagentInvocations.ShouldBe(2);
        padded.Day.ShouldBe(new DateOnly(2026, 1, 10));
    }

    [Fact]
    public void Contributions_PaddedSubagents_MainRecordsNoTime_OnSessionFirstDay()
    {
        Main(Usr(null));
        Sub("1", Asst(D(12, 10, 0), "m2"), Asst(D(11, 10, 0), "m3"));

        var padded = Slice(Read(), Main_, null);

        padded.SubagentInvocations.ShouldBe(1);
        padded.Day.ShouldBe(new DateOnly(2026, 1, 11));
    }

    [Fact]
    public void Contributions_FilesReadListsFileWithNoSlice()
    {
        Main(Usr(Ts(0)), Asst(Ts(1), "m1"));
        Sub("1", """{"type":"ai-title","aiTitle":"title only"}""");

        var result = Read();

        result.FilesRead.Select(f => f.FileKey).ShouldBe([Main_, s_subKey]);
        Rows(result).Where(c => c.FileKey == s_subKey).ShouldBeEmpty();
    }

    // ---- after a Clear ----------------------------------------------------------------------------------------------

    private static ParseOptions After(string watermark) => new() { Contributions = true, Names = true, NotBefore = DateTimeOffset.Parse(watermark, System.Globalization.CultureInfo.InvariantCulture) };

    [Fact]
    public void NotBefore_MessageRevisionsStraddlingWatermark_ExcludedByEarliestRow()
    {
        Main(Asst(Ts(1), "m1", output: 5), Asst(Ts(5), "m1", output: 50));

        var result = Read(After(Ts(3)));

        Sum(result, c => c.OutputTokens).ShouldBe(0);
        Rows(result).ShouldBeEmpty();
        result.Session.Tokens.Output.ShouldBe(50);
    }

    [Fact]
    public void NotBefore_ToolResultRowsInTwoFiles_EarliestRecordedTimeDecides()
    {
        Main(Asst(Ts(4), "m1", tools: Use("t1", "Bash")), Res(Ts(6), "t1"));
        Sub("1", Res(Ts(1), "t1"), Asst(Ts(7), "m2"));

        var dropped = Read(After(Ts(3)));
        var kept = Read(After(Ts(1)));

        Sum(dropped, c => c.ToolCalls).ShouldBe(0);
        Sum(kept, c => c.ToolCalls).ShouldBe(1);
    }

    [Fact]
    public void NotBefore_TimelessUnitOnWatermarkDay_Dropped()
    {
        Main(Usr(Ts(5)), Asst(null, "m1"), Usr(null, "no time"));

        var result = Read(After(Ts(5)));

        Sum(result, c => c.OutputTokens).ShouldBe(0);
        Sum(result, c => c.UserTurns).ShouldBe(1);
    }

    [Fact]
    public void NotBefore_TimelessUnitTakingLaterRowTime_Dropped()
    {
        Main(Asst(null, "m1"), Usr(Ts(8)));

        Sum(Read(After(Ts(5))), c => c.OutputTokens).ShouldBe(0);
    }

    [Fact]
    public void NotBefore_TimelessUnitTakingMainTranscriptTime_Dropped()
    {
        Main(Usr(Ts(8)));
        Sub("1", Asst(null, "m1"));

        var result = Read(After(Ts(5)));

        Rows(result).Where(c => c.Model is not null).ShouldBeEmpty();
    }

    [Fact]
    public void NotBefore_TimelessUnitTakingEarlierRowTimeOnLaterDay_Dropped()
    {
        Main(Usr(D(10, 10, 0)), Asst(null, "m1"));

        // The row would take 10:00 of Jan 10, which is before the watermark of Jan 11: it is dropped either way. With the watermark
        // before that time it is dropped as well, because it records no time of its own.
        Sum(Read(After(D(11, 0, 0))), c => c.OutputTokens).ShouldBe(0);
        Sum(Read(After(D(10, 9, 0))), c => c.OutputTokens).ShouldBe(0);
    }

    [Fact]
    public void NotBefore_UnitWithOneTimelessRow_Dropped()
    {
        Main(Asst(Ts(8), "m1", output: 5), Asst(null, "m1", output: 50));

        Sum(Read(After(Ts(5))), c => c.OutputTokens).ShouldBe(0);
    }

    [Fact]
    public void NotBefore_PaddedSubagents_SessionStartedAfterWatermark_Kept()
    {
        Main(Usr(Ts(8)), Asst(Ts(9), "m1"));
        Sub("1", Asst(Ts(10), "m2"));
        Sub("2", Asst(Ts(11), "m3"));

        var result = Read(After(Ts(5)));

        Slice(result, Main_, null).SubagentInvocations.ShouldBe(2);
        result.Names!.ShouldContain(n => n.Kind == NameKinds.Subagent && n.Name == "unknown" && n.Count == 2);
    }

    [Fact]
    public void NotBefore_PaddedSubagents_SessionStartedBeforeWatermark_DroppedWithNameRow()
    {
        Main(Usr(Ts(1)), Asst(Ts(9), "m1"));
        Sub("1", Asst(Ts(10), "m2"));

        var result = Read(After(Ts(5)));

        Rows(result).Sum(c => c.SubagentInvocations ?? 0).ShouldBe(0);
        result.Names!.ShouldNotContain(n => n.Kind == NameKinds.Subagent);
    }

    [Fact]
    public void NotBefore_PaddedSubagents_MainRecordsNoTime_Dropped()
    {
        Main(Usr(null));
        Sub("1", Asst(Ts(10), "m2"));

        var result = Read(After(Ts(5)));

        Rows(result).Sum(c => c.SubagentInvocations ?? 0).ShouldBe(0);
        result.Names!.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(6)]
    [InlineData(7)]
    public void NotBefore_NeverKeepsAUnitWithARowBeforeWatermark(int watermarkMinute)
    {
        // A message revised at minutes 2 and 6, a call whose results are at minutes 3 and 7, a hook at 4 and a user turn at 5.
        Main(
            Usr(Ts(5)), Asst(Ts(2), "m1", tools: Use("t1", "Bash")), Asst(Ts(6), "m1"), Res(Ts(3), "t1"), Hook(Ts(4)));
        Sub("1", Res(Ts(7), "t1"), Asst(Ts(8), "m2", output: 1));

        var result = Read(After(Ts(watermarkMinute)));

        // Every kept unit has all its rows at or after the watermark; the message of minute 2 and the call of minute 3 need it at or before them.
        Sum(result, c => c.OutputTokens).ShouldBe((watermarkMinute <= 2 ? 10 : 0) + 1);
        Sum(result, c => c.ToolCalls).ShouldBe(watermarkMinute <= 3 ? 1 : 0);
        Sum(result, c => c.Hooks).ShouldBe(watermarkMinute <= 4 ? 1 : 0);
        Sum(result, c => c.UserTurns).ShouldBe(watermarkMinute <= 5 ? 1 : 0);
    }
}
