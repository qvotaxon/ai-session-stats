using System;
using System.Collections.Generic;
using System.Linq;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Application.UsageHistory;
using Shouldly;
using Xunit;

namespace SessionInsights.Application.Tests.UsageHistory;

/// <summary>The rules of the consent view (#555): what asks, when storing is paused, which notices show and which text a kind gets.</summary>
public sealed class ConsentViewRulesTests
{
    private static readonly FolderFlags PlainFolder = new(false, false, false, false);

    /// <summary>The readings that can exist: a folder that cannot be confirmed is never covered.</summary>
    private static readonly (bool Flag, bool Confirmable, bool Covered)[] Readings =
        [(false, true, false), (true, true, true), (true, true, false), (true, false, false)];

    public static TheoryData<ConsentState, ConsentState, bool, bool, bool> EveryStateAndReading()
    {
        var rows = new TheoryData<ConsentState, ConsentState, bool, bool, bool>();
        foreach (var history in Enum.GetValues<ConsentState>())
        {
            foreach (var names in Enum.GetValues<ConsentState>())
            {
                foreach (var (flag, confirmable, covered) in Readings)
                {
                    rows.Add(history, names, flag, confirmable, covered);
                }
            }
        }

        return rows;
    }

    [Theory]
    [MemberData(nameof(EveryStateAndReading))]
    public void Compose_EveryStateAndReading_AsksPausesAndNotifies(ConsentState history, ConsentState names, bool flag, bool confirmable, bool covered)
    {
        var view = Compose(history, names, new OwnSessionsStatus(flag, confirmable, covered, Raised(flag)), dataHeld: true);

        var blocked = flag && !confirmable;
        var historyAsks = !blocked && ConsentRules.PromptAsks(ConsentKinds.UsageHistory, history, true);
        var namesAsks = !blocked && ConsentRules.PromptAsks(ConsentKinds.AgentNames, names, true) && (history == ConsentState.Given || historyAsks);
        var paused = history == ConsentState.Given && flag && !covered;
        view.UsageHistory.Asks.ShouldBe(historyAsks);
        view.AgentNames.Asks.ShouldBe(namesAsks);
        view.UsageHistory.State.ShouldBe(ConsentLabels.Of(history));
        view.AgentNames.State.ShouldBe(ConsentLabels.Of(names));
        view.OwnSessions.Paused.ShouldBe(paused);
        (view.OwnSessions.Banner is not null).ShouldBe(paused);
        (view.OwnSessions.Block is not null).ShouldBe(flag && confirmable);

        var expected = new List<string>();
        if (blocked && history != ConsentState.Given)
        {
            expected.Add("cannot-switch-on");
        }

        if (blocked)
        {
            expected.Add("cannot-check");
        }

        if (paused)
        {
            expected.Add("paused");
            if (confirmable)
            {
                expected.Add("resume");
            }

            expected.Add("not-while-paused");
        }

        if (history is ConsentState.NewTextPending or ConsentState.NewTextDeclined)
        {
            expected.Add("history-earlier-permission");
        }

        if (names is ConsentState.NewTextPending or ConsentState.NewTextDeclined)
        {
            expected.Add("names-earlier-permission");
        }

        view.OwnSessions.Notices.Select(notice => notice.Id).ShouldBe(expected);
    }

    [Fact]
    public void Compose_NewText_SendsThePinnedMessageOfEachKind()
    {
        var view = Compose(ConsentState.NewTextPending, ConsentState.NewTextDeclined, new OwnSessionsStatus(false, true, false, []));

        view.OwnSessions.Notices.Select(notice => notice.Text)
            .ShouldBe([UsageHistoryMessages.HistoryEarlierPermission, UsageHistoryMessages.NamesEarlierPermission]);
    }

    private static ConsentViewInputs Inputs(ConsentState names = ConsentState.Given) => new(
        new ConsentKindInputs(ConsentState.Given, false, ConsentTextForm.Normal),
        new ConsentKindInputs(names, false, ConsentTextForm.Normal),
        new OwnSessionsStatus(false, true, false, []),
        true,
        PlainFolder);

    private static string? TextOf(ConsentViewInputs inputs, string id) =>
        ConsentViewRules.Compose(inputs, ConsentCatalogue.Default).OwnSessions.Notices.SingleOrDefault(notice => notice.Id == id)?.Text;

    [Theory]
    [InlineData(ConsentRecordProblem.None, UsageHistoryMessages.WithdrawalNotSaved)]
    [InlineData(ConsentRecordProblem.CannotOpen, UsageHistoryMessages.WithdrawalNotSavedCannotOpen)]
    [InlineData(ConsentRecordProblem.Newer, UsageHistoryMessages.WithdrawalNotSavedNewer)]
    public void Compose_HistoryStopped_SaysTheTextOfTheReason(ConsentRecordProblem problem, string text) =>
        TextOf(Inputs() with { HistoryStopped = true, NamesStopped = true, RecordProblem = problem }, "withdrawal-not-saved").ShouldBe(text);

