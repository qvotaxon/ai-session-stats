using System;
using System.IO;
using System.Text;
using Shouldly;
using Xunit;

namespace SessionInsights.StatusLine.Tests;

// The refusals that are not about the content of the input: arguments and size. Each uses otherwise valid input, so
// removing one check turns its test red.
public sealed class HookHostTests
{
    private const string Valid = "{\"rate_limits\":{\"five_hour\":{\"used_percentage\":10}}}";

    [Fact]
    public void A_run_with_an_argument_is_refused_before_stdin_is_read()
    {
        var files = new RecordingFiles();

        var exitCode = HookHost.Run(["extra"], new UnreadableStream(), _ => Hook.DataRoot, () => "unused", new FixedClock(Hook.Now), files, 1);

        exitCode.ShouldBe(2);
        files.Operations.ShouldBeEmpty();
    }

    [Fact]
    public void Valid_input_of_exactly_one_mebibyte_is_accepted()
    {
        var (exitCode, files) = Hook.Run(Pad(AllowanceInput.MaxBytes));

        exitCode.ShouldBe(0);
        files.Files.ShouldContainKey(Hook.AllowancePath);
    }

    [Fact]
    public void Valid_input_of_one_byte_over_a_mebibyte_is_refused()
    {
        var (exitCode, files) = Hook.Run(Pad(AllowanceInput.MaxBytes + 1));

        exitCode.ShouldNotBe(0);
        files.Operations.ShouldBeEmpty();
    }

    [Fact]
    public void Reading_stops_soon_after_the_cap_instead_of_taking_all_of_a_huge_input()
    {
        var huge = new CountingStream(10 * 1024 * 1024);
        var files = new RecordingFiles();

        var exitCode = HookHost.Run([], huge, _ => Hook.DataRoot, () => "unused", new FixedClock(Hook.Now), files, 1);

        exitCode.ShouldNotBe(0);
        huge.BytesRead.ShouldBeLessThan(2 * 1024 * 1024);
    }

    [Fact]
    public void A_failing_file_operation_gives_a_quiet_non_zero_exit()
    {
        var files = new RecordingFiles { FailOn = "CreateDirectory" };

        var exitCode = HookHost.Run([], new MemoryStream(Encoding.UTF8.GetBytes(Valid)), _ => Hook.DataRoot, () => "unused", new FixedClock(Hook.Now), files, 1);

        exitCode.ShouldBe(1);
    }

    [Fact]
    public void The_data_root_comes_from_the_variable_and_the_name_is_the_one_the_server_reads()
    {
        Hook.Variable.ShouldBe("SessionInsights__DataRoot");
        AllowanceFile.Name.ShouldBe("claude-allowance.json");
    }

    private static byte[] Pad(int totalBytes)
    {
        var bytes = new byte[totalBytes];
        Array.Fill(bytes, (byte)' ');
        var json = Encoding.UTF8.GetBytes(Valid);
        Array.Copy(json, 0, bytes, 0, json.Length);
        return bytes;
    }
}
