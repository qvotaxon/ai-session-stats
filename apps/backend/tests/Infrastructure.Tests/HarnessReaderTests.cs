using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;
using SessionInsights.Application.Common;
using SessionInsights.Domain.Reports;
using SessionInsights.Domain.Sessions;
using SessionInsights.Infrastructure.Sessions;
using Xunit;
using static SessionInsights.Infrastructure.Tests.TestSupport;

namespace SessionInsights.Infrastructure.Tests;

public sealed class HarnessReaderTests
{
    private readonly MockFileSystem fs = new();
    private readonly string root = Path.Combine(Path.GetTempPath(), "harness-tests");

    private IOptions<SessionInsightsOptions> Settings => Microsoft.Extensions.Options.Options.Create(new SessionInsightsOptions
    {
        ClaudeRoot = Path.Combine(root, "claude"),
        CopilotRoot = Path.Combine(root, "copilot"),
    });

    private static string Activation(int minute, string? version, string reason = "startup", string? stdout = null) =>
        System.Text.Json.JsonSerializer.Serialize(new
        {
            type = "attachment",
            timestamp = Ts(minute),
            version = "2.1.302",
            attachment = new
            {
                type = "hook_success",
                hookEvent = "SessionStart",
                hookName = $"SessionStart:{reason}",
                stdout = stdout ?? (version is null ? "no version" : $@"C:\plugins\msdc-harness\{version}\scripts\start"),
                durationMs = 0,
            },
        });

    private static string ToolStart(int minute, string id) =>
        $$$"""{"type":"assistant","timestamp":"{{{Ts(minute)}}}","message":{"content":[{"type":"tool_use","id":"{{{id}}}","name":"Bash"}]}}""";

    private static string ToolEnd(int minute, string id, bool failed = false) =>
        $$$"""{"type":"user","timestamp":"{{{Ts(minute)}}}","message":{"content":[{"type":"tool_result","tool_use_id":"{{{id}}}","is_error":{{{failed.ToString().ToLowerInvariant()}}}}]}}""";

    private static string BlockingHook(int minute, long? duration) => HookAttachment("hook_blocking_error", minute, duration);

    private static string HookAttachment(string type, int minute, long? duration, string? exitCode = null)
    {
        var attachment = new Dictionary<string, object?>
        {
            ["type"] = type,
            ["hookEvent"] = "PreToolUse",
        };
        if (exitCode is not null)
        {
            attachment["exitCode"] = exitCode;
        }
        if (duration is { } milliseconds)
        {
            attachment["durationMs"] = milliseconds;
        }

        return System.Text.Json.JsonSerializer.Serialize(new { type = "attachment", timestamp = Ts(minute), attachment });
    }

    private Session Claude(params string[] lines)
    {
        var id = NewId();
        WriteLines(fs, Path.Combine(Settings.Value.ClaudeRoot!, "project", $"{id}.jsonl"), lines);
        var reader = new ClaudeSessionReader(fs, Settings, NullLogger<ClaudeSessionReader>.Instance, System.TimeProvider.System, new SessionInsights.Application.Snapshots.ContributionIdBuilder());
        return reader.Parse(reader.Discover().Single(), Now)!;
    }

    [Fact]
    public void Claude_and_Copilot_evidence_follow_the_configured_plugin_name_and_escape_it()
    {
        var options = Settings;
        options.Value.HarnessPluginName = "acme.harness";
        options.Value.HarnessMarketplace = "acme-plugins";
        var id = NewId();
        WriteLines(fs, Path.Combine(options.Value.ClaudeRoot!, "project", $"{id}.jsonl"),
            [Activation(0, null, stdout: @"C:\plugins\acme.harness\1.2.3\scripts"),
            Activation(1, null, stdout: @"C:\plugins\acmeXharness\1.2.4\scripts"),
            Activation(2, null, stdout: @"C:\plugins\msdc-harness\0.26.1\scripts")]);
        var reader = new ClaudeSessionReader(fs, options, NullLogger<ClaudeSessionReader>.Instance, System.TimeProvider.System, new SessionInsights.Application.Snapshots.ContributionIdBuilder());

        var session = reader.Parse(reader.Discover().Single(), Now)!;

        session.Harness.Observations.Select(o => (o.Version, o.Evidence))
            .ShouldBe([("1.2.3", "hookPath")]);
        HarnessEvidence.IsPlugin("acme.harness@acme-plugins", "acme.harness", "acme-plugins").ShouldBeTrue();
        HarnessEvidence.IsPlugin("msdc-harness", "acme.harness", "acme-plugins").ShouldBeFalse();
        HarnessEvidence.IsPlugin("acmeXharness", "acme.harness", "acme-plugins").ShouldBeFalse();
    }

