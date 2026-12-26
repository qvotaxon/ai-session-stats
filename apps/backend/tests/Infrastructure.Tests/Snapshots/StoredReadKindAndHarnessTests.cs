using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using SessionInsights.Application.Snapshots;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.Snapshots.StoreFixture;

namespace SessionInsights.Infrastructure.Tests.Snapshots;

/// <summary>What a stored row keeps of the read kind and the harness evidence (#728): the first nothing, the second yes or no.</summary>
public sealed class StoredReadKindAndHarnessTests
{
    private readonly StoreFixture fx = new();

    [Fact]
    public async Task Upsert_StoredLine_HoldsNoReadKindAndNoHarnessEvidence()
    {
        await fx.GrantAsync();
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20), read: ReadKind.Incomplete));

        var line = fx.Fs.File.ReadAllText(fx.MonthPath("2026-12"));

        line.ShouldNotContain("readKind", Case.Insensitive);
        line.ShouldNotContain("harnessEvidence", Case.Insensitive);
    }

    [Fact]
    public async Task Upsert_SecondIncompleteReadOfTheSameContent_WritesNothing()
    {
        await fx.GrantAsync();
        var row = fx.Slice("a", Day(12, 20), read: ReadKind.Incomplete);
        await fx.UpsertAsync(row);
        var written = new List<string>();
        fx.Hooked!.BeforeMove = (_, destination) => written.Add(destination);

        await fx.UpsertAsync(row);

        written.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(ReadKind.Incomplete, true, false, true)]
    [InlineData(ReadKind.Incomplete, false, true, true)]
    [InlineData(ReadKind.Complete, true, false, false)]
    public async Task Upsert_HarnessUsed_OnlyACompleteReadTurnsYesIntoNo(ReadKind second, bool stored, bool incoming, bool expected)
    {
        await fx.GrantAsync();
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20), tokens: 10) with { HarnessUsed = stored });

        // Higher tokens, so that the second read is never held as lowering.
        await fx.UpsertAsync(fx.Slice("a", Day(12, 20), tokens: 20, read: second) with { HarnessUsed = incoming });

        fx.Stored("2026-12").Single().HarnessUsed.ShouldBe(expected);
    }
}
