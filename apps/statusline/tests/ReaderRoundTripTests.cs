using System;
using System.IO.Abstractions;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;
using SessionInsights.Infrastructure.Sessions;
using Shouldly;
using Xunit;

namespace SessionInsights.StatusLine.Tests;

// What the exe writes is what the server reads: the built apphost runs on a vector, then the server's own ClaudeAllowanceReader
// reads the file it wrote. The reader deserialises case-insensitively into DateTimeOffset and double, so a percentage written as
// text or a time in another format shows as an "error" status here.
public sealed class ReaderRoundTripTests
{
    [Fact]
    public void Both_limits_are_read_as_available_with_the_same_percentages_and_reset_times()
    {
        var dto = RunAndRead("{\"rate_limits\":{\"five_hour\":{\"used_percentage\":3.5,\"resets_at\":1795000000},\"seven_day\":{\"used_percentage\":4,\"resets_at\":\"2026-11-17T10:00:00+02:00\"}}}");

        dto.Status.ShouldBe("available");
        dto.FiveHour.ShouldBe(new ClaudeAllowanceWindow(3.5, DateTimeOffset.Parse("2026-11-18T11:06:40Z")));
        dto.SevenDay.ShouldBe(new ClaudeAllowanceWindow(4, DateTimeOffset.Parse("2026-11-17T08:00:00Z")));
        dto.UpdatedAt.ShouldNotBeNull();
    }

    [Fact]
    public void A_limit_without_a_reset_time_is_read_with_no_reset_time()
    {
        var dto = RunAndRead("{\"rate_limits\":{\"seven_day\":{\"used_percentage\":42}}}");

        dto.Status.ShouldBe("available");
        dto.FiveHour.ShouldBeNull();
        dto.SevenDay.ShouldBe(new ClaudeAllowanceWindow(42, null));
    }

    [Fact]
    public void Input_without_limits_is_read_as_unavailable_not_as_an_error()
    {
        var dto = RunAndRead("{}");

        dto.Status.ShouldBe("unavailable");
    }

    private static ClaudeAllowanceDto RunAndRead(string input)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The apphost is the Windows one.");
        using var root = new TempRoot();
        StatusLineProcess.Run(StatusLineProcess.BuiltExe, root, Encoding.UTF8.GetBytes(input)).ExitCode.ShouldBe(0);

        var reader = new ClaudeAllowanceReader(
            new FileSystem(),
            Options.Create(new SessionInsightsOptions { DataRoot = root.DataRoot }),
            new FixedClock(DateTimeOffset.UtcNow),
            NullLogger<ClaudeAllowanceReader>.Instance);
        return reader.Get();
    }
}