    [Fact]
    public void Claude_splits_resumed_versions_and_does_not_assign_unknown_or_cross_boundary_activity()
    {
        var session = Claude(
            ToolStart(0, "before"), ToolEnd(1, "before"),
            Activation(2, "0.26.0"), ToolStart(3, "a"), ToolEnd(4, "a", true),
            ToolStart(5, "crossing"), Activation(6, "0.26.1", "resume"), ToolEnd(7, "crossing"),
            ToolStart(8, "b"), ToolEnd(9, "b"),
            Activation(10, null, "resume"), ToolStart(11, "unknown"), ToolEnd(12, "unknown"));

        session.Harness.Observations.Select(o => o.Version).ShouldBe(["0.26.0", "0.26.1"]);
        session.Harness.Activity.Single(a => a.Version == "0.26.0").ToolFailures.ShouldBe(1);
        session.Harness.Activity.Single(a => a.Version == "0.26.1").ToolCalls.ShouldBe(2);
        session.Harness.Activity.Single(a => a.Version is null).ToolCalls.ShouldBe(2);
        session.ToolCallTotal.ShouldBe(5);
        session.Harness.Observations.ShouldAllBe(o => o.CliVersion == "2.1.302");
    }

    [Theory]
    [InlineData(@"scripts: C:\plugins\msdc-harness\0.26.1\scripts")]
    [InlineData("scripts: /plugins/msdc-harness/0.26.1/scripts")]
    [InlineData("""{"ctx":"scripts: C:\\plugins\\msdc-harness\\0.26.1\\scripts"}""")]
    [InlineData("""{"ctx":"scripts: \/plugins\/msdc-harness\/0.26.1\/scripts"}""")]
    public void Claude_reads_plain_and_json_escaped_hook_paths(string stdout)
    {
        var session = Claude(Activation(0, null, stdout: stdout), ToolStart(1, "a"), ToolEnd(2, "a", true));

        var observation = session.Harness.Observations.Single();
        observation.Version.ShouldBe("0.26.1");
        observation.Evidence.ShouldBe("hookPath");
        session.Harness.Activity.Single(a => a.Version == "0.26.1").ToolFailures.ShouldBe(1);
        System.Text.Json.JsonSerializer.Serialize(session.Harness).ShouldNotContain("scripts");
    }

    [Fact]
    public void Claude_json_escaped_versions_are_split_on_resume_and_conflicts_reset_attribution()
    {
        var startup = System.Text.Json.JsonSerializer.Serialize(new { ctx = @"C:\plugins\msdc-harness\0.26.0\scripts" });
        var resume = System.Text.Json.JsonSerializer.Serialize(new { ctx = @"C:\plugins\msdc-harness\0.26.1\scripts" });
        var conflicting = System.Text.Json.JsonSerializer.Serialize(new
        {
            ctx = @"C:\plugins\msdc-harness\0.26.0\scripts C:\plugins\msdc-harness\0.26.1\scripts",
        });
        var session = Claude(
            Activation(0, null, stdout: startup), ToolStart(1, "a"), ToolEnd(2, "a", true),
            Activation(3, null, "resume", resume), ToolStart(4, "b"), ToolEnd(5, "b"),
            Activation(6, null, "resume", conflicting), ToolStart(7, "c"), ToolEnd(8, "c", true));

        session.Harness.Observations.Select(o => o.Version).ShouldBe(["0.26.0", "0.26.1", null]);
        session.Harness.Observations.Last().Evidence.ShouldBe("conflicting");
        session.Harness.Activity.Single(a => a.Version == "0.26.0").ToolFailures.ShouldBe(1);
        session.Harness.Activity.Single(a => a.Version == "0.26.1").ToolCalls.ShouldBe(1);
        session.Harness.Activity.Single(a => a.Version is null).ToolFailures.ShouldBe(1);
    }

