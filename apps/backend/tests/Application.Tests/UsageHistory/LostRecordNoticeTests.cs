using System.Linq;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Application.UsageHistory;
using Shouldly;
using Xunit;

namespace SessionInsights.Application.Tests.UsageHistory;

/// <summary>The notices for stored data without a record of the permission (#711). They follow the facts on disk, not the state name.</summary>
public sealed class LostRecordNoticeTests
{
    [Theory]
    [InlineData(true, false, false, true)]
    [InlineData(false, false, false, false)]
    [InlineData(true, true, false, false)]
    [InlineData(true, false, true, false)]
    public void Notices_UsageHistory_ForHeldRowsWithoutAGiveOrWithdrawal(bool held, bool giveRecorded, bool withdrawn, bool shown) =>
        Ids(historyHeld: held, giveRecorded: giveRecorded, withdrawn: withdrawn).Contains("record-lost").ShouldBe(shown);

    [Theory]
    [InlineData(true, false, false, true)]
    [InlineData(false, false, false, false)]
    [InlineData(true, true, false, false)]
    [InlineData(true, false, true, false)]
    public void Notices_Names_ForHeldNamesWithoutAnAnswerOrUnfinishedWithdrawal(bool held, bool answered, bool historyWithdrawn, bool shown) =>
        Ids(namesHeld: held, namesAnswered: answered, giveRecorded: !historyWithdrawn, withdrawn: historyWithdrawn)
            .Contains("names-record-lost").ShouldBe(shown);

    [Theory]
    [InlineData(ConsentState.RecordMissing)]
    [InlineData(ConsentState.RecordUnreadable)]
    [InlineData(ConsentState.Declined)]
    public void Notices_UsageHistory_WhateverTheStateName(ConsentState state) =>
        Ids(historyHeld: true, state: state).ShouldContain("record-lost");

    [Fact]
    public void Notices_HistoryLostAndNamesHeld_SaysOnlyTheHistoryOne()
    {
        var ids = Ids(historyHeld: true, namesHeld: true);

        ids.ShouldContain("record-lost");
        ids.ShouldNotContain("names-record-lost");
    }

    [Fact]
    public void Notices_FolderCannotBeChecked_StillSaysSo()
    {
        var ids = Ids(historyHeld: true, status: new OwnSessionsStatus(true, false, false, []));

        ids.ShouldContain("cannot-check");
        ids.ShouldContain("record-lost");
    }

    [Fact]
    public void Notices_Texts_AreThePinnedMessages()
    {
        var history = View(historyHeld: true).OwnSessions.Notices;
        var names = View(namesHeld: true, giveRecorded: true).OwnSessions.Notices;

        history.Single(notice => notice.Id == "record-lost").Text.ShouldBe(UsageHistoryMessages.RecordLost);
        names.Single(notice => notice.Id == "names-record-lost").Text.ShouldBe(UsageHistoryMessages.NamesRecordLost);
    }

    [Fact]
    public void Messages_SayWhatHappenedInTheSecondSentence()
    {
        // Home shows the first two sentences, so the second one has to say what happened in every state that sends the notice.
        Sentences(UsageHistoryMessages.NamesRecordLost)[0].ShouldBe("Names of subagents, skills and plugins are still stored");
        Sentences(UsageHistoryMessages.RecordLost)[1].ShouldBe("The file with your answers is missing, cannot be read or holds no permission for it");
        Sentences(UsageHistoryMessages.NamesRecordLost)[1].ShouldBe("The file with your answers is missing, cannot be read or holds no permission for them");
    }

    private static string[] Sentences(string text) => text.Split(". ");

    private static string[] Ids(
        bool historyHeld = false,
        bool namesHeld = false,
        bool giveRecorded = false,
        bool withdrawn = false,
        bool namesAnswered = false,
        ConsentState state = ConsentState.RecordMissing,
        OwnSessionsStatus? status = null) =>
        [.. View(historyHeld, namesHeld, giveRecorded, withdrawn, namesAnswered, state, status).OwnSessions.Notices.Select(notice => notice.Id)];

    private static ConsentViewDto View(
        bool historyHeld = false,
        bool namesHeld = false,
        bool giveRecorded = false,
        bool withdrawn = false,
        bool namesAnswered = false,
        ConsentState state = ConsentState.RecordMissing,
        OwnSessionsStatus? status = null) =>
        ConsentViewRules.Compose(
            new ConsentViewInputs(
                new ConsentKindInputs(state, true, FormOf(historyHeld)),
                new ConsentKindInputs(state, true, FormOf(namesHeld)),
                status ?? new OwnSessionsStatus(false, true, false, []),
                giveRecorded,
                new FolderFlags(false, false, false, false),
                withdrawn,
                namesAnswered),
            ConsentCatalogue.Default);

    private static ConsentTextForm FormOf(bool held) => held ? ConsentTextForm.StoredData : ConsentTextForm.Normal;
}
