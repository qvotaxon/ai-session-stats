using System;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Consent;
using SessionInsights.Infrastructure.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Snapshots;

/// <summary>The Clear watermark has two copies: <c>cleared.json</c> of the store and <c>clearedAt</c> of the consent record. The later one counts.</summary>
public sealed class ClearWatermarkTests
{
    private static readonly DateTimeOffset Early = new(2026, 12, 2, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Late = new(2026, 12, 9, 0, 0, 0, TimeSpan.Zero);

    private static ClearedAtRead Store(DateTimeOffset? at) =>
        at is null ? new ClearedAtRead(ClearedAtState.Missing, null) : new ClearedAtRead(ClearedAtState.Ok, at);

    private static ConsentRecord Consent(DateTimeOffset? at)
    {
        var usage = new JsonObject { ["answers"] = new JsonArray() };
        if (at is { } value)
        {
            usage["clearedAt"] = value.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture);
        }

        return ConsentRecord.Parse(new JsonObject
        {
            ["schemaVersion"] = ConsentRecord.SchemaVersion,
            ["kinds"] = new JsonObject { [ConsentKinds.UsageHistory] = usage },
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ClearWatermark_BothCopies_LaterWins(bool storeIsLater)
    {
        var result = ClearWatermark.Resolve(Store(storeIsLater ? Late : Early), Consent(storeIsLater ? Early : Late));

        result.Readable.ShouldBeTrue();
        result.At.ShouldBe(Late);
    }

    [Fact]
    public void ClearWatermark_OneCopyMissing_OtherUsed()
    {
        ClearWatermark.Resolve(Store(Early), Consent(null)).At.ShouldBe(Early);
        ClearWatermark.Resolve(Store(null), Consent(Late)).At.ShouldBe(Late);
    }

    [Fact]
    public void ClearWatermark_NoCopy_Null()
    {
        var result = ClearWatermark.Resolve(Store(null), Consent(null));

        result.Readable.ShouldBeTrue();
        result.At.ShouldBeNull();
    }

    [Fact]
    public void ClearWatermark_StoreCopyUnreadable_NotReadable()
    {
        ClearWatermark.Resolve(new ClearedAtRead(ClearedAtState.Unreadable, null), Consent(Late)).Readable.ShouldBeFalse();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ClearWatermark_ConsentRecordNotReadable_NotReadable(bool missing)
    {
        var health = missing ? ConsentFileHealth.Missing : ConsentFileHealth.Unreadable;
        ClearWatermark.Resolve(Store(Late), new ConsentRecord(health, null)).Readable.ShouldBeFalse();
    }

    [Fact]
    public async Task ReadClearedAt_Unreadable_ReportsUnreadable()
    {
        var fx = new StoreFixture();
        await fx.GrantAsync();
        fx.Fs.File.WriteAllText(fx.Fs.Path.Combine(fx.Folder, "cleared.json"), "{ not json");

        var read = await fx.Store.ReadClearedAtAsync(CancellationToken.None);

        read.State.ShouldBe(ClearedAtState.Unreadable);
        read.At.ShouldBeNull();
    }

    [Fact]
    public async Task ReadClearedAt_Present_ReportsTime()
    {
        var fx = new StoreFixture();
        await fx.GrantAsync();
        fx.Fs.File.WriteAllText(fx.Fs.Path.Combine(fx.Folder, "cleared.json"), "{\"clearedAt\":\"2026-12-02T00:00:00Z\",\"schemaVersion\":1}");

        var read = await fx.Store.ReadClearedAtAsync(CancellationToken.None);

        read.State.ShouldBe(ClearedAtState.Ok);
        read.At.ShouldBe(Early);
    }

    [Fact]
    public async Task ReadClearedAt_NoCopyInFolder_ReportsMissing()
    {
        var fx = new StoreFixture();
        await fx.GrantAsync();

        (await fx.Store.ReadClearedAtAsync(CancellationToken.None)).State.ShouldBe(ClearedAtState.Missing);
    }

    [Fact]
    public async Task ReadClearedAt_NoFolder_CreatesNothing()
    {
        var fx = new StoreFixture();

        var read = await fx.Store.ReadClearedAtAsync(CancellationToken.None);

        read.State.ShouldBe(ClearedAtState.Missing);
        fx.Fs.Directory.Exists(fx.Folder).ShouldBeFalse();
        fx.Fs.File.Exists(fx.LockPath).ShouldBeFalse();
        fx.Fs.Directory.Exists(fx.Root).ShouldBeFalse();
    }
}