    [Fact]
    public void Claude_conflicting_paths_and_untimed_activations_remain_unknown()
    {
        var first = Activation(0, "0.26.0").Replace(
            @"0.26.0", @"0.26.0\\scripts C:\\plugins\\msdc-harness\\0.26.1", StringComparison.Ordinal);
        var session = Claude(first, ToolStart(1, "a"), ToolEnd(2, "a"));

        session.Harness.Observations.Single().Evidence.ShouldBe("conflicting");
        session.Harness.Activity.ShouldAllBe(a => a.Version == null);

        foreach (var file in fs.AllFiles.ToArray())
        {
            fs.RemoveFile(file);
        }
        var untimed = Activation(0, "0.26.0").Replace($"\"timestamp\":\"{Ts(0)}\",", "", StringComparison.Ordinal);
        Claude(untimed, ToolStart(1, "a"), ToolEnd(2, "a")).Harness.Activity.ShouldAllBe(a => a.Version == null);
    }

    [Fact]
    public void Claude_hooks_with_missing_or_invalid_durations_remain_unattributed_and_counted()
    {
        var session = Claude(
            Activation(0, "0.26.0"),
            BlockingHook(1, null),
            BlockingHook(2, -1));

        session.Harness.Activity.ShouldAllBe(activity => activity.Version == null);
        session.HookTotal.ShouldBe(3);
        session.HookFailed.ShouldBe(0);
        session.HookTypes.Single(hook => hook.Type == "PreToolUse").Count.ShouldBe(2);
        session.HookTypes.Single(hook => hook.Type == "PreToolUse").Failed.ShouldBe(0);
    }

    [Theory]
    [InlineData("hook_blocking_error")]
    [InlineData("hook_stopped_continuation")]
    public void Claude_hook_block_counts_as_a_run_and_a_guard_and_not_as_failed(string type)
    {
        var session = Claude(Activation(0, "0.26.0"), HookAttachment(type, 1, 12));

        session.HookFailed.ShouldBe(0);
        var hookType = session.HookTypes.Single(hook => hook.Type == "PreToolUse");
        (hookType.Count, hookType.Failed).ShouldBe((1, 0));
        var version = session.Harness.Activity.Single(activity => activity.Version == "0.26.0");
        (version.Hooks, version.HookFailures).ShouldBe((1, 0));
        var guard = session.Guards.ShouldHaveSingleItem();
        (guard.Kind, guard.Count).ShouldBe((GuardKind.BlockedHook, 1));
    }

    [Theory]
    [InlineData("hook_success", "1")]
    [InlineData("hook_cancelled", null)]
    [InlineData("hook_non_blocking_error", null)]
    [InlineData("hook_error_during_execution", null)]
    public void Claude_hook_that_really_failed_still_counts_as_failed(string type, string? exitCode)
    {
        var session = Claude(
            Activation(0, "0.26.0"),
            HookAttachment(type, 1, 12, exitCode),
            HookAttachment(type, 2, null, exitCode),
            HookAttachment(type, 3, -1, exitCode));

        session.HookTotal.ShouldBe(4);
        session.HookFailed.ShouldBe(3);
        var hookType = session.HookTypes.Single(hook => hook.Type == "PreToolUse");
        (hookType.Count, hookType.Failed).ShouldBe((3, 3));
        session.Harness.Activity.Single(activity => activity.Version == "0.26.0").HookFailures.ShouldBe(1);
        session.Harness.Activity.Single(activity => activity.Version is null).HookFailures.ShouldBe(2);
    }

    [Fact]
    public void Claude_does_not_assign_subagent_health_to_parent_activation()
    {
        var id = NewId();
        WriteLines(fs, Path.Combine(Settings.Value.ClaudeRoot!, "project", $"{id}.jsonl"),
            [Activation(0, "0.26.0"), ToolStart(1, "a"), ToolEnd(2, "a")]);
        WriteLines(fs, Path.Combine(Settings.Value.ClaudeRoot!, "project", id, "subagents", "agent-1.jsonl"),
            [ToolStart(3, "child"), ToolEnd(4, "child", true)]);
        var reader = new ClaudeSessionReader(fs, Settings, NullLogger<ClaudeSessionReader>.Instance, System.TimeProvider.System, new SessionInsights.Application.Snapshots.ContributionIdBuilder());
        var session = reader.Parse(reader.Discover().Single(), Now)!;

        session.Harness.Activity.Single(a => a.Version is null).ToolFailures.ShouldBe(1);
        session.Harness.Activity.Single(a => a.Version == "0.26.0").ToolFailures.ShouldBe(0);
    }

