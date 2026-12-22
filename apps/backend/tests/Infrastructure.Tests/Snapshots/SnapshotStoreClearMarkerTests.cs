using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Snapshots;

/// <summary>The read of the Clear marker that readers of the history ask before they read rows (#550).</summary>
public sealed class SnapshotStoreClearMarkerTests
{
    private readonly StoreFixture fx = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReadClearMarkerAsync_MarkerPresent_ReturnsItsTime(bool hasSnapshotsFolder)
    {
        if (hasSnapshotsFolder)
        {
            await fx.GrantAsync();
        }

        await fx.Store.RunExclusiveAsync(steps => steps.WriteClearMarker(StoreFixture.Built), Ct);

        var read = await fx.Store.ReadClearMarkerAsync(Ct);

        read.ShouldBe(new ClearMarkerRead(ClearMarkerState.Ok, StoreFixture.Built));
    }

    [Fact]
    public async Task ReadClearMarkerAsync_MarkerCannotBeParsed_ReturnsUnreadable()
    {
        fx.Fs.Directory.CreateDirectory(fx.Root);
        fx.Fs.File.WriteAllText(fx.MarkerPath, "not json");

        var read = await fx.Store.ReadClearMarkerAsync(Ct);

        read.ShouldBe(new ClearMarkerRead(ClearMarkerState.Unreadable, null));
    }

    [Fact]
    public async Task ReadClearMarkerAsync_NoMarker_ReturnsMissingAndCreatesNothing()
    {
        var read = await fx.Store.ReadClearMarkerAsync(Ct);

        read.ShouldBe(new ClearMarkerRead(ClearMarkerState.Missing, null));
        fx.Fs.Directory.Exists(fx.Root).ShouldBeFalse();
    }
}
