using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Application.UsageHistory;
using SessionInsights.Infrastructure.Common;
using SessionInsights.Infrastructure.Consent;
using SessionInsights.Infrastructure.Snapshots;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.Consent.OwnSessionsFixture;

namespace SessionInsights.Infrastructure.Tests.Consent;

/// <summary>
/// A withdrawal of <c>usage-history</c> deletes the folder codes and the folder-confirmation key and keeps that a confirmation was given
/// and when (issue #728). Made-up folders only.
/// </summary>
public sealed class ConsentWithdrawalCodesTests
{
    private const string History = ConsentKinds.UsageHistory;
    private static CancellationToken Ct => CancellationToken.None;

    private sealed class NoRaisedFlags : IFolderFlagsReader
    {
        public FolderFlags Read() => new(false, false, false, false);
    }

    private readonly OwnSessionsFixture o = new();

    public ConsentWithdrawalCodesTests() => o.Folders.Reading = Raised(ClaudeOtherOwner());

    private string KeyPath => o.Fx.Fs.Path.Combine(o.Fx.Root, "folder-confirmation.key");

    private async Task GiveAsync() =>
        (await o.Service.GiveAsync(History, Shown(kinds: ClaudeKind()), Ct)).ShouldBe(ConsentChangeResult.Done);

    private async Task WithdrawAsync() =>
        (await o.Service.WithdrawAsync(History, ConsentSurface.Settings, Ct)).ShouldBe(ConsentChangeResult.Done);

    /// <summary>The state an interrupted withdrawal leaves: the answer is on disk, the codes and the key are still there.</summary>
    private async Task GivenThenInterruptedWithdrawalAsync(bool thenDecline = false)
    {
        await GiveAsync();
        var record = o.Fx.Store.Load();
        record.Append(History, new ConsentAnswer(ConsentAction.Withdraw, 1, o.Fx.Clock.GetUtcNow()));
        if (thenDecline)
        {
            record.Append(History, new ConsentAnswer(ConsentAction.Decline, 1, o.Fx.Clock.GetUtcNow()));
        }

        o.Fx.Store.Write(record).ShouldBeTrue();
        o.Fx.Fs.File.WriteAllText(KeyPath + ".tmp", "left over");
    }

    private JsonObject[] Confirmations() =>
        [.. JsonNode.Parse(o.Fx.ReadConsents())!["kinds"]![History]!["answers"]!.AsArray()
            .Select(answer => answer!["folderConfirmation"])
            .OfType<JsonObject>()];

    private void ShouldHoldNoCodesAndNoKey()
    {
        o.Fx.Fs.File.Exists(KeyPath).ShouldBeFalse();
        o.Fx.Fs.File.Exists(KeyPath + ".tmp").ShouldBeFalse();
        o.Fx.ReadConsents().ShouldNotContain("hash");
        o.Fx.Store.Load().Health.ShouldBe(ConsentFileHealth.Ok);
        Confirmations().ShouldNotBeEmpty();
        Confirmations().ShouldAllBe(c => c["folders"]!.AsArray().Count == 0);
    }

    private void ShouldKeepCodesAndKey()
    {
        o.Fx.Fs.File.Exists(KeyPath).ShouldBeTrue();
        Confirmations().ShouldAllBe(c => c["folders"]!.AsArray().Count == 1);
    }

    [Fact]
    public async Task Withdraw_AfterAConfirmedGive_DeletesCodesAndKeyAndKeepsThatAndWhenItWasConfirmed()
    {
        await GiveAsync();
        var givenAt = o.Fx.Store.Load().Answers(History).Single().At;
        o.Fx.Fs.File.WriteAllText(KeyPath + ".tmp", "left over");

        await WithdrawAsync();

        ShouldHoldNoCodesAndNoKey();
        var give = o.Fx.Store.Load().Answers(History).First();
        give.At.ShouldBe(givenAt);
        give.FolderConfirmation.ShouldNotBeNull().Folders.ShouldBeEmpty();
    }

    [Fact]
    public async Task Withdraw_AfterTwoConfirmedGives_EmptiesBothListsAndKeepsOtherMembers()
    {
        await GiveAsync();
        await GiveAsync();
        var root = JsonNode.Parse(o.Fx.ReadConsents())!;
        root["kinds"]![History]!["answers"]![0]!["folderConfirmation"]!["laterMember"] = "kept";
        o.Fx.WriteRoot("consents.json", root.ToJsonString());

        await WithdrawAsync();

        ShouldHoldNoCodesAndNoKey();
        Confirmations().Length.ShouldBe(2);
        ((string?)Confirmations()[0]["laterMember"]).ShouldBe("kept");
    }