    [Fact]
    public void Copilot_keeps_per_invocation_versions_missing_values_and_excludes_reports()
    {
        var id = NewId();
        WriteLines(fs, Path.Combine(Settings.Value.CopilotRoot!, id, "events.jsonl"),
        [
            Json("session.start", Ts(0), """{"copilotVersion":"1.0.105-build.123"}"""),
            Json("skill.invoked", Ts(1), """{"name":"test","pluginName":"msdc-harness","pluginVersion":"0.24.0"}"""),
            Json("skill.invoked", Ts(2), """{"name":"test","pluginName":"msdc-harness","pluginVersion":null}"""),
            Json("skill.invoked", Ts(3), """{"name":"other","pluginName":"unrelated","pluginVersion":"9.9.9"}"""),
            Json("tool.execution_start", Ts(4), """{"toolCallId":"a","toolName":"view"}"""),
            Json("tool.execution_complete", Ts(5), """{"toolCallId":"a","success":false}"""),
            Json("user.message", Ts(6), $$"""{"content":"{{ReportConstants.Prompt}}"}"""),
            Json("skill.invoked", Ts(7), """{"name":"report","pluginName":"msdc-harness","pluginVersion":"0.25.0"}"""),
        ]);
        var reader = new CopilotSessionReader(fs, Settings, NullLogger<CopilotSessionReader>.Instance, TimeProvider.System, new SessionInsights.Application.Snapshots.ContributionIdBuilder());
        var session = reader.Parse(reader.Discover().Single(), Now)!;

        session.Harness.Observations.Select(o => o.Version).ShouldBe(["0.24.0", null]);
        session.Harness.Observations.ShouldAllBe(o => o.Kind == "invocation" && o.CliVersion == "1.0.105-build.123");
        session.Harness.Activity.Single().Version.ShouldBeNull();
        session.Harness.Activity.Single().ToolFailures.ShouldBe(1);
    }

    private const string Line = "msdc-harness-version: msdc-harness@0.34.1";

    // Claude records the hook's JSON document as stdout: line breaks are the two characters \n.
    private static string JsonStdout(string context) =>
        $$$"""{"additionalContext":"{{{context}}}","hookSpecificOutput":{"additionalContext":"{{{context}}}"}}""";

    private static string AdditionalContext(string timestamp, params string[] content) =>
        Attachment(timestamp, new { type = "hook_additional_context", hookEvent = "SessionStart", hookName = "SessionStart:startup", content });

    private static string Attachment(string timestamp, object attachment) =>
        System.Text.Json.JsonSerializer.Serialize(new { type = "attachment", timestamp, version = "2.1.302", attachment });

    // A test parses several transcripts in turn, so each starts from an empty file system.
    private Session ClaudeFresh(params string[] lines)
    {
        foreach (var file in fs.AllFiles.ToArray())
        {
            fs.RemoveFile(file);
        }

        return Claude(lines);
    }

    private static (string? Version, string Evidence) Only(Session session) =>
        session.Harness.Observations.Select(o => (o.Version, o.Evidence)).Single();

    [Fact]
    public void Claude_reads_the_contract_line_from_escaped_stdout_with_the_context_present_twice()
    {
        var session = Claude(Activation(0, null, stdout: JsonStdout($@"{Line}\nDoctrine text")), ToolStart(1, "a"), ToolEnd(2, "a", true));

        Only(session).ShouldBe(("0.34.1", "contract"));
        session.Harness.Activity.Single(a => a.Version == "0.34.1").ToolFailures.ShouldBe(1);
    }

    [Fact]
    public void Claude_reads_the_contract_line_from_a_hook_additional_context_attachment()
    {
        Only(ClaudeFresh(AdditionalContext(Ts(0), $"{Line}\nDoctrine text"))).ShouldBe(("0.34.1", "contract"));
        Only(ClaudeFresh(AdditionalContext(Ts(0), "other", Line))).ShouldBe(("0.34.1", "contract"));
    }

    [Fact]
    public void Claude_path_only_stays_hookPath_and_a_contract_agreeing_with_the_path_wins()
    {
        Only(ClaudeFresh(Activation(0, "0.34.1"))).ShouldBe(("0.34.1", "hookPath"));
        Only(ClaudeFresh(Activation(0, null, stdout: JsonStdout($@"{Line}\nscripts C:\\plugins\\msdc-harness\\0.34.1\\scripts"))))
            .ShouldBe(("0.34.1", "contract"));
    }