    [Theory]
    [InlineData(ConsentRecordProblem.None, UsageHistoryMessages.NamesWithdrawalNotSaved)]
    [InlineData(ConsentRecordProblem.CannotOpen, UsageHistoryMessages.NamesWithdrawalNotSavedCannotOpen)]
    [InlineData(ConsentRecordProblem.Newer, UsageHistoryMessages.NamesWithdrawalNotSavedNewer)]
    public void Compose_NamesStopped_SaysTheTextOfTheReason(ConsentRecordProblem problem, string text) =>
        TextOf(Inputs() with { NamesStopped = true, RecordProblem = problem }, "names-withdrawal-not-saved").ShouldBe(text);

    [Theory]
    [InlineData(ConsentState.NotAsked)]
    [InlineData(ConsentState.Declined)]
    [InlineData(ConsentState.Withdrawn)]
    public void Compose_NamesStoppedButNeverGiven_SaysNothingAboutNames(ConsentState names) =>
        TextOf(Inputs(names) with { NamesStopped = true }, "names-withdrawal-not-saved").ShouldBeNull();

    [Theory]
    [InlineData(true, false, "deletion-unfinished")]
    [InlineData(true, true, "deletion-unfinished")]
    [InlineData(false, true, "deletion-unknown")]
    public void Compose_Withdrawn_SaysWhatIsKnownAboutDeleting(bool held, bool unknown, string id)
    {
        var view = ConsentViewRules.Compose(
            Inputs() with { HistoryWithdrawn = true, HistoryHeld = held, HeldUnknown = unknown }, ConsentCatalogue.Default);

        view.OwnSessions.Notices.Select(notice => notice.Id).ShouldBe([id]);
    }

    [Fact]
    public void Compose_WithdrawnAndNothingHeld_SaysNothing() =>
        ConsentViewRules.Compose(Inputs() with { HistoryWithdrawn = true }, ConsentCatalogue.Default).OwnSessions.Notices.ShouldBeEmpty();

    [Theory]
    [InlineData(ConsentTextForm.StoredData, false, true)]
    [InlineData(ConsentTextForm.StoredData, true, false)]
    [InlineData(ConsentTextForm.Normal, false, false)]
    public void Compose_StoredWithoutRecord_OnlyForHeldRowsWithoutAGive(ConsentTextForm form, bool giveRecorded, bool shown)
    {
        var view = ConsentViewRules.Compose(
            new ConsentViewInputs(
                new ConsentKindInputs(ConsentState.RecordMissing, true, form),
                new ConsentKindInputs(ConsentState.RecordMissing, true, ConsentTextForm.Normal),
                new OwnSessionsStatus(false, true, false, []),
                giveRecorded,
                PlainFolder),
            ConsentCatalogue.Default);

        view.OwnSessions.Notices.Any(notice => notice.Id == "stored-without-record").ShouldBe(shown);
    }

    [Fact]
    public void Notices_Texts_AreThePinnedMessages()
    {
        var blocked = Compose(ConsentState.NotAsked, ConsentState.NotAsked, new OwnSessionsStatus(true, false, false, []));
        var paused = Compose(ConsentState.Given, ConsentState.NotAsked, new OwnSessionsStatus(true, true, false, Raised(true)));

        blocked.OwnSessions.Notices.Select(notice => notice.Text).ShouldBe([UsageHistoryMessages.CannotSwitchOn, UsageHistoryMessages.CannotCheck]);
        paused.OwnSessions.Notices.Select(notice => notice.Text)
            .ShouldBe([UsageHistoryMessages.Paused, UsageHistoryMessages.Resume, UsageHistoryMessages.NotWhilePaused]);
    }

    [Fact]
    public void Banner_TitleAndContext_AreTheFirstSentenceOfPaused()
    {
        var banner = Compose(ConsentState.Given, ConsentState.NotAsked, new OwnSessionsStatus(true, true, false, Raised(true)))
            .OwnSessions.Banner.ShouldNotBeNull();

        var firstSentence = UsageHistoryMessages.Paused[..(UsageHistoryMessages.Paused.IndexOf(". ", StringComparison.Ordinal) + 1)];
        $"{banner.Title}, because {banner.Context}".ShouldBe(firstSentence);
        banner.Title.ShouldBe("Storing usage history is paused");
    }

    [Fact]
    public void Compose_RaisedFolders_GiveLabelsAndTheReasonOfTheBlockText()
    {
        var status = new OwnSessionsStatus(true, true, false,
        [
            new ConfirmedKind(OwnSessionsSource.Claude, OwnFolderResult.OtherOwner),
            new ConfirmedKind(OwnSessionsSource.Copilot, OwnFolderResult.OwnerUnknown),
        ]);
        var block = ConsentTexts.History.Single(entry => entry.OwnSessions is not null).OwnSessions.ShouldNotBeNull();

        var ownSessions = Compose(ConsentState.NotAsked, ConsentState.NotAsked, status).OwnSessions;

        ownSessions.FlagRaised.ShouldBeTrue();
        ownSessions.Confirmable.ShouldBeTrue();
        ownSessions.Raised.ShouldBe(
        [
            new RaisedFolderDto("claude", "other-owner", block.Reasons.Single(r => r.Kind == OwnFolderResult.OtherOwner).Text),
            new RaisedFolderDto("copilot", "owner-unknown", block.Reasons.Single(r => r.Kind == OwnFolderResult.OwnerUnknown).Text),
        ]);
        ownSessions.Block.ShouldBe(new OwnSessionsBlockDto(block.Heading, block.Warning, block.Confirmation, block.Consequence, block.Record));
    }

