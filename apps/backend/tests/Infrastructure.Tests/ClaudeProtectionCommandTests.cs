using System.IO;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using System.Text.Json.Nodes;
using Shouldly;
using SessionInsights.Application.Common;
using SessionInsights.Infrastructure.Claude;
using SessionInsights.Infrastructure.Common;
using Xunit;

namespace SessionInsights.Infrastructure.Tests;

public sealed class ClaudeProtectionCommandTests
{
    private const string Data = @"C:\Users\example\AppData\Local\SessionInsights";
    private const string ConfigDir = @"C:\Users\example\.claude";
    private const string Settings = ConfigDir + @"\settings.json";
    private const string AppRule = "Edit(//c/Users/example/AppData/Local/SessionInsights/app/**)";
    private const string ToolsRule = "Edit(//c/Users/example/AppData/Local/SessionInsights/tools/**)";
    private const string SettingsRule = "Edit(//c/Users/example/.claude/settings.json)";

    private readonly MockFileSystem fs = new();
    private readonly StringWriter output = new();

    private int Run(string baseDirectory = Data + @"\app\") =>
        ClaudeProtectionCommand.Run(fs, new SessionInsightsOptions { DataRoot = Data, ClaudeConfigDir = ConfigDir }, baseDirectory, output);

    [Fact]
    public void The_flag_is_the_documented_one() => ClaudeProtectionCommand.Flag.ShouldBe("--remove-claude-protection");

    [Fact]
    public void Removes_exactly_our_rules_and_exits_with_zero()
    {
        fs.AddFile(Settings, new MockFileData(
            "{\"theme\":\"dark\",\"permissions\":{\"deny\":[\"Read(./.env)\",\"" + AppRule + "\",\"" + ToolsRule + "\",\"" + SettingsRule + "\"]}}"));

        Run().ShouldBe(ClaudeProtectionCommand.Done);

        var json = JsonNode.Parse(fs.File.ReadAllText(Settings))!;
        json["theme"]!.GetValue<string>().ShouldBe("dark");
        json["permissions"]!["deny"]!.AsArray().Select(n => n!.GetValue<string>()).ShouldBe(["Read(./.env)"]);
    }

    [Fact]
    public void Succeeds_without_a_settings_file_and_writes_nothing()
    {
        Run().ShouldBe(ClaudeProtectionCommand.Done);

        fs.AllFiles.ShouldBeEmpty();
    }

    [Fact]
    public void Skips_a_copy_that_is_not_installed_and_leaves_the_file_alone()
    {
        var original = "{\"permissions\":{\"deny\":[\"" + AppRule + "\"]}}";
        fs.AddFile(Settings, new MockFileData(original));

        Run(@"C:\src\bin\").ShouldBe(ClaudeProtectionCommand.Done);

        fs.File.ReadAllText(Settings).ShouldBe(original);
        output.ToString().ShouldContain("skipped");
    }

    [Fact]
    public void Writes_nothing_and_fails_cleanly_when_the_file_is_invalid()
    {
        fs.AddFile(Settings, new MockFileData("{ not json"));

        Run().ShouldBe(ClaudeProtectionCommand.NotRemoved);

        fs.File.ReadAllText(Settings).ShouldBe("{ not json");
        fs.AllFiles.Count().ShouldBe(1);
    }

    [Fact]
    public void Fails_cleanly_when_the_file_cannot_be_opened()
    {
        fs.AddFile(Settings, new MockFileData("{}"));
        fs.GetFile(Settings).AllowedFileShare = FileShare.None;

        Run().ShouldBe(ClaudeProtectionCommand.NotRemoved);
    }

    [Fact]
    public void Its_output_never_names_a_path_or_a_user()
    {
        fs.AddFile(Settings, new MockFileData("{ not json"));
        Run();
        Run(@"C:\src\bin\");
        fs.File.WriteAllText(Settings, "{\"permissions\":{\"deny\":[\"" + AppRule + "\"]}}");
        Run();

        var text = output.ToString();
        text.ShouldNotContain("example");
        text.ShouldNotContain("C:\\");
        text.ShouldNotContain("//c/");
    }

    [Fact]
    public void Refused_PrintsFixedTextNoPathAndReturnsNotRemoved()
    {
        ClaudeProtectionCommand.Refused(output).ShouldBe(ClaudeProtectionCommand.NotRemoved);

        output.ToString().ShouldBe(ClaudeProtectionCommand.RefusedText + System.Environment.NewLine);
        output.ToString().ShouldNotContain(@":\");
        output.ToString().ShouldNotContain("Claude" + "Root");
    }

    [Theory]
    [InlineData("ClaudeConfigDir", true)]
    [InlineData("CLAUDE_CONFIG_DIR", true)]
    [InlineData("ClaudeRoot", false)]
    [InlineData("CopilotRoot", false)]
    [InlineData("CopilotHome", false)]
    [InlineData("COPILOT_HOME", false)]
    [InlineData("SomeFutureFolder", true)]
    public void BlocksUninstall_EachOptionName(string option, bool blocks) =>
        ClaudeProtectionCommand.BlocksUninstall([new OwnFolderFailure(option, "other-owner")]).ShouldBe(blocks);

    [Fact]
    public void BlocksUninstall_CopilotRefusedAndClaudeRefused_Blocks() =>
        ClaudeProtectionCommand.BlocksUninstall(
            [new OwnFolderFailure("COPILOT_HOME", "other-owner"), new OwnFolderFailure("ClaudeConfigDir", "not-local")]).ShouldBeTrue();

    [Fact]
    public void BlocksUninstall_NoFailure_DoesNotBlock() =>
        ClaudeProtectionCommand.BlocksUninstall([]).ShouldBeFalse();
}