    [Fact]
    public void Claude_a_contract_disagreeing_with_the_path_is_conflicting_and_resets_attribution()
    {
        var session = Claude(
            Activation(0, null, stdout: JsonStdout($@"{Line}\nscripts C:\\plugins\\msdc-harness\\0.33.0\\scripts")),
            ToolStart(1, "a"), ToolEnd(2, "a"));

        Only(session).ShouldBe((null, "conflicting"));
        session.Harness.Activity.ShouldAllBe(a => a.Version == null);
    }

    [Fact]
    public void Claude_a_contract_with_several_path_versions_is_conflicting()
    {
        Only(ClaudeFresh(Activation(0, null, stdout: JsonStdout(
            $@"{Line}\nC:\\plugins\\msdc-harness\\0.34.1\\a C:\\plugins\\msdc-harness\\0.33.0\\b"))))
            .ShouldBe((null, "conflicting"));
    }

    [Fact]
    public void Claude_ignores_a_line_for_another_plugin_name()
    {
        ClaudeFresh(Activation(0, null, stdout: JsonStdout(@"msdc-harness-version: other-plugin@9.9.9\nx")))
            .Harness.Observations.ShouldBeEmpty();
        Only(ClaudeFresh(Activation(0, null, stdout: JsonStdout(@"msdc-harness-version: other-plugin@9.9.9\nmsdc-harness-version: msdc-harness@0.34.1\n"))))
            .ShouldBe(("0.34.1", "contract"));
    }

    [Fact]
    public void Claude_ignores_a_line_quoted_outside_session_start_output()
    {
        var quoted = Attachment(Ts(1), new { type = "hook_success", hookEvent = "PostToolUse", stdout = Line });
        var toolResult = System.Text.Json.JsonSerializer.Serialize(new
        {
            type = "user",
            timestamp = Ts(2),
            message = new { content = new object[] { new { type = "tool_result", tool_use_id = "a", content = $"CHANGELOG: {Line}" } } },
        });
        var otherAttachment = Attachment(Ts(3), new { type = "text", hookEvent = "SessionStart", content = Line });

        var session = ClaudeFresh(ToolStart(0, "a"), quoted, toolResult, ToolEnd(4, "a"));

        session.Harness.Observations.ShouldBeEmpty();
        ClaudeFresh(otherAttachment).Harness.Observations.ShouldBeEmpty();
    }

    [Fact]
    public void Claude_the_line_twice_in_one_output_is_one_result_and_the_first_of_two_different_lines_wins()
    {
        ClaudeFresh(Activation(0, null, stdout: JsonStdout($@"{Line}\nbody"))).Harness.Observations.Count.ShouldBe(1);

        Only(ClaudeFresh(Activation(0, null, stdout: JsonStdout(
            @"msdc-harness-version: msdc-harness@0.34.1\nmsdc-harness-version: msdc-harness@0.35.0\n"))))
            .ShouldBe(("0.34.1", "contract"));
    }

    [Fact]
    public void Claude_ignores_unknown_harness_keys_and_a_name_that_only_starts_like_the_plugin()
    {
        ClaudeFresh(Activation(0, null, stdout: JsonStdout(@"msdc-harness-channel: stable\nmsdc-harness-version: msdc-harness-x@0.34.1\n")))
            .Harness.Observations.ShouldBeEmpty();
    }

    // ADR-0026: the rows of one session start are one uninterrupted run of SessionStart attachment rows.
    private static string StartRow(int minute, string stdout, string toolUseId = "start-1", string reason = "startup") =>
        Attachment(Ts(minute), new { type = "hook_success", hookEvent = "SessionStart", hookName = $"SessionStart:{reason}", toolUseID = toolUseId, stdout });

    private static string CombinedRow(int minute, params string[] content) =>
        Attachment(Ts(minute), new { type = "hook_additional_context", hookEvent = "SessionStart", hookName = "SessionStart", toolUseID = "SessionStart", content });

    private static string OtherPlugin(int minute, string toolUseId = "start-1") =>
        StartRow(minute, JsonStdout("Another plugin doctrine"), toolUseId);

    private static string Harness(int minute, string line = Line, string toolUseId = "start-1") =>
        StartRow(minute, JsonStdout($@"{line}\nDoctrine text"), toolUseId);

