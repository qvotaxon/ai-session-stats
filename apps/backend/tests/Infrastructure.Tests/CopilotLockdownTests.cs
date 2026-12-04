using SessionInsights.Infrastructure.Sessions;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests;

public sealed class CopilotLockdownTests
{
    // Written out here, not read from CopilotLockdown, so a change to the shared list is noticed.
    private static readonly string[] ExpectedArguments =
    [
        "--silent", "--no-custom-instructions", "--disable-builtin-mcps",
        "--disable-mcp-server", "computer-use", "--no-ask-user",
        "--available-tools=view", "--sync-session=off", "--disallow-temp-dir",
        "--deny-tool", "shell", "--deny-tool", "write", "--deny-tool", "read",
        "--deny-tool", "url", "--deny-tool", "memory",
    ];

    private static readonly string[] ExpectedRemovedEnvironment =
    [
        "COPILOT_ALLOW_ALL", "COPILOT_ASSISTED_APPROVAL", "COPILOT_PLAN_THEN_AUTOPILOT",
        "GITHUB_COPILOT_PROMPT_MODE_EXTENSIONS", "GITHUB_COPILOT_PROMPT_MODE_REPO_HOOKS",
        "GITHUB_COPILOT_PROMPT_MODE_WORKSPACE_MCP", "COPILOT_SKILLS_DIRS", "COPILOT_CUSTOM_INSTRUCTIONS_DIRS",
        "COPILOT_OTEL_ENABLED", "COPILOT_OTEL_FILE_EXPORTER_PATH", "OTEL_EXPORTER_OTLP_ENDPOINT",
        "COPILOT_ENABLE_INTERRUPTED_SESSION_RESTORE",
    ];

    [Fact]
    public void Arguments_are_the_nineteen_constant_tokens_in_order()
    {
        ExpectedArguments.Length.ShouldBe(19);
        CopilotLockdown.Arguments.ShouldBe(ExpectedArguments);
    }

    [Fact]
    public void Arguments_carry_no_prompt_flag_and_no_resume()
    {
        CopilotLockdown.Arguments.ShouldNotContain("-p");
        CopilotLockdown.Arguments.ShouldNotContain("-s");
        CopilotLockdown.Arguments.ShouldNotContain(argument => argument.StartsWith("--resume", System.StringComparison.Ordinal));
        CopilotLockdown.Arguments.ShouldNotContain("--session-id");
    }

    [Fact]
    public void RemovedEnvironment_is_the_twelve_variables()
    {
        ExpectedRemovedEnvironment.Length.ShouldBe(12);
        CopilotLockdown.RemovedEnvironment.ShouldBe(ExpectedRemovedEnvironment);
    }

    [Theory]
    [InlineData("COPILOT_HOME")]
    [InlineData("COPILOT_GITHUB_TOKEN")]
    [InlineData("GH_TOKEN")]
    [InlineData("GITHUB_TOKEN")]
    public void RemovedEnvironment_keeps_home_and_auth_variables(string name) =>
        CopilotLockdown.RemovedEnvironment.ShouldNotContain(name);

    [Fact]
    public void EscapeForCli_writes_the_at_sign_as_the_six_character_escape()
    {
        var escaped = CopilotLockdown.EscapeForCli("@a/b @@c");

        escaped.ShouldBe(new string([(char)92, 'u', '0', '0', '4', '0']) + "a/b "
            + new string([(char)92, 'u', '0', '0', '4', '0']) + new string([(char)92, 'u', '0', '0', '4', '0']) + "c");
        escaped.Length.ShouldBe("@a/b @@c".Length + 3 * 5);
        escaped.ShouldNotContain("@");
    }

    [Fact]
    public void EscapeForCli_turns_a_lone_surrogate_half_into_one_escape_each()
    {
        CopilotLockdown.EscapeForCli("a\uDE00b\uD83D").ShouldBe("a" + "\\" + "ude00" + "b" + "\\" + "ud83d");
    }

    [Fact]
    public void EscapeForCli_never_writes_uppercase_hex()
    {
        var escaped = CopilotLockdown.EscapeForCli("ꯍ＠﹫");

        escaped.ShouldBe("\\" + "uabcd" + "\\" + "uff20" + "\\" + "ufe6b");
    }

    [Fact]
    public void EscapeForCli_turns_at_signs_and_the_fullwidth_and_small_look_alikes_into_escapes()
    {
        CopilotLockdown.EscapeForCli("@a").ShouldBe("\\" + "u0040a");
        CopilotLockdown.EscapeForCli("＠a").ShouldBe("\\" + "uff20a");
        CopilotLockdown.EscapeForCli("﹫a").ShouldBe("\\" + "ufe6ba");
    }

    [Fact]
    public void EscapeForCli_writes_every_character_above_ascii_as_lowercase_four_digit_hex()
    {
        CopilotLockdown.EscapeForCli("éëX—“日")
            .ShouldBe("\\" + "u00e9" + "\\" + "u00eb" + "X" + "\\" + "u2014" + "\\" + "u201c" + "\\" + "u65e5");
    }

    [Fact]
    public void EscapeForCli_turns_a_surrogate_pair_into_two_escapes()
    {
        CopilotLockdown.EscapeForCli("\U0001F600").ShouldBe("\\" + "ud83d" + "\\" + "ude00");
    }

    [Fact]
    public void EscapeForCli_keeps_the_last_ascii_character_and_escapes_the_first_beyond_it()
    {
        CopilotLockdown.EscapeForCli("\u007f\u0080").ShouldBe("\u007f" + "\\" + "u0080");
    }

    [Fact]
    public void EscapeForCli_leaves_ascii_code_characters_and_empty_text_alone()
    {
        const string text = "{ } [ ] ; ( ) < > & ' + = / # ! \\n \"k\"";

        CopilotLockdown.EscapeForCli(text).ShouldBe(text);
        CopilotLockdown.EscapeForCli(string.Empty).ShouldBe(string.Empty);
    }
}
