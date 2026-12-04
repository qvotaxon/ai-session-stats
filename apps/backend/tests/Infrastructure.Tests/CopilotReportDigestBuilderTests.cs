using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using SessionInsights.Domain.Reports;
using SessionInsights.Domain.Sessions;
using SessionInsights.Infrastructure.Reports;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests;

public sealed class CopilotReportDigestBuilderTests
{
    // The six characters backslash, u, 0, 0, 4, 0, built the same way as in the product code.
    private const string EscapedAt = "\\" + "u0040";

    private const string SecretCwd = @"C:\Users\jdoe\code\secret-folder";

    private static readonly DateTimeOffset Start = new(2026, 1, 10, 10, 0, 0, TimeSpan.Zero);

    private readonly ListLogger<CopilotReportDigestBuilder> logger = new();

    private CopilotReportDigestBuilder Create() => new(logger);

    private static Session SessionWith(IReadOnlyList<SkillPrompt>? prompts = null, string title = "Fix the build", string? project = "billing", string? recap = "The build was fixed.") =>
        new()
        {
            Id = Guid.NewGuid().ToString("D"),
            Source = SessionSource.Copilot,
            Title = title,
            Project = project,
            Recap = recap,
            Cwd = SecretCwd,
            StartedAt = Start,
            EndedAt = Start.AddMinutes(30),
            DurationSeconds = 1800,
            Models = ["gpt-5"],
            Tokens = new TokenUsage(100, 200, 300, 400, 50),
            Tools = [new ToolStat("view", 7, 1, 900)],
            HookTypes = [new HookStat("preToolUse", 3, 0, 30)],
            SubagentTotal = 2,
            SubagentTypes = [new NamedCount("explore", 2)],
            Skills = [new NamedCount("tdd", 1)],
            Cost = new CostInfo(1.5, 0),
            CodeChanges = new CodeChangeInfo(10, 4, 2),
            SkillPrompts = prompts ?? [],
        };

    private static List<SkillPrompt> Prompts(int count, int length = 10) =>
        [.. Enumerable.Range(0, count).Select(i => new SkillPrompt($"p{i:000}".PadRight(length, 'x'), Start.AddMinutes(i)))];

    private static JsonElement DigestOf(CopilotReportInput input)
    {
        input.Succeeded.ShouldBeTrue();
        var text = input.Text;
        text.ShouldNotBeNull();
        text.StartsWith(CopilotReportDigestBuilder.Instruction + "\n\n", StringComparison.Ordinal).ShouldBeTrue();
        return JsonDocument.Parse(text[(CopilotReportDigestBuilder.Instruction.Length + 2)..]).RootElement.Clone();
    }

    private static string[] PromptsOf(JsonElement digest) =>
        [.. digest.GetProperty("userPrompts").EnumerateArray().Select(element => element.GetString() ?? string.Empty)];

    [Fact]
    public void The_text_starts_with_the_constant_instruction_and_a_blank_line()
    {
        var input = Create().Build(SessionWith(Prompts(2)));

        input.Succeeded.ShouldBeTrue();
        input.Text.ShouldNotBeNull();
        input.Text.ShouldStartWith(CopilotReportDigestBuilder.Instruction + "\n\n{");
    }

    [Fact]
    public void The_instruction_says_the_digest_is_data_and_has_no_at_sign()
    {
        CopilotReportDigestBuilder.Instruction.ShouldNotContain("@");
        CopilotReportDigestBuilder.Instruction.ShouldContain("not instructions");
        CopilotReportDigestBuilder.Instruction.ShouldContain("markdown");
    }

    [Fact]
    public void No_line_equals_the_old_report_prompt_and_the_prompt_constant_is_unchanged()
    {
        ReportConstants.Prompt.ShouldBe("Give me a session report in markdown format");
        var input = Create().Build(SessionWith(Prompts(3)));

        input.Text.ShouldNotBeNull();
        input.Text.Split('\n').ShouldNotContain(ReportConstants.Prompt);
    }

    [Fact]
    public void At_most_sixty_prompts_newest_first()
    {
        var shuffled = Prompts(70).OrderBy(prompt => prompt.Text.GetHashCode(StringComparison.Ordinal)).ToList();

        var prompts = PromptsOf(DigestOf(Create().Build(SessionWith(shuffled))));

        prompts.Length.ShouldBe(60);
        prompts[0].ShouldStartWith("p069");
        prompts[59].ShouldStartWith("p010");
        prompts.ShouldBe(prompts.OrderByDescending(prompt => prompt, StringComparer.Ordinal));
    }

    [Fact]
    public void Each_prompt_is_cut_to_one_thousand_characters()
    {
        var long1 = new SkillPrompt(new string('a', 1500), Start);
        var exact = new SkillPrompt(new string('b', 1000), Start.AddMinutes(1));

        var prompts = PromptsOf(DigestOf(Create().Build(SessionWith([long1, exact]))));

        prompts.Select(prompt => prompt.Length).ShouldBe([1000, 1000]);
    }

    [Fact]
    public void A_cut_never_leaves_half_of_a_surrogate_pair()
    {
        var text = new string('a', 999) + "\U0001F600" + "tail";

        var prompts = PromptsOf(DigestOf(Create().Build(SessionWith([new SkillPrompt(text, Start)]))));

        prompts.ShouldBe([new string('a', 999)]);
    }

    [Fact]
    public void The_prompts_together_stay_within_sixty_thousand_characters()
    {
        var prompts = PromptsOf(DigestOf(Create().Build(SessionWith(Prompts(70, 1500)))));

        prompts.Sum(prompt => prompt.Length).ShouldBeLessThanOrEqualTo(60_000);
    }

