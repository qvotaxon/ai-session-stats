using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using SessionInsights.Domain.Reports;
using SessionInsights.Domain.Sessions;
using SessionInsights.Infrastructure.Reports;
using SessionInsights.Infrastructure.Sessions;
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

    private static Session SessionWith(IReadOnlyList<SkillPrompt>? prompts = null, string title = "Fix the build", string? project = "billing", string? recap = "The build was fixed.", IReadOnlyList<GuardItem>? guards = null, PermissionDenialSplit? split = null) =>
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
            Guards = guards ?? [],
            PermissionDenialsByDecider = split,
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
    public void Build_keeps_the_permission_denial_split_out_of_the_digest()
    {
        var session = SessionWith(
            Prompts(1),
            guards: [new GuardItem(GuardKind.PermissionDenial, "powershell", 1)],
            split: new PermissionDenialSplit(1, 2, 3));

        var digest = DigestOf(Create().Build(session));

        digest.EnumerateObject().Select(property => property.Name).ShouldBe(
            ["title", "project", "startedAt", "endedAt", "durationSeconds", "models", "tokens", "tools", "hooks", "subagents", "skills", "codeChanges", "cost", "recap", "userPrompts"]);
    }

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

    private static string TextOf(CopilotReportInput input)
    {
        input.Succeeded.ShouldBeTrue();
        input.Text.ShouldNotBeNull();
        return input.Text;
    }

    [Fact]
    public void The_instruction_says_that_non_ascii_characters_are_written_as_unicode_escapes()
    {
        CopilotReportDigestBuilder.Instruction.ShouldContain("non-ASCII characters in the digest are written as JSON unicode escapes");
        CopilotReportDigestBuilder.Instruction.ShouldContain("characters they stand for");
        CopilotReportDigestBuilder.Instruction.ShouldNotContain("\\");
        CopilotReportDigestBuilder.Instruction.All(character => character <= 0x7F).ShouldBeTrue();
    }

    [Theory]
    [InlineData("\uFF20", "uff20")]
    [InlineData("\uFE6B", "ufe6b")]
    public void A_look_alike_of_the_at_sign_is_written_as_an_escape_and_the_text_is_pure_ascii(string lookAlike, string escape)
    {
        var prompt = $"read {lookAlike}C:/secret/file";

        var input = Create().Build(SessionWith([new SkillPrompt(prompt, Start)], title: $"{lookAlike}title"));

        var text = TextOf(input);
        text.ShouldContain("\\" + escape);
        text.ShouldNotContain(lookAlike);
        text.ShouldNotContain("@");
        text.All(character => character <= 0x7F).ShouldBeTrue();
        PromptsOf(DigestOf(input)).ShouldBe([prompt]);
    }

    [Fact]
    public void Accents_quotes_dashes_cjk_and_emoji_are_escaped_and_round_trip()
    {
        string[] samples = ["caf\u00e9 na\u00efve \u00eb", "\u201csmart\u201d \u2018q\u2019", "a \u2014 b", "\u65e5\u672c\u8a9e", "\U0001F600"];
        var prompts = samples.Select((sample, index) => new SkillPrompt(sample, Start.AddMinutes(index))).ToList();

        var input = Create().Build(SessionWith(prompts, title: "t\u00eate", recap: "r\u00e9cap \U0001F600"));

        var text = TextOf(input);
        text.All(character => character <= 0x7F).ShouldBeTrue();
        text.ShouldContain("\\" + "ud83d" + "\\" + "ude00");
        var digest = DigestOf(input);
        PromptsOf(digest).ShouldBe(samples.Reverse());
        digest.GetProperty("title").GetString().ShouldBe("t\u00eate");
        digest.GetProperty("recap").GetString().ShouldBe("r\u00e9cap \U0001F600");
    }

    [Fact]
    public void Code_characters_stay_unescaped_so_code_prompts_do_not_grow()
    {
        const string code = "if (a < b && c > d) { x[0] = 'y' + z; } // = /";

        var text = TextOf(Create().Build(SessionWith([new SkillPrompt(code, Start)])));

        text.ShouldContain(code);
    }

    [Fact]
    public void The_guard_refuses_when_the_escape_lets_a_non_ascii_character_through()
    {
        var atOnly = new CopilotReportDigestBuilder(logger, json => json.Replace("@", "\\" + "u0040", StringComparison.Ordinal));

        var input = atOnly.Build(SessionWith([new SkillPrompt("read \uFF20C:/secret/file", Start)]));

        input.Succeeded.ShouldBeFalse();
        input.Text.ShouldBeNull();
        logger.Entries.Count(entry => entry.Level == LogLevel.Warning).ShouldBe(1);
        logger.AllText().ShouldNotContain(text => text.Contains("secret", StringComparison.Ordinal));
    }

    [Fact]
    public void The_guard_refuses_when_only_a_raw_at_gets_through_and_accepts_the_real_escape()
    {
        var passesAt = new CopilotReportDigestBuilder(logger, text => CopilotLockdown.EscapeForCli(text).Replace("\\" + "u0040", "@", StringComparison.Ordinal));

        passesAt.Build(SessionWith([new SkillPrompt("read @x", Start)])).Succeeded.ShouldBeFalse();
        Create().Build(SessionWith([new SkillPrompt("read @x", Start)])).Succeeded.ShouldBeTrue();
    }

    // The escaped size of a string without quotes or backslashes: one per ASCII character, six per other UTF-16 code unit.
    private static int EscapedSize(string text) => text.Sum(character => character <= 0x7F ? 1 : 6);

    [Fact]
    public void The_cap_is_measured_on_the_escaped_size_newest_first()
    {
        var prompts = Enumerable.Range(0, 60)
            .Select(i => new SkillPrompt($"p{i:000}".PadRight(1000, '\u65e5'), Start.AddMinutes(i)))
            .ToList();

        var selected = PromptsOf(DigestOf(Create().Build(SessionWith(prompts))));

        selected.Length.ShouldBeLessThan(60);
        selected.Length.ShouldBeGreaterThan(0);
        selected.Sum(EscapedSize).ShouldBeLessThanOrEqualTo(60_000);
        selected.Select(prompt => prompt[..4]).ShouldBe(Enumerable.Range(0, selected.Length).Select(i => $"p{59 - i:000}"));
        (selected.Sum(EscapedSize) + EscapedSize(prompts[59 - selected.Length].Text)).ShouldBeGreaterThan(60_000);
    }

    [Fact]
    public void A_plain_ascii_session_still_includes_sixty_prompts_of_one_thousand_characters()
    {
        var prompts = Enumerable.Range(0, 70)
            .Select(i => new SkillPrompt($"p{i:000}".PadRight(1000, 'x'), Start.AddMinutes(i)))
            .ToList();

        var selected = PromptsOf(DigestOf(Create().Build(SessionWith(prompts))));

        selected.Length.ShouldBe(60);
        selected.ShouldAllBe(prompt => prompt.Length == 1000);
    }

    // Every character that ends a line in some reader: LF, CR, NEL, line separator, paragraph separator.
    private const string LineBreaks = "\n\r\u0085\u2028\u2029";

    private static void AssertInstructionBlankLineAndOneJsonLine(string text)
    {
        CopilotReportDigestBuilder.Instruction.ShouldNotContain("\n");
        CopilotReportDigestBuilder.Instruction.ShouldNotContain("\r");
        var parts = text.Split('\n');
        parts.Length.ShouldBe(3);
        parts[0].ShouldBe(CopilotReportDigestBuilder.Instruction);
        parts[1].ShouldBeEmpty();
        var json = parts[2];
        text.ShouldBe(CopilotReportDigestBuilder.Instruction + "\n\n" + json);
        json.ShouldStartWith("{");
        json.ShouldNotContain("\n");
        json.ShouldNotContain("\r");
        json.ShouldNotContain("\u0085");
        json.ShouldNotContain("\u2028");
        json.ShouldNotContain("\u2029");
        using var document = JsonDocument.Parse(json);
        document.RootElement.ValueKind.ShouldBe(JsonValueKind.Object);
    }

    [Fact]
    public void The_text_is_the_instruction_a_blank_line_and_one_json_object_line()
    {
        var input = Create().Build(SessionWith(Prompts(3)));

        AssertInstructionBlankLineAndOneJsonLine(TextOf(input));
    }

    [Fact]
    public void Line_breaks_in_the_prompts_title_project_and_recap_never_split_the_json_line()
    {
        var hostile = $"a{LineBreaks}b";
        var input = Create().Build(SessionWith(
            [new SkillPrompt(hostile, Start), new SkillPrompt(LineBreaks, Start.AddMinutes(1))],
            title: hostile,
            project: hostile,
            recap: hostile));

        AssertInstructionBlankLineAndOneJsonLine(TextOf(input));
        var digest = DigestOf(input);
        digest.GetProperty("title").GetString().ShouldBe(hostile);
        digest.GetProperty("project").GetString().ShouldBe(hostile);
        digest.GetProperty("recap").GetString().ShouldBe(hostile);
        PromptsOf(digest).ShouldBe([LineBreaks, hostile]);
    }

    public enum Field
    {
        Prompt,
        Title,
        Project,
        Recap,
    }

    [Theory]
    [InlineData(Field.Prompt, "\uff20", "uff20")]
    [InlineData(Field.Title, "\uff20", "uff20")]
    [InlineData(Field.Project, "\uff20", "uff20")]
    [InlineData(Field.Recap, "\uff20", "uff20")]
    [InlineData(Field.Prompt, "\ufe6b", "ufe6b")]
    [InlineData(Field.Title, "\ufe6b", "ufe6b")]
    [InlineData(Field.Project, "\ufe6b", "ufe6b")]
    [InlineData(Field.Recap, "\ufe6b", "ufe6b")]
    public void A_look_alike_in_any_field_reaches_the_text_only_as_an_escape(Field field, string lookAlike, string escape)
    {
        var value = $"read {lookAlike}C:/secret/file";
        var session = field switch
        {
            Field.Prompt => SessionWith([new SkillPrompt(value, Start)]),
            Field.Title => SessionWith(title: value),
            Field.Project => SessionWith(project: value),
            _ => SessionWith(recap: value),
        };

        var input = Create().Build(session);

        var text = TextOf(input);
        text.ShouldContain("\\" + escape + "C:/secret/file");
        text.ShouldNotContain(lookAlike);
        text.ShouldNotContain("@");
        text.All(character => character <= 0x7F).ShouldBeTrue();
        var digest = DigestOf(input);
        var back = field switch
        {
            Field.Prompt => PromptsOf(digest).Single(),
            Field.Title => digest.GetProperty("title").GetString(),
            Field.Project => digest.GetProperty("project").GetString(),
            _ => digest.GetProperty("recap").GetString(),
        };
        back.ShouldBe(value);
    }
}