    [Fact]
    public void Claude_a_start_recorded_as_four_rows_is_one_contract_activation()
    {
        var session = Claude(
            OtherPlugin(0), OtherPlugin(0), Harness(1), CombinedRow(2, "Another plugin doctrine", $"{Line}\nDoctrine text"),
            ToolStart(3, "a"), ToolEnd(4, "a", true));

        var observation = session.Harness.Observations.Single();
        (observation.Kind, observation.Version, observation.Evidence).ShouldBe(("activation", "0.34.1", "contract"));
        observation.At.ShouldBe(DateTimeOffset.Parse(Ts(1)));
        session.Harness.Activity.Where(a => a.ToolCalls > 0).ShouldAllBe(a => a.Version == "0.34.1");
        session.Harness.Activity.Sum(a => a.ToolFailures).ShouldBe(1);
    }

    [Fact]
    public void Claude_another_plugins_output_after_the_harness_does_not_reset_attribution()
    {
        var session = Claude(
            Harness(0), OtherPlugin(1), CombinedRow(2, "Another plugin doctrine", $"{Line}\nDoctrine text"),
            ToolStart(3, "a"), ToolEnd(4, "a"));

        Only(session).ShouldBe(("0.34.1", "contract"));
        session.Harness.Activity.Where(a => a.ToolCalls > 0).ShouldAllBe(a => a.Version == "0.34.1");
    }

    [Fact]
    public void Claude_an_older_plugin_with_a_path_and_a_combined_row_without_the_line_is_one_hookPath_activation()
    {
        var session = Claude(Activation(0, "0.26.0"), CombinedRow(1, "Another plugin doctrine"), ToolStart(2, "a"), ToolEnd(3, "a"));

        Only(session).ShouldBe(("0.26.0", "hookPath"));
        session.Harness.Activity.Where(a => a.ToolCalls > 0).ShouldAllBe(a => a.Version == "0.26.0");
    }

    [Fact]
    public void Claude_session_start_output_without_harness_evidence_is_not_an_activation()
    {
        var session = Claude(OtherPlugin(0), CombinedRow(1, "Another plugin doctrine"), ToolStart(2, "a"), ToolEnd(3, "a"));

        session.Harness.Observations.ShouldBeEmpty();
    }

    [Fact]
    public void Claude_a_contract_and_a_different_path_within_one_start_stay_conflicting()
    {
        var session = Claude(
            StartRow(0, @"C:\plugins\msdc-harness\0.33.0\scripts"), CombinedRow(1, $"{Line}\nDoctrine text"),
            ToolStart(2, "a"), ToolEnd(3, "a"));

        Only(session).ShouldBe((null, "conflicting"));
        session.Harness.Activity.ShouldAllBe(a => a.Version == null);
    }

    [Fact]
    public void Claude_two_starts_separated_by_other_rows_are_two_activations()
    {
        var session = Claude(
            Harness(0), CombinedRow(1, $"{Line}\nDoctrine text"), ToolStart(2, "a"), ToolEnd(3, "a"),
            Harness(4, "msdc-harness-version: msdc-harness@0.35.0", "start-2"),
            CombinedRow(5, "msdc-harness-version: msdc-harness@0.35.0"));

        session.Harness.Observations.Select(o => o.Version).ShouldBe(["0.34.1", "0.35.0"]);
    }

    [Theory]
    [InlineData("start-1")]
    [InlineData(null)]
    public void Claude_a_row_directly_after_a_combined_row_begins_a_new_start(string? toolUseId)
    {
        var next = toolUseId is null
            ? Attachment(Ts(2), new { type = "hook_success", hookEvent = "SessionStart", hookName = "SessionStart:resume", stdout = JsonStdout(@"msdc-harness-version: msdc-harness@0.35.0\nx") })
            : Harness(2, "msdc-harness-version: msdc-harness@0.35.0", toolUseId);

        var session = Claude(Harness(0), CombinedRow(1, $"{Line}\nDoctrine text"), next);

        session.Harness.Observations.Select(o => o.Version).ShouldBe(["0.34.1", "0.35.0"]);
    }

    [Fact]
    public void Claude_back_to_back_starts_with_different_tool_use_ids_are_split()
    {
        var session = Claude(
            Harness(0, toolUseId: "start-1"), Harness(1, "msdc-harness-version: msdc-harness@0.35.0", "start-2"));

        session.Harness.Observations.Select(o => o.Version).ShouldBe(["0.34.1", "0.35.0"]);
    }

