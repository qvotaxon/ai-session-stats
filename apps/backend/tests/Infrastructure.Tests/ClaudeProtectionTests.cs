using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;
using Shouldly;
using SessionInsights.Application.Common;
using SessionInsights.Infrastructure.Claude;
using Xunit;

namespace SessionInsights.Infrastructure.Tests;

public sealed class ClaudeProtectionTests
{
    private const string Data = @"C:\Users\example\AppData\Local\SessionInsights";
    private const string ConfigDir = @"C:\Users\example\.claude";
    private const string Settings = ConfigDir + @"\settings.json";

    private static readonly string[] Rules =
    [
        "Edit(//c/Users/example/AppData/Local/SessionInsights/app/**)",
        "Edit(//c/Users/example/AppData/Local/SessionInsights/tools/**)",
        "Edit(//c/Users/example/.claude/settings.json)",
    ];

    private readonly MockFileSystem fs = new();

    private ClaudeProtection Protection(string baseDirectory = Data + @"\app\", string dataRoot = Data, string configDir = ConfigDir)
    {
        var options = Microsoft.Extensions.Options.Options.Create(new SessionInsightsOptions { DataRoot = dataRoot, ClaudeConfigDir = configDir });
        return new ClaudeProtection(fs, options, new InstallLayout(fs, options, baseDirectory));
    }

    private void WriteSettings(string json) => fs.AddFile(Settings, new MockFileData(json));

    private JsonNode Current() => JsonNode.Parse(fs.File.ReadAllText(Settings))!;

    private static bool SemanticallyEqual(string a, string b) => JsonNode.DeepEquals(JsonNode.Parse(a), JsonNode.Parse(b));

    [Fact]
    public void Reading_the_state_writes_nothing_and_lists_the_exact_rules()
    {
        WriteSettings("{\"theme\":\"dark\"}");

        var state = Protection().Get();

        state.State.ShouldBe(ClaudeProtectionState.Disabled);
        state.Rules.ShouldBe(Rules);
        fs.File.ReadAllText(Settings).ShouldBe("{\"theme\":\"dark\"}");
        fs.AllFiles.Count().ShouldBe(1);
    }

    [Fact]
    public void Nothing_is_written_when_the_settings_file_is_absent_until_the_opt_in()
    {
        var state = Protection().Get();

        state.State.ShouldBe(ClaudeProtectionState.Disabled);
        fs.File.Exists(Settings).ShouldBeFalse();
    }

    [Fact]
    public void Enabling_keeps_every_other_setting_and_other_deny_rules_in_order()
    {
        const string Original = "{\"theme\":\"dark\",\"env\":{\"A\":\"1\"},\"permissions\":{\"allow\":[\"Bash(ls)\"],\"deny\":[\"Read(./.env)\",\"Bash(rm *)\"],\"defaultMode\":\"plan\"},\"statusLine\":{\"type\":\"command\",\"command\":\"x\"},\"n\":1.50}";
        WriteSettings(Original);

        var state = Protection().Enable();

        state.State.ShouldBe(ClaudeProtectionState.Enabled);
        var json = Current();
        json["theme"]!.GetValue<string>().ShouldBe("dark");
        json["env"]!["A"]!.GetValue<string>().ShouldBe("1");
        json["statusLine"]!["command"]!.GetValue<string>().ShouldBe("x");
        json["permissions"]!["defaultMode"]!.GetValue<string>().ShouldBe("plan");
        json["permissions"]!["allow"]!.AsArray().Select(n => n!.GetValue<string>()).ShouldBe(["Bash(ls)"]);
        json["permissions"]!["deny"]!.AsArray().Select(n => n!.GetValue<string>())
            .ShouldBe(["Read(./.env)", "Bash(rm *)", .. Rules]);
    }

    [Fact]
    public void Enabling_creates_permissions_and_deny_when_missing_and_only_our_rules_are_in_a_new_file()
    {
        Protection().Enable();

        var json = Current();
        json.AsObject().Count.ShouldBe(1);
        json["permissions"]!.AsObject().Count.ShouldBe(1);
        json["permissions"]!["deny"]!.AsArray().Select(n => n!.GetValue<string>()).ShouldBe(Rules);
    }

    [Fact]
    public void Enabling_twice_adds_no_duplicates()
    {
        WriteSettings("{\"permissions\":{\"deny\":[\"" + Rules[1] + "\"]}}");
        var protection = Protection();

        protection.Enable();
        protection.Enable();

        Current()["permissions"]!["deny"]!.AsArray().Select(n => n!.GetValue<string>())
            .Count(rule => rule == Rules[1]).ShouldBe(1);
        Current()["permissions"]!["deny"]!.AsArray().Count.ShouldBe(3);
    }

    [Fact]
    public void A_partial_state_is_reported_and_enabling_completes_it()
    {
        WriteSettings("{\"permissions\":{\"deny\":[\"" + Rules[0] + "\"]}}");
        var protection = Protection();

        protection.Get().State.ShouldBe(ClaudeProtectionState.Partial);
        protection.Enable().State.ShouldBe(ClaudeProtectionState.Enabled);
    }

    [Theory]
    [InlineData("{\"theme\":\"dark\",\"env\":{\"A\":\"1\"}}")]
    [InlineData("{\"permissions\":{\"allow\":[\"Bash(ls)\"]}}")]
    [InlineData("{\"permissions\":{\"deny\":[\"Read(./.env)\",7,null,{\"x\":1}]},\"a\":[1,2,{\"b\":null}]}")]
    public void Removing_restores_a_semantically_equal_document(string original)
    {
        WriteSettings(original);
        var protection = Protection();

        protection.Enable();
        var state = protection.Disable();

        state.State.ShouldBe(ClaudeProtectionState.Disabled);
        SemanticallyEqual(fs.File.ReadAllText(Settings), original).ShouldBeTrue();
    }

    [Fact]
    public void An_empty_deny_list_that_was_there_before_is_pruned_with_what_the_opt_in_created()
    {
        // The one documented difference from the original: the empty list cannot be told from one the opt-in created.
        WriteSettings("{\"permissions\":{\"deny\":[]},\"x\":1}");
        var protection = Protection();

        protection.Enable();
        protection.Disable();

        SemanticallyEqual(fs.File.ReadAllText(Settings), "{\"x\":1}").ShouldBeTrue();
    }

    [Fact]
    public void Removing_is_refused_in_the_partial_state_so_a_rule_the_user_wrote_is_never_deleted()
    {
        const string Original = "{\"permissions\":{\"deny\":[\"" + "Edit(//c/Users/example/.claude/settings.json)" + "\",\"Read(./.env)\"]}}";
        WriteSettings(Original);
        var protection = Protection();

        protection.Get().State.ShouldBe(ClaudeProtectionState.Partial);
        Should.Throw<UnprocessableException>(protection.Disable);

        fs.File.ReadAllText(Settings).ShouldBe(Original);
    }

    [Fact]
    public void The_dialog_data_lists_only_the_rules_that_an_add_would_write()
    {
        WriteSettings("{\"permissions\":{\"deny\":[\"" + Rules[0] + "\"]}}");
        var protection = Protection();

        protection.Get().Missing.ShouldBe([Rules[1], Rules[2]]);

        protection.Enable().Missing.ShouldBeEmpty();
    }

    [Fact]
    public void A_disabled_state_lists_every_rule_as_missing()
    {
        Protection().Get().Missing.ShouldBe(Rules);
    }

    [Fact]
    public void Uninstall_removes_whichever_exact_rules_are_present_and_keeps_everything_else()
    {
        WriteSettings("{\"theme\":\"dark\",\"permissions\":{\"deny\":[\"Read(./.env)\",\"" + Rules[2] + "\",\"" + Rules[0] + "\"]}}");

        Protection().RemoveAllForUninstall();

        SemanticallyEqual(fs.File.ReadAllText(Settings), "{\"theme\":\"dark\",\"permissions\":{\"deny\":[\"Read(./.env)\"]}}").ShouldBeTrue();
    }

    [Fact]
    public void Uninstall_writes_nothing_when_the_file_is_absent_or_holds_none_of_the_rules()
    {
        var protection = Protection();
        protection.RemoveAllForUninstall();
        fs.File.Exists(Settings).ShouldBeFalse();

        const string Original = "{ \"permissions\" : { \"deny\" : [ \"Read(./.env)\" ] } }";
        WriteSettings(Original);
        protection.RemoveAllForUninstall();

        fs.File.ReadAllText(Settings).ShouldBe(Original);
    }

    [Fact]
    public void Uninstall_writes_nothing_when_the_file_is_invalid()
    {
        WriteSettings("{ not json");

        Should.Throw<UnprocessableException>(Protection().RemoveAllForUninstall);

        fs.File.ReadAllText(Settings).ShouldBe("{ not json");
        fs.AllFiles.Count().ShouldBe(1);
    }

    [Fact]
    public void A_folder_that_is_a_junction_or_symbolic_link_makes_it_unavailable()
    {
        fs.AddDirectory(@"C:\elsewhere\app");
        fs.AddDirectory(Data);
        fs.Directory.CreateSymbolicLink(Data + @"\app", @"C:\elsewhere\app");
        WriteSettings("{}");

        var state = Protection().Get();

        state.State.ShouldBe(ClaudeProtectionState.Unavailable);
        state.Reason.ShouldNotBeNull().ShouldContain("link");
        Should.Throw<UnprocessableException>(Protection().Enable);
        fs.File.ReadAllText(Settings).ShouldBe("{}");
    }

    [Fact]
    public void A_parent_folder_that_is_a_link_makes_it_unavailable()
    {
        fs.AddDirectory(@"C:\elsewhere\SessionInsights\app");
        fs.AddDirectory(@"C:\Users\example\AppData\Local");
        fs.Directory.CreateSymbolicLink(Data, @"C:\elsewhere\SessionInsights");

        Protection().Get().State.ShouldBe(ClaudeProtectionState.Unavailable);
    }

    [Fact]
    public void A_settings_folder_or_file_that_is_a_link_makes_it_unavailable()
    {
        fs.AddDirectory(@"C:\elsewhere\claude");
        fs.AddDirectory(@"C:\Users\example");
        fs.Directory.CreateSymbolicLink(ConfigDir, @"C:\elsewhere\claude");

        Protection().Get().State.ShouldBe(ClaudeProtectionState.Unavailable);

        var other = new MockFileSystem();
        other.AddDirectory(ConfigDir);
        other.AddFile(@"C:\elsewhere\settings.json", new MockFileData("{}"));
        other.File.CreateSymbolicLink(Settings, @"C:\elsewhere\settings.json");
        var options = Microsoft.Extensions.Options.Options.Create(new SessionInsightsOptions { DataRoot = Data, ClaudeConfigDir = ConfigDir });
        new ClaudeProtection(other, options, new InstallLayout(other, options, Data + @"\app\")).Get().State
            .ShouldBe(ClaudeProtectionState.Unavailable);
    }

    [Fact]
    public void A_link_does_not_stop_the_uninstaller_from_removing_rules()
    {
        WriteSettings("{\"permissions\":{\"deny\":[\"" + Rules[0] + "\"]}}");
        fs.AddDirectory(@"C:\elsewhere\app");
        fs.Directory.CreateSymbolicLink(Data + @"\app", @"C:\elsewhere\app");

        Protection().RemoveAllForUninstall();

        SemanticallyEqual(fs.File.ReadAllText(Settings), "{}").ShouldBeTrue();
    }

    [Fact]
    public void Removing_leaves_other_deny_rules_and_a_user_added_copy_of_nothing_else()
    {
        WriteSettings("{\"permissions\":{\"deny\":[\"Read(./.env)\"],\"allow\":[\"Bash(ls)\"]}}");
        var protection = Protection();
        protection.Enable();

        protection.Disable();

        var json = Current();
        json["permissions"]!["deny"]!.AsArray().Select(n => n!.GetValue<string>()).ShouldBe(["Read(./.env)"]);
        json["permissions"]!["allow"]!.AsArray().Count.ShouldBe(1);
    }

    [Fact]
    public void Removing_a_new_file_leaves_an_empty_object_and_removing_when_absent_writes_nothing()
    {
        var protection = Protection();
        protection.Disable();
        fs.File.Exists(Settings).ShouldBeFalse();

        protection.Enable();
        protection.Disable();

        fs.File.ReadAllText(Settings).Trim().ShouldBe("{}");
    }

    [Fact]
    public void Removing_without_our_rules_does_not_rewrite_the_file()
    {
        const string Original = "{ \"permissions\" : { \"deny\" : [ \"Read(./.env)\" ] } }";
        WriteSettings(Original);

        Protection().Disable();

        fs.File.ReadAllText(Settings).ShouldBe(Original);
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{\"a\":1,}")]
    [InlineData("{/*c*/\"a\":1}")]
    [InlineData("{\"a\":1,\"a\":2}")]
    [InlineData("{\"permissions\":[]}")]
    [InlineData("{\"permissions\":{\"deny\":\"x\"}}")]
    public void Invalid_or_unexpected_settings_are_never_written(string json)
    {
        WriteSettings(json);
        var protection = Protection();

        Should.Throw<UnprocessableException>(protection.Enable);
        Should.Throw<UnprocessableException>(protection.Disable);

        fs.File.ReadAllText(Settings).ShouldBe(json);
        fs.AllFiles.Count().ShouldBe(1);
        protection.Get().State.ShouldBe(ClaudeProtectionState.Unavailable);
    }

    [Fact]
    public void A_change_made_after_reading_aborts_without_replacing_the_file()
    {
        WriteSettings("{\"a\":1}");
        var protection = Protection();
        var original = fs.File.ReadAllText(Settings);
        fs.File.WriteAllText(Settings, "{\"a\":2}");

        var ex = Should.Throw<ConflictException>(() => protection.Commit(Settings, original, "{\"permissions\":{}}"));

        ex.Code.ShouldBe("settings-changed");
        fs.File.ReadAllText(Settings).ShouldBe("{\"a\":2}");
        fs.AllFiles.Count().ShouldBe(1);
    }

    [Fact]
    public void A_file_created_after_reading_aborts_without_replacing_it()
    {
        var protection = Protection();
        fs.AddDirectory(ConfigDir);
        fs.File.WriteAllText(Settings, "{\"a\":2}");

        Should.Throw<ConflictException>(() => protection.Commit(Settings, null, "{}"));

        fs.File.ReadAllText(Settings).ShouldBe("{\"a\":2}");
        fs.AllFiles.Count().ShouldBe(1);
    }

    [Fact]
    public void A_source_run_is_unavailable_and_nothing_is_written()
    {
        WriteSettings("{}");
        var protection = Protection(baseDirectory: @"C:\src\bin\");

        var state = protection.Get();

        state.State.ShouldBe(ClaudeProtectionState.Unavailable);
        state.Rules.ShouldBeEmpty();
        Should.Throw<UnprocessableException>(protection.Enable);
        fs.File.ReadAllText(Settings).ShouldBe("{}");
    }

    [Theory]
    [InlineData(@"\\server\share\SessionInsights")]
    [InlineData(@"\\?\C:\SessionInsights")]
    [InlineData(@"C:\Users\ex[a]mple\SessionInsights")]
    [InlineData(@"C:\Users\ex*mple\SessionInsights")]
    [InlineData(@"C:\Users\ex?mple\SessionInsights")]
    [InlineData(@"C:\Users\ex{a}mple\SessionInsights")]
    [InlineData(@"C:\Users\ex!mple\SessionInsights")]
    [InlineData(@"C:\Users\ex(a)mple\SessionInsights")]
    public void Paths_that_a_rule_cannot_express_are_refused_and_nothing_is_written(string dataRoot)
    {
        var protection = Protection(baseDirectory: dataRoot + @"\app\", dataRoot: dataRoot);
        fs.AddDirectory(ConfigDir);

        protection.Get().State.ShouldBe(ClaudeProtectionState.Unavailable);
        Should.Throw<UnprocessableException>(protection.Enable);
        fs.File.Exists(Settings).ShouldBeFalse();
    }

    [Fact]
    public void A_config_dir_with_a_glob_character_is_refused()
    {
        var protection = Protection(configDir: @"C:\Users\ex[a]mple\.claude");

        protection.Get().State.ShouldBe(ClaudeProtectionState.Unavailable);
        Should.Throw<UnprocessableException>(protection.Enable);
    }

    [Theory]
    [InlineData(@"C:\Users\x", "//c/Users/x")]
    [InlineData(@"D:\a b\c\", "//d/a b/c")]
    [InlineData(@"c:/already/forward", "//c/already/forward")]
    [InlineData(@"relative\path", null)]
    [InlineData(@"C:relative", null)]
    public void Paths_use_the_form_claude_code_documents(string path, string? expected) =>
        ClaudeProtection.ToRulePath(path).ShouldBe(expected);

    [Fact]
    public void Rules_never_use_write()
    {
        Protection().Get().Rules.ShouldAllBe(rule => rule.StartsWith("Edit(//", System.StringComparison.Ordinal));
    }
}
