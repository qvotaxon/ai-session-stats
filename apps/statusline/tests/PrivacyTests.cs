using System.Linq;
using System.Text.Json;
using Shouldly;
using Xunit;

namespace SessionInsights.StatusLine.Tests;

// ADR-0017: the hook receives the session id, the working folder and the transcript path, and none of it may reach the file.
public sealed class PrivacyTests
{
    [Fact]
    public void Only_rate_limits_reach_the_file()
    {
        const string input = """
            {"session_id":"MARK-SESSION","cwd":"MARK-CWD","transcript_path":"MARK-TRANSCRIPT",
             "model":{"id":"MARK-MODEL","display_name":"MARK-NAME"},"workspace":{"current_dir":"MARK-WORKSPACE","project_dir":"MARK-PROJECT"},
             "rate_limits":{"five_hour":{"used_percentage":3,"resets_at":1795000000,"label":"MARK-LIMIT"},
                            "seven_day":{"used_percentage":4,"resets_at":"2026-11-17T10:00:00+02:00","label":"MARK-LIMIT"},
                            "other":{"used_percentage":5,"label":"MARK-OTHER"}},
             "mark":"MARK-TOP"}
            """;

        var (exitCode, files) = Hook.Run(input);

        exitCode.ShouldBe(0);
        var text = files.Files[Hook.AllowancePath];
        text.ShouldNotContain("MARK");
        using var document = JsonDocument.Parse(text);
        document.RootElement.EnumerateObject().Select(p => p.Name).ShouldBe(["updatedAt", "fiveHour", "sevenDay"]);
        document.RootElement.GetProperty("fiveHour").EnumerateObject().Select(p => p.Name).ShouldBe(["usedPercentage", "resetsAt"]);
        document.RootElement.GetProperty("sevenDay").EnumerateObject().Select(p => p.Name).ShouldBe(["usedPercentage", "resetsAt"]);
    }
}
