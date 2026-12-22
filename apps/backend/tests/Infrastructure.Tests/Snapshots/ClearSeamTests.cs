using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Snapshots;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.Snapshots.StoreFixture;

namespace SessionInsights.Infrastructure.Tests.Snapshots;

/// <summary>The seams of the store that the Clear flow builds on (issue #552, step 1): the instant, the marker, the strict check and the pause.</summary>
public sealed class ClearSeamTests
{
    private readonly StoreFixture fx = new();

    private string TempMarkerPath => fx.MarkerPath + ".tmp";

    private async Task<ClearMarkerRead> ReadMarkerAsync()
    {
        ClearMarkerRead? read = null;
        await fx.Store.RunExclusiveAsync(steps => read = steps.ReadClearMarker(), CancellationToken.None);
        return read!;
    }

    private Task WriteMarkerAsync(DateTimeOffset at) =>
        fx.Store.RunExclusiveAsync(steps => steps.WriteClearMarker(at), CancellationToken.None);

    [Theory]
    [InlineData(0L, 0)]
    [InlineData(1L, 1)]
    [InlineData(9_999L, 1)]
    [InlineData(10_000L, 1)]
    [InlineData(10_001L, 2)]
    public void ClearInstant_CeiledToNextMillisecond(long extraTicks, int expectedMilliseconds)
    {
        var whole = new DateTimeOffset(2026, 12, 22, 10, 0, 0, 123, TimeSpan.Zero);

        var ceiled = ClearInstant.CeilToMillisecond(whole.AddTicks(extraTicks));

        ceiled.ShouldBe(whole.AddMilliseconds(expectedMilliseconds));
    }

    [Fact]
    public async Task Store_BatchBuiltAtClearInstant_Refused()
    {
        await fx.GrantAsync();
        await fx.Store.ClearAsync(Built, CancellationToken.None);

        (await fx.UpsertAsync([fx.Slice("a", Day(12, 20))], [], Built)).ShouldBe(SnapshotStoreResult.BatchBuiltBeforeClear);

        // The control: a batch built after the Clear instant is written.
        (await fx.UpsertAsync([fx.Slice("a", Day(12, 20))], [], Built.AddMilliseconds(1))).ShouldBe(SnapshotStoreResult.Written);
        fx.Stored("2026-12").Count.ShouldBe(1);
    }

