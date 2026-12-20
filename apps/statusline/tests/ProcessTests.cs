using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Shouldly;
using Xunit;

namespace SessionInsights.StatusLine.Tests;

// The exe-to-system wiring, which the unit tests replace with fakes: the built apphost run as a real process with redirected
// stdio. Every run is given a scratch data root through SessionInsights__DataRoot (StatusLineProcess takes no run without
// one), so no test can write a real data folder. The fallback to the local application data folder is covered only by
// DataRootRuleTests. Every refusal here uses otherwise valid input, so removing one check shows red.
public sealed class ProcessTests
{
    private const string Valid = "{\"rate_limits\":{\"five_hour\":{\"used_percentage\":10,\"resets_at\":1795000000}}}";

    public static TheoryData<string> Names() => VectorTests.Names();

    [Theory]
    [MemberData(nameof(Names))]
    public void The_process_does_what_the_vector_says_and_prints_nothing(string name)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The apphost is the Windows one.");
        using var root = new TempRoot();
        root.SeedAllowance();
        var vector = VectorTests.Vector(name);
        var expected = VectorTests.Expected(vector);

        var result = StatusLineProcess.Run(StatusLineProcess.BuiltExe, root, VectorTests.InputBytes(vector), VectorTests.Args(vector));

        result.TimedOut.ShouldBeFalse(name);
        result.Output.ShouldBeEmpty(name);
        result.Error.ShouldBeEmpty(name);
        root.Leftovers().ShouldBeEmpty(name);
        if (expected.Refuse)
        {
            result.ExitCode.ShouldNotBe(0, name);
            root.ReadAllowance().ShouldBe(TempRoot.Sentinel, name);
            return;
        }

