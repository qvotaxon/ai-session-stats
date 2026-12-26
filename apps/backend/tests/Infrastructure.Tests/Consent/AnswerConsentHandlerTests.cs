using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Application.UsageHistory;
using SessionInsights.Infrastructure.Common;
using SessionInsights.Infrastructure.Consent;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Consent;

/// <summary>The consent answer's handler over the real consent layer (#555): what it records, and what a withdrawal reports.</summary>
public sealed class AnswerConsentHandlerTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class PlainFlags : IFolderFlagsReader
    {
        public FolderFlags Read() => new(false, false, false, false);
    }

    private static ValueTask<ConsentAnswerDto> HandleAsync(ConsentFixture fx, string kind, string action) =>
        new AnswerConsentCommandHandler(
            fx.Service,
            fx.Snapshots,
            new UsageHistoryFiles(fx.Store, fx.Fs, new PlainFlags()),
            fx.Catalogue,
            NullLogger<AnswerConsentCommandHandler>.Instance)
            .Handle(new AnswerConsentCommand(kind, action, 1, 1, "default-folder", "normal", "settings", null), Ct);

    [Fact]
    public async Task Give_ThenWithdraw_RecordsBothAndReportsWhatWasHeld()
    {
        var fx = new ConsentFixture();

        await HandleAsync(fx, ConsentKinds.UsageHistory, "give");
        fx.Service.StateOf(ConsentKinds.UsageHistory).ShouldBe(ConsentState.Given);
        await fx.UpsertAsync(await fx.SliceAsync());

        var answer = await HandleAsync(fx, ConsentKinds.UsageHistory, "withdraw");

        fx.Service.StateOf(ConsentKinds.UsageHistory).ShouldBe(ConsentState.Withdrawn);
        var deleted = answer.Deleted.ShouldNotBeNull();
        deleted.Months.ShouldBe(1);
        deleted.Rows.ShouldNotBeNull().ShouldBeGreaterThan(0);
        deleted.Bytes.ShouldNotBeNull().ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task Give_NamesWithoutHistory_IsRefusedAndWritesNothing()
    {
        var fx = new ConsentFixture();

        var thrown = await Should.ThrowAsync<ConflictException>(async () => await HandleAsync(fx, ConsentKinds.AgentNames, "give"));

        thrown.Code.ShouldBe(UsageHistoryCodes.ConsentRequired);
        fx.Fs.Directory.Exists(fx.Root).ShouldBeFalse();
    }
}