    private Session Copilot(params string[] lines)
    {
        var id = NewId();
        WriteLines(fs, Path.Combine(Settings.Value.CopilotRoot!, id, "events.jsonl"), lines);
        var reader = new CopilotSessionReader(fs, Settings, NullLogger<CopilotSessionReader>.Instance, TimeProvider.System, new SessionInsights.Application.Snapshots.ContributionIdBuilder());
        return reader.Parse(reader.Discover().Single(), Now)!;
    }

    private static string SessionStartEnd(int minute, string output, string hookType = "sessionStart") =>
        Json("hook.end", Ts(minute), $$"""{"hookInvocationId":"h{{minute}}","hookType":"{{hookType}}","success":true,"output":{{output}}}""");

    [Fact]
    public void Copilot_session_start_with_the_line_yields_a_contract_activation_and_attributes_later_activity()
    {
        var context = System.Text.Json.JsonSerializer.Serialize(new { additionalContext = $"{Line}\nDoctrine" });
        var session = Copilot(
            Json("session.start", Ts(0), """{"copilotVersion":"1.0.117"}"""),
            SessionStartEnd(1, context),
            Json("tool.execution_start", Ts(2), """{"toolCallId":"a","toolName":"view"}"""),
            Json("tool.execution_complete", Ts(3), """{"toolCallId":"a","success":false}"""));

        var observation = session.Harness.Observations.Single();
        (observation.Kind, observation.Version, observation.Evidence, observation.CliVersion)
            .ShouldBe(("activation", "0.34.1", "contract", "1.0.117"));
        session.Harness.Activity.Single(a => a.Version == "0.34.1").ToolFailures.ShouldBe(1);
        session.HookTotal.ShouldBe(1);
    }

    [Fact]
    public void Copilot_subagent_tool_calls_are_not_attributed_to_the_session_start_version()
    {
        var session = Copilot(
            SessionStartEnd(1, System.Text.Json.JsonSerializer.Serialize(new { additionalContext = Line })),
            Json("tool.execution_start", Ts(2), """{"toolCallId":"c","toolName":"view","parentToolCallId":"task1"}"""),
            Json("tool.execution_complete", Ts(3), """{"toolCallId":"c","success":false}"""));

        session.Harness.Activity.Single(a => a.Version is null).ToolFailures.ShouldBe(1);
        session.Harness.Activity.ShouldNotContain(a => a.Version == "0.34.1" && a.ToolCalls > 0);
    }

    [Fact]
    public void Copilot_subagent_hooks_are_not_attributed_to_the_session_start_version()
    {
        var session = Copilot(
            SessionStartEnd(1, System.Text.Json.JsonSerializer.Serialize(new { additionalContext = Line })),
            Json("hook.start", Ts(2), """{"hookInvocationId":"sub","hookType":"preToolUse"}"""),
            Json("hook.end", Ts(3), """{"hookInvocationId":"sub","hookType":"preToolUse","success":false,"parentToolCallId":"task1"}"""),
            Json("hook.start", Ts(4), """{"hookInvocationId":"main","hookType":"preToolUse"}"""),
            Json("hook.end", Ts(5), """{"hookInvocationId":"main","hookType":"preToolUse","success":false}"""));

        session.Harness.Activity.Single(a => a.Version == "0.34.1").HookFailures.ShouldBe(1);
        session.Harness.Activity.Single(a => a.Version is null).HookFailures.ShouldBe(1);
    }

    [Fact]
    public void Copilot_session_start_without_the_line_or_for_another_name_or_another_hook_yields_no_observation()
    {
        var session = Copilot(
            SessionStartEnd(1, """{"additionalContext":"plain doctrine"}"""),
            SessionStartEnd(2, """{"additionalContext":"msdc-harness-version: other@1.0.0\nx"}"""),
            SessionStartEnd(3, "{}"),
            SessionStartEnd(4, """{"additionalContext":"msdc-harness-version: msdc-harness@0.34.1\n"}""", "userPromptSubmitted"),
            Json("skill.invoked", Ts(5), """{"name":"s","pluginName":"msdc-harness","pluginVersion":"0.24.0"}"""));

        session.Harness.Observations.Select(o => (o.Kind, o.Version, o.Evidence)).ShouldBe([("invocation", "0.24.0", "invocation")]);
    }
}