    [Fact]
    public async Task Withdraw_KeyDeleteFails_AnswersNotFinishedAndTheNextStartFinishes()
    {
        await GiveAsync();
        o.Fx.WriteFolder("2026-12.jsonl", "row");
        o.Fx.Rows.Hooked!.BeforeDelete = path =>
        {
            if (path == KeyPath)
            {
                throw new IOException("delete failed");
            }
        };
        var handler = new AnswerConsentCommandHandler(
            o.Service,
            o.Fx.Snapshots,
            new UsageHistoryFiles(o.Fx.Store, o.Fx.Fs, new NoRaisedFlags()),
            o.Fx.Catalogue,
            NullLogger<AnswerConsentCommandHandler>.Instance);

        var refused = await Should.ThrowAsync<ConflictException>(
            async () => await handler.Handle(new AnswerConsentCommand(History, "withdraw", 1, 1, "default-folder", "normal", "settings", null), Ct));

        refused.Code.ShouldBe(UsageHistoryCodes.WithdrawalNotFinished);
        o.Service.StateOf(History).ShouldBe(ConsentState.Withdrawn);
        o.Fx.Fs.Directory.Exists(o.Fx.Folder).ShouldBeFalse();
        o.Fx.Fs.File.Exists(KeyPath).ShouldBeTrue();

        o.Fx.Rows.Hooked.BeforeDelete = null;
        await o.Service.StartAsync(Ct);

        ShouldHoldNoCodesAndNoKey();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Startup_RecordedWithdrawalWithCodesAndKeyLeft_DeletesThemAndASecondStartWritesNothing(bool thenDecline)
    {
        await GivenThenInterruptedWithdrawalAsync(thenDecline);

        await o.Service.StartAsync(Ct);

        ShouldHoldNoCodesAndNoKey();
        var before = o.Fx.ReadConsents();
        var writes = 0;
        o.Fx.Rows.Hooked!.BeforeMove = (_, _) => writes++;
        await o.Service.StartAsync(Ct);
        writes.ShouldBe(0);
        o.Fx.ReadConsents().ShouldBe(before);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Give_RecordedWithdrawalWithCodesAndKeyLeft_DeletesThemBeforeMakingANewKey(bool thenDecline)
    {
        await GivenThenInterruptedWithdrawalAsync(thenDecline);
        o.Key.Read(out var old);

        await GiveAsync();

        o.Key.Read(out var made).ShouldBe(FolderConfirmationKeyState.Ok);
        made.ShouldNotBe(old);
        o.Fx.Fs.File.Exists(KeyPath + ".tmp").ShouldBeFalse();
        Confirmations().Select(c => c["folders"]!.AsArray().Count).ShouldBe([0, 1]);
    }

    [Fact]
    public async Task Give_WithoutARaisedFlag_AfterAnInterruptedWithdrawal_DeletesCodesAndKey()
    {
        await GivenThenInterruptedWithdrawalAsync();
        o.Folders.Reading = NoFlag;

        (await o.Service.GiveAsync(History, Shown(), Ct)).ShouldBe(ConsentChangeResult.Done);

        ShouldHoldNoCodesAndNoKey();
    }

    [Fact]
    public async Task Give_AgainAfterAWithdrawal_MakesANewKeyAndNeedsANewConfirmation()
    {
        await GiveAsync();
        o.Key.Read(out var old);
        await WithdrawAsync();

        (await o.Service.GiveAsync(History, Shown(), Ct)).ShouldBe(ConsentChangeResult.FolderConfirmationRequired);
        new OwnSessionsStatusReader(o.Folders, o.Fx.Store, o.Key).Read().CoveredByLatestGive.ShouldBeFalse();
        await GiveAsync();

        o.Key.Read(out var made).ShouldBe(FolderConfirmationKeyState.Ok);
        made.ShouldNotBe(old);
    }

    [Fact]
    public async Task Clear_AndAWithdrawalOfNamesOnly_KeepCodesAndKey()
    {
        await GiveAsync();
        (await o.Service.GiveAsync(ConsentKinds.AgentNames, CancellationToken.None)).ShouldBeDone();

        (await o.Service.WithdrawAsync(ConsentKinds.AgentNames, ConsentSurface.Settings, Ct)).ShouldBe(ConsentChangeResult.Done);
        await o.Fx.NewClear().ClearAsync(Ct);

        ShouldKeepCodesAndKey();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Startup_WhileGivenOrPaused_KeepsCodesAndKey(bool paused)
    {
        await GiveAsync();
        if (paused)
        {
            o.Folders.Reading = Raised(ClaudeOtherOwner(ClaudeFinal + "-moved"));
        }

        await o.Service.StartAsync(Ct);

        ShouldKeepCodesAndKey();
    }
}