    [Theory]
    [InlineData(OwnFolderResult.NotFullyQualified, "not-fully-qualified")]
    [InlineData(OwnFolderResult.NotLocal, "not-local")]
    [InlineData(OwnFolderResult.OutsideProfile, "outside-profile")]
    [InlineData(OwnFolderResult.OtherOwner, "other-owner")]
    [InlineData(OwnFolderResult.OwnerUnknown, "owner-unknown")]
    public void OwnSessionsLabels_Kind_IsTheStoredLabel(OwnFolderResult kind, string label) => OwnSessionsLabels.Of(kind).ShouldBe(label);

    public static TheoryData<string, ConsentTextVariant, ConsentTextForm> EveryText()
    {
        var rows = new TheoryData<string, ConsentTextVariant, ConsentTextForm>();
        foreach (var kind in new[] { ConsentKinds.UsageHistory, ConsentKinds.AgentNames })
        {
            foreach (var variant in Enum.GetValues<ConsentTextVariant>())
            {
                foreach (var form in Enum.GetValues<ConsentTextForm>())
                {
                    rows.Add(kind, variant, form);
                }
            }
        }

        return rows;
    }

    /// <summary>The screen shows the parts, the pins hold the whole text: joined again, the parts are that text.</summary>
    [Theory]
    [MemberData(nameof(EveryText))]
    public void Compose_TextParts_JoinToThePinnedText(string kind, ConsentTextVariant variant, ConsentTextForm form)
    {
        var flags = FlagsFor(variant);
        var view = ConsentViewRules.Compose(
            new ConsentViewInputs(
                new ConsentKindInputs(ConsentState.NotAsked, true, form),
                new ConsentKindInputs(ConsentState.NotAsked, false, form),
                new OwnSessionsStatus(false, true, false, []),
                false,
                flags),
            ConsentCatalogue.Default);
        var shown = kind == ConsentKinds.UsageHistory ? view.UsageHistory : view.AgentNames;

        var pinned = ConsentTexts.Get(kind, shown.Version, shown.Revision, variant, form).ShouldNotBeNull();
        var prompt = string.Join(
            "\n\n",
            [shown.Text.Title, shown.Text.VersionLabel, .. shown.Text.Parts.Select(p => p.Label is null ? p.Text : $"{p.Label}: {p.Text}")]);
        var full = string.Join(
            "\n\n",
            [prompt, "More information", .. shown.Text.MoreInformation.Select(s => $"{s.Heading}: {s.Text}")]);

        prompt.ShouldBe(pinned.Prompt);
        full.ShouldBe(pinned.Full);
        shown.Variant.ShouldBe(ConsentLabels.Of(variant));
        shown.Form.ShouldBe(ConsentLabels.Of(form));
        shown.Text.Parts.Select(p => p.Strong).ShouldBe(pinned.Parts.Select(p => p.Strong));
        shown.Text.Parts[0].Strong.ShouldBeTrue();
    }

    private static FolderFlags FlagsFor(ConsentTextVariant variant) => variant switch
    {
        ConsentTextVariant.DefaultFolder => PlainFolder,
        ConsentTextVariant.ConfiguredFolder => new FolderFlags(true, false, false, false),
        ConsentTextVariant.SynchronisedFolder => new FolderFlags(true, true, false, false),
        ConsentTextVariant.SynchronisedDefaultFolder => new FolderFlags(false, true, false, false),
        ConsentTextVariant.NetworkFolder => new FolderFlags(true, false, false, false) { DataRootNetwork = true },
        ConsentTextVariant.NetworkDefaultFolder => new FolderFlags(false, false, false, false) { DataRootNetwork = true },
        _ => throw new ArgumentOutOfRangeException(nameof(variant)),
    };

    private static IReadOnlyList<ConfirmedKind> Raised(bool flag) =>
        flag ? [new ConfirmedKind(OwnSessionsSource.Claude, OwnFolderResult.OtherOwner)] : [];

    private static ConsentViewDto Compose(ConsentState history, ConsentState names, OwnSessionsStatus status, bool dataHeld = false) =>
        ConsentViewRules.Compose(
            new ConsentViewInputs(
                new ConsentKindInputs(history, ConsentRules.PromptAsks(ConsentKinds.UsageHistory, history, dataHeld), ConsentTextForm.Normal),
                new ConsentKindInputs(names, ConsentRules.PromptAsks(ConsentKinds.AgentNames, names, dataHeld), ConsentTextForm.Normal),
                status,
                false,
                PlainFolder),
            ConsentCatalogue.Default);
}