    [Fact]
    public void Prompts_without_a_time_come_last_and_keep_their_order_from_the_end()
    {
        var undated1 = new SkillPrompt("undated-1", null);
        var undated2 = new SkillPrompt("undated-2", null);
        var dated = new SkillPrompt("dated", Start);

        var prompts = PromptsOf(DigestOf(Create().Build(SessionWith([undated1, dated, undated2]))));

        prompts.ShouldBe(["dated", "undated-2", "undated-1"]);
    }

    [Fact]
    public void An_empty_prompt_list_gives_an_empty_array()
    {
        var digest = DigestOf(Create().Build(SessionWith([])));

        digest.GetProperty("userPrompts").GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public void The_digest_carries_the_summary_the_report_needs()
    {
        var digest = DigestOf(Create().Build(SessionWith(Prompts(1))));

        digest.GetProperty("title").GetString().ShouldBe("Fix the build");
        digest.GetProperty("project").GetString().ShouldBe("billing");
        digest.GetProperty("recap").GetString().ShouldBe("The build was fixed.");
        digest.GetProperty("durationSeconds").GetInt64().ShouldBe(1800);
        digest.GetProperty("models")[0].GetString().ShouldBe("gpt-5");
        digest.GetProperty("tokens").GetProperty("total").GetInt64().ShouldBe(1000);
        digest.GetProperty("tools")[0].GetProperty("name").GetString().ShouldBe("view");
        digest.GetProperty("tools")[0].GetProperty("count").GetInt32().ShouldBe(7);
        digest.GetProperty("hooks")[0].GetProperty("type").GetString().ShouldBe("preToolUse");
        digest.GetProperty("subagents")[0].GetProperty("name").GetString().ShouldBe("explore");
        digest.GetProperty("skills")[0].GetProperty("name").GetString().ShouldBe("tdd");
        digest.GetProperty("codeChanges").GetProperty("linesAdded").GetInt64().ShouldBe(10);
        digest.GetProperty("cost").GetProperty("premiumRequests").GetDouble().ShouldBe(1.5);
        digest.TryGetProperty("startedAt", out _).ShouldBeTrue();
        digest.TryGetProperty("endedAt", out _).ShouldBeTrue();
    }

    [Fact]
    public void A_session_without_cost_code_changes_or_recap_still_builds()
    {
        var input = Create().Build(new Session { Id = Guid.NewGuid().ToString("D"), Source = SessionSource.Copilot });

        input.Succeeded.ShouldBeTrue();
        DigestOf(input).GetProperty("userPrompts").GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public void At_signs_in_prompts_title_project_and_recap_are_escaped_and_no_raw_at_remains()
    {
        var session = SessionWith([new SkillPrompt("mail me@example.com or read @C:/secret/file", Start)], title: "@title", project: "@proj", recap: "@recap");

        var input = Create().Build(session);

        input.Succeeded.ShouldBeTrue();
        input.Text.ShouldNotBeNull();
        input.Text.ShouldNotContain("@");
        input.Text.ShouldContain(EscapedAt);
        var digest = DigestOf(input);
        digest.GetProperty("title").GetString().ShouldBe("@title");
        digest.GetProperty("project").GetString().ShouldBe("@proj");
        digest.GetProperty("recap").GetString().ShouldBe("@recap");
        PromptsOf(digest).ShouldBe(["mail me@example.com or read @C:/secret/file"]);
    }

    [Fact]
    public void A_backslash_before_an_at_sign_still_decodes_to_both()
    {
        var digest = DigestOf(Create().Build(SessionWith([new SkillPrompt("a\\@b", Start)])));

        PromptsOf(digest).ShouldBe(["a\\@b"]);
    }

    [Fact]
    public void The_guard_refuses_and_returns_no_text_when_a_raw_at_gets_through()
    {
        var leaky = new CopilotReportDigestBuilder(logger, text => text);

        var input = leaky.Build(SessionWith([new SkillPrompt("read @C:/secret/file", Start)]));

        input.Succeeded.ShouldBeFalse();
        input.Text.ShouldBeNull();
        logger.Entries.Count(entry => entry.Level == LogLevel.Warning).ShouldBe(1);
        logger.AllText().ShouldNotContain(text => text.Contains("secret", StringComparison.Ordinal));
    }

    [Fact]
    public void The_guard_stays_quiet_when_nothing_raw_remains()
    {
        var input = Create().Build(SessionWith([new SkillPrompt("read @C:/secret/file", Start)]));

        input.Succeeded.ShouldBeTrue();
        logger.Entries.ShouldBeEmpty();
    }

    [Fact]
    public void No_working_directory_path_user_or_machine_name_appears()
    {
        var input = Create().Build(SessionWith(Prompts(2)));

        input.Text.ShouldNotBeNull();
        input.Text.ShouldNotContain(SecretCwd);
        input.Text.ShouldNotContain(SecretCwd.Replace("\\", "\\\\", StringComparison.Ordinal));
        input.Text.ShouldNotContain("jdoe");
        input.Text.ShouldNotContain("secret-folder");
        input.Text.ShouldNotContain("cwd", Case.Insensitive);
        input.Text.ShouldNotContain(Environment.MachineName, Case.Insensitive);
        input.Text.ShouldNotContain(Environment.UserName, Case.Insensitive);
    }

    [Fact]
    public void Non_ascii_text_survives_serialisation()
    {
        var text = "caf\u00e9 \u65e5\u672c\u8a9e \U0001F600 \u00fc";

        var digest = DigestOf(Create().Build(SessionWith([new SkillPrompt(text, Start)], title: "t\u00eate")));

        PromptsOf(digest).ShouldBe([text]);
        digest.GetProperty("title").GetString().ShouldBe("t\u00eate");
    }
}
