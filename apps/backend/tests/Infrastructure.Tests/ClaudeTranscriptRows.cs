using System.Text.Json;

namespace SessionInsights.Infrastructure.Tests;

/// <summary>Made-up Claude Code transcript rows, shared by the contribution tests and the usage history writer scenarios (#551). Every row here is invented.</summary>
internal static class ClaudeTranscriptRows
{
    internal static string D(int day, int hour, int minute, int month = 1) => $"2026-{month:00}-{day:00}T{hour:00}:{minute:00}:00.000Z";

    internal static string At(string? ts) => ts is null ? "" : $"\"timestamp\":\"{ts}\",";

    internal static string Asst(string? ts, string id, string model = "claude-x", int input = 5, int output = 10, int cacheRead = 0, string tools = "", string extra = "", int? thinking = null) =>
        $$$"""{"type":"assistant",{{{At(ts)}}}{{{extra}}}"message":{"id":"{{{id}}}","model":"{{{model}}}","usage":{"input_tokens":{{{input}}},"output_tokens":{{{output}}},"cache_read_input_tokens":{{{cacheRead}}}{{{Details(thinking)}}}},"content":[{{{tools}}}]}}""";

    // A row's own Claude Code version field, written with single quotes to keep the literal short.
    internal static string Ver(string version) => $"'version':'{version}',".Replace("'", ((char)34).ToString());

    internal static string Details(int? thinking) => thinking is null ? "" : $",\"output_tokens_details\":{{\"thinking_tokens\":{thinking}}}";

    internal static string Usr(string? ts, string text = "hello") =>
        $$$"""{"type":"user",{{{At(ts)}}}"origin":{"kind":"human"},"message":{"role":"user","content":"{{{text}}}"}}""";

    internal static string Res(string? ts, string toolId, bool error = false) =>
        $$$"""{"type":"user",{{{At(ts)}}}"message":{"content":[{"type":"tool_result","tool_use_id":"{{{toolId}}}","is_error":{{{(error ? "true" : "false")}}}}]}}""";

    internal static string Use(string toolId, string name, string input = "") =>
        $$$"""{"type":"tool_use","id":"{{{toolId}}}","name":"{{{name}}}"{{{(input.Length == 0 ? "" : $",\"input\":{{{input}}}")}}}}""";

    internal static string SkillUse(string toolId, string? skill = null) => Use(toolId, "Skill", skill is null ? "" : $"\"skill\":\"{skill}\"");

    internal static string AgentUse(string toolId, string type, string name = "Agent") => Use(toolId, name, $"\"subagent_type\":\"{type}\"");

    internal static string Tools(params string[] uses) => string.Join(',', uses);

    internal static string Hook(string? ts, string exit = "0") =>
        $$$"""{"type":"attachment",{{{At(ts)}}}"attachment":{"type":"hook_success","hookEvent":"Stop","hookName":"Stop","exitCode":"{{{exit}}}","durationMs":12}}""";

    internal static string Denial(string? ts, string? uuid = null) =>
        $$$"""{"type":"user",{{{At(ts)}}}{{{(uuid is null ? "" : $"\"uuid\":\"{uuid}\",")}}}"isMeta":true,"permissionDecision":{"decision":"reject"},"message":{"content":"x"}}""";

    internal const string Contract = "msdc-harness-version: msdc-harness@0.34.1";
    internal const string OtherContract = "msdc-harness-version: msdc-harness@0.35.0";

    internal static string Activation(string ts, string content = Contract) =>
        JsonSerializer.Serialize(new { type = "attachment", timestamp = ts, version = "2.1.302", attachment = new { type = "hook_additional_context", hookEvent = "SessionStart", hookName = "SessionStart:startup", content } });
}
