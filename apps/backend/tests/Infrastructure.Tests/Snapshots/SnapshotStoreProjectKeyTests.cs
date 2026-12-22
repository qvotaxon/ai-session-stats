using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.Snapshots;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.Snapshots.StoreFixture;

namespace SessionInsights.Infrastructure.Tests.Snapshots;

/// <summary>The store step of the user's action "start a new project key" (issue #641): a new salt while the salt is missing, with both Clear-watermark copies kept.</summary>
public sealed class SnapshotStoreProjectKeyTests
{
    private static readonly DateTimeOffset ClearedAt = new(2026, 12, 10, 8, 0, 0, TimeSpan.Zero);

    private readonly StoreFixture fx = new();

    private static CancellationToken Ct => CancellationToken.None;

    private string ClearedPath => fx.Fs.Path.Combine(fx.Folder, "cleared.json");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NewProjectKey_NoFolder_CreatesRestrictedFolderSaltAndWatermarkCopy(bool withRecordTime)
    {
        fx.Fs.Directory.Exists(fx.Folder).ShouldBeFalse();
        var recordTime = withRecordTime ? ClearedAt : (DateTimeOffset?)null;

        (await StartAsync(recordTime)).ShouldBe(NewProjectKeyResult.Created);

        (await fx.Store.GetProjectHasherAsync(Ct)).ShouldNotBeNull();
        List<string> expectedFiles = withRecordTime ? ["cleared.json", "salt.json"] : ["salt.json"];
        fx.FilesUnderFolder().ShouldBe(expectedFiles);
        var cleared = await fx.Store.ReadClearedAtAsync(Ct);
        cleared.State.ShouldBe(withRecordTime ? ClearedAtState.Ok : ClearedAtState.Missing);
        cleared.At.ShouldBe(recordTime);
    }

    [Theory]
    [InlineData(-3)]
    [InlineData(2)]
    [InlineData(null)]
    public async Task NewProjectKey_FolderWithoutSalt_KeepsOtherFilesAndNeverLowersWatermark(int? recordDaysFromStored)
    {
        await SeedFolderAsync(keepSalt: false);
        var before = Capture();
        var recordTime = recordDaysFromStored is { } days ? ClearedAt.AddDays(days) : (DateTimeOffset?)null;
        var expectedWatermark = recordTime is { } later && later > ClearedAt ? later : ClearedAt;

        (await StartAsync(recordTime)).ShouldBe(NewProjectKeyResult.Created);

        var after = Capture();
        (await fx.Store.GetProjectHasherAsync(Ct)).ShouldNotBeNull();
        (await fx.Store.ReadClearedAtAsync(Ct)).At.ShouldBe(expectedWatermark);
        var changed = after.Files.Where(f => !before.Files.Contains(f)).Select(FileName).Order().ToList();
        List<string> expectedChanged = expectedWatermark == ClearedAt ? ["salt.json"] : ["cleared.json", "salt.json"];
        changed.ShouldBe(expectedChanged);
        before.Files.Where(f => !FileName(f).Equals("cleared.json", StringComparison.Ordinal)).ToList()
            .ShouldBeSubsetOf(after.Files);
        before.Entries.ShouldBeSubsetOf(after.Entries);
        after.Entries.Count.ShouldBe(before.Entries.Count + 1);
    }

    [Theory]
    [InlineData("SaltPresent", NewProjectKeyResult.SaltPresent)]
    [InlineData("SaltUnreadable", NewProjectKeyResult.SaltUnreadable)]
    [InlineData("WatermarkUnreadable", NewProjectKeyResult.WatermarkUnreadable)]
    [InlineData("MarkerReadable", NewProjectKeyResult.ClearPending)]
    [InlineData("MarkerUnreadable", NewProjectKeyResult.ClearPending)]
    [InlineData("NotGiven", NewProjectKeyResult.NotGiven)]
    [InlineData("SaltMissing", NewProjectKeyResult.Created)]
    public async Task NewProjectKey_Refused_WritesNothing(string scenario, NewProjectKeyResult expected)
    {
        await SeedFolderAsync(keepSalt: scenario is "SaltPresent" or "SaltUnreadable");
        switch (scenario)
        {
            case "SaltUnreadable":
                fx.Fs.File.WriteAllText(fx.SaltPath, "{ not json");
                break;
            case "WatermarkUnreadable":
                fx.Fs.File.WriteAllText(ClearedPath, "{ not json");
                break;
            case "MarkerReadable":
                await fx.Store.RunExclusiveAsync(steps => steps.WriteClearMarker(ClearedAt), Ct);
                break;
            case "MarkerUnreadable":
                fx.Fs.File.WriteAllText(fx.MarkerPath, "{ not json");
                break;
            case "NotGiven":
                fx.Gate.Given.Clear();
                break;
        }

        var before = Capture();

        (await StartAsync(ClearedAt.AddDays(1))).ShouldBe(expected);

        var after = Capture();
        if (expected == NewProjectKeyResult.Created)
        {
            after.Files.ShouldNotBe(before.Files);
        }
        else
        {
            after.Entries.ShouldBe(before.Entries);
            after.Files.ShouldBe(before.Files);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NewProjectKey_SameStoreAfterFolderChangedByHand_CreatesSaltInRestrictedFolder(bool freshInstance)
    {
        await fx.GrantAsync();
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20)));
        fx.Mock!.Directory.Delete(fx.Folder, recursive: true);
        if (freshInstance)
        {
            fx.NewStore();
        }

