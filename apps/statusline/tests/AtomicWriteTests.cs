using System;
using System.IO;
using Shouldly;
using Xunit;

namespace SessionInsights.StatusLine.Tests;

// The write is atomic like the script's: the text goes to <file>.<pid>.tmp, then replaces the file or moves into place.
public sealed class AtomicWriteTests
{
    private const int ProcessId = 4242;
    private static readonly string Target = Path.Combine(Hook.DataRoot, "claude-allowance.json");
    private static readonly string Temporary = Target + ".4242.tmp";

    [Fact]
    public void A_new_file_is_written_to_a_temporary_file_with_the_process_id_then_moved()
    {
        var files = new RecordingFiles();

        AllowanceFile.Write(Hook.DataRoot, "{}", ProcessId, files).ShouldBeTrue();

        files.Operations.ShouldBe(
            [$"CreateDirectory {Hook.DataRoot}", $"WriteAllText {Temporary}", $"Move {Temporary} -> {Target}"]);
        files.Files.ShouldBe(new System.Collections.Generic.Dictionary<string, string> { [Target] = "{}" });
    }

    [Fact]
    public void An_existing_file_is_replaced_never_written_in_place()
    {
        var files = new RecordingFiles();
        files.Files[Target] = "old";

        AllowanceFile.Write(Hook.DataRoot, "{}", ProcessId, files).ShouldBeTrue();

        files.Operations.ShouldBe(
            [$"CreateDirectory {Hook.DataRoot}", $"WriteAllText {Temporary}", $"Replace {Temporary} -> {Target}"]);
        files.Files[Target].ShouldBe("{}");
    }

    [Fact]
    public void The_temporary_name_carries_the_process_id()
    {
        var files = new RecordingFiles();

        AllowanceFile.Write(Hook.DataRoot, "{}", 7, files);

        files.Operations.ShouldContain($"WriteAllText {Target}.7.tmp");
    }

    [Theory]
    [InlineData("WriteAllText")]
    [InlineData("Replace")]
    [InlineData("Move")]
    public void A_handled_failure_deletes_the_temporary_file_and_leaves_the_target_alone(string failingOperation)
    {
        // Move only runs when there is no file yet, Replace only when there is one.
        var files = new RecordingFiles { FailOn = failingOperation };
        if (failingOperation != "Move")
        {
            files.Files[Target] = "old";
        }

        AllowanceFile.Write(Hook.DataRoot, "{}", ProcessId, files).ShouldBeFalse();

        files.Files.ShouldNotContainKey(Temporary);
        files.Files.ContainsKey(Target).ShouldBe(failingOperation != "Move");
        if (failingOperation != "Move")
        {
            files.Files[Target].ShouldBe("old");
        }
    }

    [Fact]
    public void A_temporary_file_of_another_run_is_left_alone_and_does_not_block()
    {
        var files = new RecordingFiles();
        var stale = Target + ".1111.tmp";
        files.Files[stale] = "stale";

        AllowanceFile.Write(Hook.DataRoot, "{}", ProcessId, files).ShouldBeTrue();

        files.Files[stale].ShouldBe("stale");
        files.Files[Target].ShouldBe("{}");
    }

    [Fact]
    public void The_real_file_operations_write_a_file_without_a_byte_order_mark_and_leave_no_temporary_file()
    {
        var root = Path.Combine(Path.GetTempPath(), "si-statusline-" + Guid.NewGuid().ToString("N"));
        try
        {
            var files = new DiskAllowanceFiles();
            AllowanceFile.Write(root, "{\"a\":1}", Environment.ProcessId, files).ShouldBeTrue();
            AllowanceFile.Write(root, "{\"a\":2}", Environment.ProcessId, files).ShouldBeTrue();

            var bytes = File.ReadAllBytes(Path.Combine(root, "claude-allowance.json"));
            System.Text.Encoding.UTF8.GetString(bytes).ShouldBe("{\"a\":2}");
            bytes[0].ShouldBe((byte)'{');
            Directory.GetFiles(root, "*.tmp").ShouldBeEmpty();
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }
}
