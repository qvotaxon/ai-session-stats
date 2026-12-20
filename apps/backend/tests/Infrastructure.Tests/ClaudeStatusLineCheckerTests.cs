using System;
using System.IO.Abstractions.TestingHelpers;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Shouldly;
using SessionInsights.Application.Common;
using SessionInsights.Infrastructure.Claude;
using Xunit;

namespace SessionInsights.Infrastructure.Tests;

public sealed class ClaudeStatusLineCheckerTests
{
    private const string Data = @"C:\Users\example\AppData\Local\SessionInsights";
    private const string App = Data + @"\app";
    private const string Script = App + @"\claude-statusline.ps1";
    private const string ConfigDir = @"C:\Users\example\.claude";
    private const string Settings = ConfigDir + @"\settings.json";
    private const string ScriptText = "Write-Output 'status'";

    private readonly MockFileSystem fs = new();
    private readonly string expectedCommand = $"powershell.exe -NoProfile -ExecutionPolicy Bypass -File \"{Script}\"";

    private static string Sha256(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private IOptions<SessionInsightsOptions> Options(string? dataRoot = Data) =>
        Microsoft.Extensions.Options.Options.Create(new SessionInsightsOptions { DataRoot = dataRoot, ClaudeConfigDir = ConfigDir });

    private ClaudeStatusLineChecker Checker(string baseDirectory = App + @"\", string expectedHash = "")
    {
        var options = Options();
        return new ClaudeStatusLineChecker(fs, options, new InstallLayout(fs, options, baseDirectory),
            new StatusLineExpectation(expectedHash.Length > 0 ? expectedHash : Sha256(ScriptText), string.Empty));
    }

    private void InstallScript(string text = ScriptText) => fs.AddFile(Script, new MockFileData(Encoding.UTF8.GetBytes(text)));

    private void WriteSettings(string json) => fs.AddFile(Settings, new MockFileData(json));

    private static string StatusLineJson(string command, string type = "command") =>
        "{\"statusLine\":{\"type\":" + System.Text.Json.JsonSerializer.Serialize(type)
        + ",\"command\":" + System.Text.Json.JsonSerializer.Serialize(command) + "}}";

    [Fact]
    public void A_matching_script_and_the_documented_command_is_ok()
    {
        InstallScript();
        WriteSettings(StatusLineJson(expectedCommand));

        Checker().Check().Status.ShouldBe(StatusLineStatus.Ok);
    }

    [Fact]
    public void Other_settings_keys_do_not_matter()
    {
        InstallScript();
        WriteSettings("{\"theme\":\"dark\",\"env\":{\"SECRET\":\"x\"},\"statusLine\":{\"type\":\"command\",\"command\":"
            + System.Text.Json.JsonSerializer.Serialize(expectedCommand) + ",\"padding\":0}}");

        Checker().Check().Status.ShouldBe(StatusLineStatus.Ok);
    }

    [Fact]
    public void A_changed_script_is_reported_and_says_it_differs()
    {
        InstallScript("Write-Output 'tampered'");
        WriteSettings(StatusLineJson(expectedCommand));

        var result = Checker().Check();

        result.Status.ShouldBe(StatusLineStatus.ScriptChanged);
        result.Message.ShouldNotBeNull().ShouldContain("differs");
    }

    [Fact]
    public void A_missing_script_counts_as_changed()
    {
        WriteSettings(StatusLineJson(expectedCommand));

        Checker().Check().Status.ShouldBe(StatusLineStatus.ScriptChanged);
    }

    [Fact]
    public void The_expected_hash_is_compared_without_regard_to_letter_case()
    {
        InstallScript();
        WriteSettings(StatusLineJson(expectedCommand));

        Checker(expectedHash: Sha256(ScriptText).ToLowerInvariant()).Check().Status.ShouldBe(StatusLineStatus.Ok);
    }

    [Fact]
    public void A_missing_settings_file_means_no_status_line()
    {
        InstallScript();

        Checker().Check().Status.ShouldBe(StatusLineStatus.StatusLineMissing);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"statusLine\":null}")]
    public void No_statusLine_key_means_no_status_line(string json)
    {
        InstallScript();
        WriteSettings(json);

        Checker().Check().Status.ShouldBe(StatusLineStatus.StatusLineMissing);
    }

    [Fact]
    public void A_statusLine_for_another_script_is_different()
    {
        InstallScript();
        WriteSettings(StatusLineJson("powershell.exe -NoProfile -File \"C:\\Users\\example\\other.ps1\""));

        Checker().Check().Status.ShouldBe(StatusLineStatus.StatusLineDifferent);
    }

    [Fact]
    public void A_command_that_only_starts_with_the_documented_one_is_different()
    {
        InstallScript();
        WriteSettings(StatusLineJson(expectedCommand + " ; other.exe"));

        Checker().Check().Status.ShouldBe(StatusLineStatus.StatusLineDifferent);
    }

    [Fact]
    public void A_command_that_contains_the_documented_one_is_different()
    {
        InstallScript();
        WriteSettings(StatusLineJson("other.exe ; " + expectedCommand));

        Checker().Check().Status.ShouldBe(StatusLineStatus.StatusLineDifferent);
    }

    [Fact]
    public void A_statusLine_that_is_not_of_type_command_is_different()
    {
        InstallScript();
        WriteSettings(StatusLineJson(expectedCommand, type: "text"));

        Checker().Check().Status.ShouldBe(StatusLineStatus.StatusLineDifferent);
    }

    [Theory]
    [InlineData("{\"statusLine\":\"powershell.exe\"}")]
    [InlineData("{\"statusLine\":{\"type\":\"command\"}}")]
    [InlineData("{\"statusLine\":{\"type\":\"command\",\"command\":42}}")]
    [InlineData("{\"statusLine\":{\"command\":\"x\"}}")]
    public void A_statusLine_of_the_wrong_shape_is_different_and_never_throws(string json)
    {
        InstallScript();
        WriteSettings(json);

        Checker().Check().Status.ShouldBe(StatusLineStatus.StatusLineDifferent);
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{\"statusLine\":{},}")]
    [InlineData("{/* comment */\"statusLine\":{}}")]
    public void Invalid_settings_are_a_warning_and_not_a_crash(string json)
    {
        InstallScript();
        WriteSettings(json);

        var result = Checker().Check();

        result.Status.ShouldBe(StatusLineStatus.SettingsUnreadable);
        result.Message.ShouldNotBeNull();
    }

    [Fact]
    public void A_settings_file_that_cannot_be_opened_is_a_warning_and_not_a_crash()
    {
        InstallScript();
        WriteSettings(StatusLineJson(expectedCommand));
        fs.GetFile(Settings).AllowedFileShare = System.IO.FileShare.None;

        Checker().Check().Status.ShouldBe(StatusLineStatus.SettingsUnreadable);
    }

    [Fact]
    public void A_copy_that_is_not_installed_reads_nothing()
    {
        // Run from a build folder: the settings file would be a problem, but it is never looked at.
        fs.AddFile(@"C:\src\bin\claude-statusline.ps1", new MockFileData(ScriptText));
        WriteSettings("{ not json");

        Checker(@"C:\src\bin\").Check().Status.ShouldBe(StatusLineStatus.NotInstalled);
    }

    [Fact]
    public void The_message_never_holds_a_path_or_the_command()
    {
        InstallScript();
        WriteSettings(StatusLineJson("other.exe"));

        var message = Checker().Check().Message.ShouldNotBeNull();

        message.ShouldNotContain("example");
        message.ShouldNotContain("other.exe");
        message.ShouldNotContain("C:\\");
    }

    [Theory]
    [InlineData(App + @"\", true)]
    [InlineData(App, true)]
    [InlineData(@"C:\USERS\example\appdata\local\sessioninsights\APP\", true)]
    [InlineData(Data + @"\app-backup\", false)]
    [InlineData(Data + @"\", false)]
    [InlineData(@"C:\src\apps\backend\src\Web\bin\Release\net10.0\", false)]
    public void Installed_means_running_from_the_app_folder_of_the_data_root(string baseDirectory, bool installed)
    {
        var layout = new InstallLayout(fs, Options(), baseDirectory);

        layout.IsInstalled.ShouldBe(installed);
        layout.ToolsPath.ShouldBe(Data + @"\tools");
    }
}