        (await TryStartAsync(null)).ShouldBe(NewProjectKeyResult.Created);

        fx.FilesUnderFolder().ShouldBe(["salt.json"]);
        (await fx.Store.GetProjectHasherAsync(Ct)).ShouldNotBeNull();
    }

    [Fact]
    public async Task NewProjectKey_SameStoreFolderRecreatedByHand_AccessRuleIsAppliedAgain()
    {
        await fx.GrantAsync();
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20)));
        fx.Mock!.Directory.Delete(fx.Folder, recursive: true);
        fx.Mock.Directory.CreateDirectory(fx.Folder);
        fx.Fake.Succeeds = false;

        (await TryStartAsync(null)).ShouldBe(NewProjectKeyResult.FolderNotRestricted);

        fx.Fs.Directory.Exists(fx.Folder).ShouldBeTrue();
        fx.FilesUnderFolder().ShouldBeEmpty();
        fx.Fake.Succeeds = true;
        (await TryStartAsync(null)).ShouldBe(NewProjectKeyResult.Created);
        fx.FilesUnderFolder().ShouldBe(["salt.json"]);
    }

    [Theory]
    [InlineData("NoFolder")]
    [InlineData("ExistingFolderFreshInstance")]
    [InlineData("ExistingFolderSameInstance")]
    public async Task NewProjectKey_AccessRuleFails_FolderNotRestricted(string scenario)
    {
        if (scenario != "NoFolder")
        {
            await SeedFolderAsync(keepSalt: false);
        }

        if (scenario == "ExistingFolderFreshInstance")
        {
            fx.NewStore();
        }

        fx.Fake.Succeeds = false;
        var before = Capture();

        (await TryStartAsync(ClearedAt.AddDays(1))).ShouldBe(NewProjectKeyResult.FolderNotRestricted);

        var after = Capture();
        after.Entries.ShouldBe(before.Entries);
        after.Files.ShouldBe(before.Files);
        fx.Fs.Directory.Exists(fx.Folder).ShouldBe(scenario != "NoFolder");
    }

    [Theory]
    [InlineData("Reseed")]
    [InlineData("Raise")]
    public async Task NewProjectKey_Order_WatermarkCopyDurableBeforeSalt(string scenario)
    {
        var recordTime = ClearedAt;
        if (scenario == "Raise")
        {
            await SeedFolderAsync(keepSalt: false);
            recordTime = ClearedAt.AddDays(2);
        }

        (bool Exists, DateTimeOffset? At)? seen = null;
        fx.Hooked!.BeforeMove = (_, destination) =>
        {
            if (destination == fx.SaltPath)
            {
                seen = fx.Fs.File.Exists(ClearedPath) ? (true, ReadTime(ClearedPath)) : (false, null);
            }
        };

        (await StartAsync(recordTime)).ShouldBe(NewProjectKeyResult.Created);

        seen.ShouldNotBeNull();
        seen.Value.Exists.ShouldBeTrue("cleared.json must exist before the salt is moved into place");
        seen.Value.At.ShouldBe(recordTime);
    }

    [Fact]
    public async Task NewProjectKey_SaltMoveFails_RetryCreatesSaltAndKeepsWatermark()
    {
        var failed = false;
        fx.Hooked!.BeforeMove = (_, destination) =>
        {
            if (destination == fx.SaltPath && !failed)
            {
                failed = true;
                throw new IOException("The salt could not be moved into place.");
            }
        };

        await Should.ThrowAsync<IOException>(() => StartAsync(ClearedAt));

        failed.ShouldBeTrue();
        fx.Fs.File.Exists(fx.SaltPath).ShouldBeFalse();
        (await fx.Store.ReadClearedAtAsync(Ct)).At.ShouldBe(ClearedAt);
        fx.FilesUnderFolder().ShouldBe(["cleared.json", "salt.json.tmp"]);
        var clearedBytes = fx.Fs.File.ReadAllBytes(ClearedPath);

        (await StartAsync(ClearedAt)).ShouldBe(NewProjectKeyResult.Created);

        fx.FilesUnderFolder().ShouldBe(["cleared.json", "salt.json"]);
        fx.Fs.File.ReadAllBytes(ClearedPath).ShouldBe(clearedBytes);
    }

    [Fact]
    public async Task NewProjectKey_ThenUpsert_OldSaltBatchRefusedNewSaltBatchWritten()
    {
        await fx.GrantAsync();
        var oldRow = fx.Slice("a", Day(12, 20));
        var oldSaltId = fx.Hasher.SaltId;
        var watermark = Built.AddHours(-3);
        fx.Fs.File.WriteAllText(ClearedPath, ClearedJson(watermark));
        fx.Fs.File.Delete(fx.SaltPath);
        (await StartAsync(watermark)).ShouldBe(NewProjectKeyResult.Created);
        await fx.RefreshHasherAsync();
        var newRow = fx.Slice("b", Day(12, 20));
        fx.Hasher.SaltId.ShouldNotBe(oldSaltId);
        (Built > watermark).ShouldBeTrue("the batch is built after the Clear, so only the salt can refuse it");

        (await fx.UpsertAsync(oldRow)).ShouldBe(SnapshotStoreResult.SaltMismatch);
        fx.Stored("2026-12").ShouldBeEmpty();
        (await fx.UpsertAsync([oldRow], [], watermark)).ShouldBe(SnapshotStoreResult.BatchBuiltBeforeClear);

        (await fx.UpsertAsync(newRow)).ShouldBe(SnapshotStoreResult.Written);
        fx.Stored("2026-12").Select(r => r.SaltId).ShouldBe([fx.Hasher.SaltId]);
    }

    private static string ClearedJson(DateTimeOffset at) =>
        "{\"clearedAt\":\"" + at.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture) + "\",\"schemaVersion\":1}";

    private static string FileName(string capturedFile) => Path.GetFileName(capturedFile.Split('=')[0]);

    private DateTimeOffset ReadTime(string path) =>
        JsonDocument.Parse(fx.Fs.File.ReadAllText(path)).RootElement.GetProperty("clearedAt").GetDateTimeOffset();

    /// <summary>One run of the store step under the lock, as the consent layer makes it. A missing result is a failed test, never a default.</summary>
    private async Task<NewProjectKeyResult> StartAsync(DateTimeOffset? consentClearedAt)
    {
        NewProjectKeyResult? result = null;
        await fx.Store.RunExclusiveAsync(steps => result = steps.StartNewProjectKey(consentClearedAt), Ct);
        return result ?? throw new InvalidOperationException("The step did not run.");
    }

    /// <summary>As <see cref="StartAsync"/>, with an exception turned into a failed assertion.</summary>
    private async Task<NewProjectKeyResult> TryStartAsync(DateTimeOffset? consentClearedAt)
    {
        NewProjectKeyResult? result = null;
        await Should.NotThrowAsync(async () => result = await StartAsync(consentClearedAt));
        result.ShouldNotBeNull();
        return result.Value;
    }

    /// <summary>A folder with a month file, the index, a names file, a journal and a <c>cleared.json</c> at <see cref="ClearedAt"/>; the salt is deleted unless kept.</summary>
    private async Task SeedFolderAsync(bool keepSalt)
    {
        await fx.GrantAsync();
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20)));
        fx.Fs.Directory.CreateDirectory(fx.NamesFolder);
        fx.Fs.File.WriteAllText(fx.NamesPath("2026-12"), "name row\n");
        fx.Fs.File.WriteAllText(fx.JournalPath, "{\"journal\":true}");
        fx.Fs.File.WriteAllText(ClearedPath, ClearedJson(ClearedAt));
        if (!keepSalt)
        {
            fx.Fs.File.Delete(fx.SaltPath);
        }
    }

    /// <summary>Every entry under the data root and the bytes of every file, so that "wrote nothing" is a comparison.</summary>
    private Captured Capture()
    {
        if (!fx.Fs.Directory.Exists(fx.Root))
        {
            return new Captured([], []);
        }

        var entries = fx.Fs.Directory.GetFileSystemEntries(fx.Root, "*", SearchOption.AllDirectories)
            .Select(e => fx.Fs.Path.GetRelativePath(fx.Root, e))
            .Order()
            .ToList();
        var files = fx.Fs.Directory.GetFiles(fx.Root, "*", SearchOption.AllDirectories)
            .Select(f => fx.Fs.Path.GetRelativePath(fx.Root, f) + "=" + Convert.ToBase64String(fx.Fs.File.ReadAllBytes(f)))
            .Order()
            .ToList();
        return new Captured(entries, files);
    }

    private sealed record Captured(List<string> Entries, List<string> Files);
}
