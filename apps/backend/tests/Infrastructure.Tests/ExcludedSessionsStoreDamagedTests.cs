using System;
using System.IO;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using Microsoft.Extensions.Logging;
using Shouldly;
using SessionInsights.Application.Common;
using SessionInsights.Infrastructure.Sessions;
using Xunit;

namespace SessionInsights.Infrastructure.Tests;

/// <summary>A list that cannot be read is left as it is: it is never treated as empty and never written over (#743).</summary>
public sealed class ExcludedSessionsStoreDamagedTests
{
    private const string Sentinel = "sentinel-user-4f2a";
    private const string Root = $@"C:\Users\{Sentinel}\data";
    private const string ListFile = Root + @"\excluded-sessions.json";

    private readonly MockFileSystem fs = new();
    private readonly ListLogger<ExcludedSessionsStore> logger = new();

    private ExcludedSessionsStore Store() =>
        new(fs, Microsoft.Extensions.Options.Options.Create(new SessionInsightsOptions { DataRoot = Root }), logger);

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("{")]
    [InlineData("[\"a\"")]
    [InlineData("{}")]
    [InlineData("[null]")]
    public void Damaged_file_is_left_as_it_is_and_the_list_cannot_be_used(string content)
    {
        fs.AddFile(ListFile, new MockFileData(content));
        var store = Store();

        var onAdd = Should.Throw<ExcludedSessionsUnreadableException>(() => store.Add("b"));
        var onList = Should.Throw<ExcludedSessionsUnreadableException>(() => store.List());

        store.Contains("b").ShouldBeTrue(); // refused and waiting, so not listed
        fs.File.ReadAllText(ListFile).ShouldBe(content);
        var entry = logger.Entries.ShouldHaveSingleItem();
        entry.Level.ShouldBe(LogLevel.Warning);
        entry.Exception.ShouldBeNull();
        logger.AllText().Append(onAdd.ToString()).Append(onList.ToString())
            .ShouldNotContain(text => text.Contains(Sentinel, StringComparison.Ordinal));
    }

    [Fact]
    public void Id_that_was_refused_while_the_list_was_unreadable_is_recorded_when_it_loads_again()
    {
        fs.AddFile(ListFile, new MockFileData("{"));
        var store = Store();
        Should.Throw<ExcludedSessionsUnreadableException>(() => store.Add("fork"));

        fs.File.WriteAllText(ListFile, """["a"]""");

        store.List().ShouldBe(["a", "fork"], ignoreOrder: true);
        Store().List().ShouldBe(["a", "fork"], ignoreOrder: true);
    }

    [Fact]
    public void Id_that_was_refused_counts_as_excluded_while_the_list_is_unreadable()
    {
        fs.AddFile(ListFile, new MockFileData("{"));
        var store = Store();
        Should.Throw<ExcludedSessionsUnreadableException>(() => store.Add("fork"));

        store.Contains("FORK").ShouldBeTrue();
        store.Contains("other").ShouldBeFalse();
        fs.File.ReadAllText(ListFile).ShouldBe("{");
    }

    [Fact]
    public void First_Contains_after_a_repair_reads_the_list_and_records_the_waiting_ids()
    {
        fs.AddFile(ListFile, new MockFileData("{"));
        var store = Store();
        Should.Throw<ExcludedSessionsUnreadableException>(() => store.Add("fork"));

        fs.File.WriteAllText(ListFile, """["a"]""");

        store.Contains("a").ShouldBeTrue();
        store.Contains("fork").ShouldBeTrue();
        Store().List().ShouldBe(["a", "fork"], ignoreOrder: true);
    }

    [Fact]
    public void First_Contains_after_a_locked_file_is_released_reads_the_list()
    {
        fs.AddFile(ListFile, new MockFileData("""["a"]"""));
        fs.GetFile(ListFile).AllowedFileShare = FileShare.None;
        var store = Store();
        store.Contains("a").ShouldBeFalse();

        fs.GetFile(ListFile).AllowedFileShare = FileShare.ReadWrite | FileShare.Delete;

        store.Contains("a").ShouldBeTrue();
    }

    [Fact]
    public void First_Contains_after_a_damaged_file_is_removed_records_the_waiting_ids()
    {
        fs.AddFile(ListFile, new MockFileData("{"));
        var store = Store();
        Should.Throw<ExcludedSessionsUnreadableException>(() => store.Add("fork"));

        fs.File.Delete(ListFile);

        store.Contains("fork").ShouldBeTrue();
        Store().List().ShouldBe(["fork"]);
    }

    [Fact]
    public void Locked_file_that_is_released_is_read_on_the_next_use()
    {
        fs.AddFile(ListFile, new MockFileData("""["a"]"""));
        fs.GetFile(ListFile).AllowedFileShare = FileShare.None;
        var store = Store();
        Should.Throw<IOException>(() => store.List());

        fs.GetFile(ListFile).AllowedFileShare = FileShare.ReadWrite | FileShare.Delete;

        store.List().ShouldBe(["a"]);
        store.Add("b");
        Store().List().ShouldBe(["a", "b"], ignoreOrder: true);
    }

    [Fact]
    public void Damaged_file_that_is_repaired_is_picked_up()
    {
        fs.AddFile(ListFile, new MockFileData("{"));
        var store = Store();
        Should.Throw<IOException>(() => store.Add("b"));

        fs.File.WriteAllText(ListFile, """["a"]""");
        store.Add("b");

        Store().List().ShouldBe(["a", "b"], ignoreOrder: true);
    }

    [Fact]
    public void Damaged_file_that_is_removed_makes_the_list_usable_again()
    {
        fs.AddFile(ListFile, new MockFileData("{"));
        var store = Store();
        Should.Throw<IOException>(() => store.Add("b"));

        fs.File.Delete(ListFile);
        store.Add("b");

        Store().List().ShouldBe(["b"]);
    }

    [Fact]
    public void File_that_is_damaged_again_after_it_was_removed_is_logged_again()
    {
        fs.AddFile(ListFile, new MockFileData("{"));
        var store = Store();
        fs.File.Delete(ListFile);
        store.List().ShouldBeEmpty();

        fs.File.WriteAllText(ListFile, "{");
        Should.Throw<ExcludedSessionsUnreadableException>(() => store.List());

        logger.Entries.Count.ShouldBe(2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void File_that_is_missing_at_start_and_there_later_is_not_written_over(bool listFirst)
    {
        var store = Store();
        fs.AddFile(ListFile, new MockFileData("""["a"]"""));

        if (listFirst)
        {
            store.List().ShouldBe(["a"]);
        }

        store.Add("b");

        Store().List().ShouldBe(["a", "b"], ignoreOrder: true);
    }

    [Fact]
    public void Write_that_fails_at_the_temporary_file_leaves_the_old_list()
    {
        fs.AddFile(ListFile, new MockFileData("""["a"]"""));
        fs.AddFile(ListFile + ".tmp", new MockFileData("") { AllowedFileShare = FileShare.None });
        var store = Store();

        Should.Throw<IOException>(() => store.Add("b"));

        fs.File.ReadAllText(ListFile).ShouldBe("""["a"]""");
        store.Contains("b").ShouldBeFalse();
    }
}