    [Fact]
    public async Task Store_ClearMarkerPresent_UpsertRefusedClearPending()
    {
        await fx.GrantAsync();
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20)));
        fx.Stored("2026-12").Count.ShouldBe(1);
        fx.Fs.File.WriteAllText(fx.MarkerPath, "x");
        var newRow = fx.Slice("b", Day(12, 21), session: "s2");

        (await fx.UpsertAsync(newRow)).ShouldBe(SnapshotStoreResult.ClearPending);

        fx.Stored("2026-12").Count.ShouldBe(1);

        // The control: without the marker the same batch is written.
        fx.Fs.File.Delete(fx.MarkerPath);
        (await fx.UpsertAsync(newRow)).ShouldBe(SnapshotStoreResult.Written);
        fx.Stored("2026-12").Count.ShouldBe(2);
    }

    [Fact]
    public async Task Store_ClearMarkerPresent_RecoverRefused_JournalKept()
    {
        await fx.GrantAsync();
        var monthPath = fx.MonthPath("2026-12");
        fx.Hooked!.BeforeMove = (_, destination) =>
        {
            if (destination == monthPath)
            {
                throw new IOException("Killed before the month file moved.");
            }
        };
        await Should.ThrowAsync<IOException>(() => fx.UpsertAsync(fx.Slice("a", Day(12, 20))));
        fx.Hooked.BeforeMove = null;
        fx.Fs.File.Exists(fx.JournalPath).ShouldBeTrue();
        fx.Stored("2026-12").ShouldBeEmpty();
        fx.Fs.File.WriteAllText(fx.MarkerPath, "x");

        (await fx.Store.RecoverAsync(CancellationToken.None)).ShouldBe(SnapshotStoreResult.ClearPending);

        fx.Fs.File.Exists(fx.JournalPath).ShouldBeTrue();
        fx.Stored("2026-12").ShouldBeEmpty();

        // The control: without the marker recovery rolls the journal forward.
        fx.Fs.File.Delete(fx.MarkerPath);
        (await fx.Store.RecoverAsync(CancellationToken.None)).ShouldBe(SnapshotStoreResult.Written);
        fx.Fs.File.Exists(fx.JournalPath).ShouldBeFalse();
        fx.Stored("2026-12").Count.ShouldBe(1);
    }

    [Fact]
    public async Task ClearMarker_WrittenFlushedReplaced_HoldsTimeOnly()
    {
        var first = new DateTimeOffset(2026, 12, 22, 10, 0, 0, 123, TimeSpan.Zero);
        var second = first.AddMinutes(5);
        await WriteMarkerAsync(first);
        fx.Fs.File.Exists(fx.MarkerPath).ShouldBeTrue();
        var moves = new List<(string Source, string Destination, string Text, string? DestinationText)>();
        fx.Hooked!.BeforeMove = (source, destination) =>
            moves.Add((source, destination, fx.Fs.File.ReadAllText(source), fx.Fs.File.Exists(destination) ? fx.Fs.File.ReadAllText(destination) : null));

        await WriteMarkerAsync(second);

        // Temp (in the data root, complete before the move), then a replace of the earlier marker.
        var move = moves.ShouldHaveSingleItem();
        move.Source.ShouldBe(TempMarkerPath);
        move.Destination.ShouldBe(fx.MarkerPath);
        JsonDocument.Parse(move.Text).RootElement.GetProperty("clearedAt").GetDateTimeOffset().ShouldBe(second);
        JsonDocument.Parse(move.DestinationText!).RootElement.GetProperty("clearedAt").GetDateTimeOffset().ShouldBe(first);
        fx.Fs.File.Exists(TempMarkerPath).ShouldBeFalse();

        // It holds the time only.
        var names = JsonDocument.Parse(fx.Fs.File.ReadAllText(fx.MarkerPath)).RootElement.EnumerateObject().Select(p => p.Name).Order().ToList();
        names.ShouldBe(["clearedAt", "schemaVersion"]);
        (await ReadMarkerAsync()).ShouldBe(new ClearMarkerRead(ClearMarkerState.Ok, second));
    }

    [Fact]
    public async Task ClearMarker_Missing_ReadsMissing()
    {
        (await ReadMarkerAsync()).ShouldBe(new ClearMarkerRead(ClearMarkerState.Missing, null));
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{\"schemaVersion\":1}")]
    [InlineData("{\"clearedAt\":\"yesterday\",\"schemaVersion\":1}")]
    public async Task ClearMarker_Unreadable_ReportsUnreadableNoThrow(string text)
    {
        fx.Fs.Directory.CreateDirectory(fx.Root);
        fx.Fs.File.WriteAllText(fx.MarkerPath, text);

        (await ReadMarkerAsync()).ShouldBe(new ClearMarkerRead(ClearMarkerState.Unreadable, null));

        // The control: a well-formed marker is read.
        var at = new DateTimeOffset(2026, 12, 22, 10, 0, 0, 5, TimeSpan.Zero);
        await WriteMarkerAsync(at);
        (await ReadMarkerAsync()).ShouldBe(new ClearMarkerRead(ClearMarkerState.Ok, at));
    }

    [Fact]
    public async Task HookedDirectory_BeforeDirectoryDelete_SeesRecursiveDelete()
    {
        await fx.GrantAsync();
        fx.Fs.Directory.CreateDirectory(fx.NamesFolder);
        fx.Fs.File.WriteAllText(fx.Fs.Path.Combine(fx.NamesFolder, "2026-12.jsonl"), "x");
        var seen = new List<string>();
        fx.HookedDir!.BeforeDirectoryDelete = path =>
        {
            seen.Add(path);
            throw new IOException("Killed before the folder delete.");
        };

        Should.Throw<IOException>(() => fx.Fs.Directory.Delete(fx.NamesFolder, recursive: true));

        seen.ShouldBe([fx.NamesFolder]);
        fx.Fs.Directory.Exists(fx.NamesFolder).ShouldBeTrue();
        fx.HookedDir.BeforeDirectoryDelete = null;
        fx.Fs.Directory.Delete(fx.NamesFolder, recursive: true);
        fx.Fs.Directory.Exists(fx.NamesFolder).ShouldBeFalse();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DeleteHistory_RemovesClearMarkerTempFile(bool folderPresent)
    {
        if (folderPresent)
        {
            await fx.GrantAsync();
            await fx.UpsertAsync(fx.Slice("a", Day(12, 20)));
        }

        fx.Fs.Directory.CreateDirectory(fx.Root);
        fx.Fs.File.WriteAllText(TempMarkerPath, "{\"clearedAt\":\"2026-12-22T10:00:00.000Z\"}");
        fx.Fs.File.Exists(TempMarkerPath).ShouldBeTrue();
        fx.Fs.Directory.Exists(fx.Folder).ShouldBe(folderPresent);

        await fx.Store.DeleteHistoryAsync(CancellationToken.None);

        fx.Fs.File.Exists(TempMarkerPath).ShouldBeFalse();
        fx.Fs.Directory.Exists(fx.Folder).ShouldBeFalse();
    }

    [Theory]
    [InlineData("names")]
    [InlineData("history")]
    [InlineData("clear")]
    public async Task Store_ClearMarkerPresent_DeleteNamesAndDeleteHistoryStillDelete(string action)
    {
        await fx.GrantAsync();
        fx.Gate.Given.Add(ConsentKinds.AgentNames);
        var slice = fx.Slice("a", Day(12, 20));
        await fx.UpsertAsync([slice], [new NameRecord(slice.ContributionId, NameKinds.Skill, "review", 1)]);
        fx.Fs.File.WriteAllText(fx.MarkerPath, "x");
        fx.Fs.Directory.Exists(fx.NamesFolder).ShouldBeTrue();
        fx.Stored("2026-12").Count.ShouldBe(1);

        switch (action)
        {
            case "names":
                await fx.Store.DeleteNamesAsync(CancellationToken.None);
                fx.Fs.Directory.Exists(fx.NamesFolder).ShouldBeFalse();
                fx.Stored("2026-12").Count.ShouldBe(1);
                break;
            case "history":
                await fx.Store.DeleteHistoryAsync(CancellationToken.None);
                fx.Fs.Directory.Exists(fx.Folder).ShouldBeFalse();
                fx.Fs.File.Exists(fx.MarkerPath).ShouldBeFalse();
                break;
            default:
                (await fx.Store.ClearAsync(Built, CancellationToken.None)).ShouldBe(SnapshotStoreResult.Written);
                fx.FilesUnderFolder().ShouldBe(["cleared.json", "salt.json"]);
                break;
        }
    }
}