        result.ExitCode.ShouldBe(0, name);
        VectorTests.AssertWritten(root.ReadAllowance()!, expected, vector, name);
    }

    [Fact]
    public void A_valid_run_writes_into_the_given_data_root_only()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The apphost is the Windows one.");
        using var root = new TempRoot();

        var result = StatusLineProcess.Run(StatusLineProcess.BuiltExe, root, Encoding.UTF8.GetBytes(Valid));

        result.ExitCode.ShouldBe(0);
        File.Exists(root.AllowanceFile).ShouldBeTrue();
        Directory.GetFiles(root.WorkDirectory).ShouldBeEmpty();
    }

    [Fact]
    public void An_existing_file_is_replaced_without_a_temporary_file()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The apphost is the Windows one.");
        using var root = new TempRoot();
        root.SeedAllowance();

        var result = StatusLineProcess.Run(StatusLineProcess.BuiltExe, root, Encoding.UTF8.GetBytes(Valid));

        result.ExitCode.ShouldBe(0);
        root.ReadAllowance().ShouldNotBe(TempRoot.Sentinel);
        using var written = JsonDocument.Parse(root.ReadAllowance()!);
        written.RootElement.GetProperty("fiveHour").GetProperty("usedPercentage").GetDouble().ShouldBe(10);
        root.Leftovers().ShouldBeEmpty();
    }

    [Fact]
    public void Temporary_files_of_other_runs_are_left_alone_and_do_not_block_the_write()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The apphost is the Windows one.");
        using var root = new TempRoot();
        root.SeedAllowance();
        // A run killed by Claude Code leaves its temporary file, named with its own process id. One without an id is not any run's.
        var otherRun = root.AllowanceFile + ".1.tmp";
        var noId = root.AllowanceFile + ".tmp";
        File.WriteAllText(otherRun, "left by another run");
        File.WriteAllText(noId, "belongs to nobody");

        var result = StatusLineProcess.Run(StatusLineProcess.BuiltExe, root, Encoding.UTF8.GetBytes(Valid));

        result.ExitCode.ShouldBe(0);
        File.ReadAllText(otherRun).ShouldBe("left by another run");
        File.ReadAllText(noId).ShouldBe("belongs to nobody");
        root.Leftovers().Order().ToArray().ShouldBe(new[] { noId, otherRun }.Order().ToArray());
    }

    [Fact]
    public void The_file_is_written_as_utf8_without_a_byte_order_mark()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The apphost is the Windows one.");
        using var root = new TempRoot();

        StatusLineProcess.Run(StatusLineProcess.BuiltExe, root, Encoding.UTF8.GetBytes(Valid)).ExitCode.ShouldBe(0);

        File.ReadAllBytes(root.AllowanceFile)[0].ShouldBe((byte)'{');
    }

    [Fact]
    public void A_stdin_that_never_closes_ends_after_the_watchdog_with_exit_code_3_and_no_output()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The apphost is the Windows one.");
        using var root = new TempRoot();
        root.SeedAllowance();
        // Stdin stays open on purpose. 5 s watchdog plus a margin for a slow runner; a run without the watchdog is killed at 15 s.
        var (result, elapsed) = StatusLineProcess.RunWithStdinOpen(StatusLineProcess.BuiltExe, root, TimeSpan.FromSeconds(15));

        result.TimedOut.ShouldBeFalse("The exe did not end by itself.");
        result.ExitCode.ShouldBe(3);
        elapsed.ShouldBeGreaterThan(TimeSpan.FromSeconds(4));
        result.Output.ShouldBeEmpty();
        result.Error.ShouldBeEmpty();
        root.ReadAllowance().ShouldBe(TempRoot.Sentinel);
    }

    [Fact]
    public void A_data_root_that_is_a_file_gives_a_quiet_non_zero_exit_and_leaves_nothing_behind()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The apphost is the Windows one.");
        using var root = new TempRoot();
        File.WriteAllText(root.DataRoot, "not a folder");

        var result = StatusLineProcess.Run(StatusLineProcess.BuiltExe, root, Encoding.UTF8.GetBytes(Valid));

        result.ExitCode.ShouldNotBe(0);
        result.Output.ShouldBeEmpty();
        result.Error.ShouldBeEmpty();
        File.ReadAllText(root.DataRoot).ShouldBe("not a folder");
        Directory.GetFileSystemEntries(Path.GetDirectoryName(root.DataRoot)!).Select(Path.GetFileName).Order().ShouldBe(["cwd", "data"]);
    }

    [Fact]
    public void Runs_at_the_same_time_all_end_and_leave_one_valid_file_and_no_temporary_file()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The apphost is the Windows one.");
        using var root = new TempRoot();
        root.SeedAllowance();

        for (var round = 0; round < 5; round++)
        {
            var results = StatusLineProcess.RunTogether(
                StatusLineProcess.BuiltExe,
                root,
                Enumerable.Range(1, 6).Select(i => Encoding.UTF8.GetBytes("{\"rate_limits\":{\"five_hour\":{\"used_percentage\":" + i + "}}}")).ToArray());

            // Replacing a file that another run is replacing at that moment can fail on Windows. The script has the same race,
            // and the run then fails quietly (exit 1), cleans up its temporary file, and the next status update writes again.
            // So not every run needs to win: at least one does, none hangs, none prints, and the file is never half written.
            results.Select(r => r.TimedOut).ShouldAllBe(timedOut => !timedOut);
            results.Select(r => r.ExitCode).ShouldAllBe(code => code == 0 || code == 1);
            results.Count(r => r.ExitCode == 0).ShouldBeGreaterThan(0);
            results.Select(r => r.Output + r.Error).ShouldAllBe(text => text.Length == 0);
            using var written = JsonDocument.Parse(root.ReadAllowance()!);
            written.RootElement.GetProperty("fiveHour").GetProperty("usedPercentage").GetDouble().ShouldBeInRange(1, 6);
            // A Replace that loses the race can leave the ~RF<hex>.TMP file that Windows makes inside ReplaceFile; it is not one of ours.
            root.Leftovers().Where(f => !Path.GetFileName(f).Contains("~RF", StringComparison.Ordinal)).ShouldBeEmpty();
        }
    }
}
