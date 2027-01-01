using System;
using System.Collections.Generic;
using System.Linq;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Application.Tests.Snapshots;

/// <summary>The own-sessions block: part of the versioned usage-history text, shown apart from it while a source folder flag is raised (#634).</summary>
public sealed class OwnSessionsTextTests
{
    private static OwnSessionsText Block() =>
        ConsentTexts.History.Single(entry => entry.Kind == ConsentKinds.UsageHistory && entry.Version == 1).OwnSessions.ShouldNotBeNull();

    public static TheoryData<OwnFolderResult> Results() => new(Enum.GetValues<OwnFolderResult>());

    [Theory]
    [MemberData(nameof(Results))]
    public void OwnSessions_EveryRaisedResultHasAReason(OwnFolderResult result) =>
        Block().Reasons.Count(reason => reason.Kind == result && !string.IsNullOrWhiteSpace(reason.Text))
            .ShouldBe(OwnFolderRules.RaisesFlag(result) ? 1 : 0);

    [Fact]
    public void OwnSessions_BelongsToEveryUsageHistoryEntryAndToNoNamesEntry()
    {
        foreach (var entry in ConsentTexts.History)
        {
            (entry.OwnSessions is not null).ShouldBe(entry.Kind == ConsentKinds.UsageHistory, $"{entry.Kind} v{entry.Version} r{entry.Revision}");
        }
    }

    [Fact]
    public void OwnSessions_ConfirmationIsASeparatePart_AndNoTextHoldsIt()
    {
        var block = Block();

        block.Confirmation.ShouldBe("The session folders Session Insights reads hold only my own sessions.");
        foreach (var entry in ConsentTexts.History)
        {
            foreach (var variant in Enum.GetValues<ConsentTextVariant>())
            {
                foreach (var form in Enum.GetValues<ConsentTextForm>())
                {
                    var full = entry.Text(variant, form).Full;
                    full.ShouldNotContain(block.Confirmation);
                    full.ShouldNotContain(block.Warning);
                }
            }
        }
    }

    [Fact]
    public void OwnSessions_WarnsThatNotEveryFolderCanBeToldToBeYours() =>
        Block().Warning.ShouldContain("Session Insights cannot tell that every session folder it reads is yours.", Case.Sensitive);

    [Theory]
    [InlineData(OwnFolderResult.OtherOwner, "The folder, or the nearest folder above it that exists, belongs to another user or group.")]
    [InlineData(OwnFolderResult.OwnerUnknown, "The owner of the folder, or of the nearest folder above it that exists, could not be read.")]
    [InlineData(OwnFolderResult.NotLocal, "The folder is not on a built-in (fixed) drive, or Session Insights could not open or check it.")]
    [InlineData(OwnFolderResult.NotFullyQualified, "Session Insights cannot use the path of the folder, because it is not a full path on a drive.")]
    public void OwnSessions_GivesTheReasonOfEachResult(OwnFolderResult result, string reason) =>
        Block().Reasons.Single(given => given.Kind == result).Text.ShouldBe(reason);

    [Fact]
    public void Messages_Resume_SaysHowToStoreAgainAndWhatIsAdded()
    {
        UsageHistoryMessages.Resume.ShouldContain("To store again, read the text about usage history again and confirm your session folders.", Case.Sensitive);
        UsageHistoryMessages.Resume.ShouldContain(
            "Sessions from the pause are then added as far as Claude Code and Copilot CLI still keep them, apart from usage from before a Clear.",
            Case.Sensitive);
    }

    [Fact]
    public void Messages_StoredWithoutRecord_SaysNothingNewIsStoredAndHowToDelete()
    {
        UsageHistoryMessages.StoredWithoutRecord.ShouldContain("Usage history is stored, but there is no record of your permission.", Case.Sensitive);
        UsageHistoryMessages.StoredWithoutRecord.ShouldContain("No new usage history is stored.", Case.Sensitive);
        UsageHistoryMessages.StoredWithoutRecord.ShouldContain("You can delete it with Clear.", Case.Sensitive);
    }

    [Fact]
    public void OwnSessions_SaysThePauseAndWhatIsKept()
    {
        var block = Block();

        block.Consequence.ShouldContain("Without this confirmation, Session Insights stores no new usage history.");
        block.Consequence.ShouldContain("storing pauses until it can tell or you confirm again. The pause deletes nothing.");
        block.Record.ShouldContain("which CLI each folder it asked about belongs to, why it asked, and a code made from the folder's location, not the location itself.");
        block.Record.ShouldContain("Switching usage history off deletes those details and the key that makes the codes.");
        block.Record.ShouldContain("The record then still says that you confirmed, and when.");
    }

    [Fact]
    public void OwnSessions_FullHoldsEveryPartInOrder()
    {
        var block = Block();

        block.Full.ShouldBe(string.Join(
            "\n\n",
            [block.Heading, block.Warning, .. block.Reasons.Select(reason => $"{reason.Kind}: {reason.Text}"), block.Confirmation, block.Consequence, block.Record]));
    }

    [Fact]
    public void OwnSessions_HoldsNoForbiddenWord() => ConsentTextClaimTests.ForbiddenIn(Block().Full).ShouldBeEmpty();

    [Fact]
    public void Messages_CannotCheck_DoesNotPromiseThatASettingHelps()
    {
        UsageHistoryMessages.CannotCheck.ShouldContain("If your folders are already like that, changing them does not help");
        UsageHistoryMessages.CannotCheck.ShouldContain("you cannot confirm that it holds only your own sessions");
        UsageHistoryMessages.CannotCheck.ShouldContain(
            "It can check a folder that exists, is on a built-in (fixed) drive, not a removable or network one, can be opened, and is given as a full path that starts with a drive letter, such as C:\\. CLAUDE_CONFIG_DIR",
            Case.Sensitive);
        UsageHistoryMessages.CannotCheck.ShouldContain("After a change, start Session Insights again.", Case.Sensitive);
    }

    [Fact]
    public void Messages_CannotSwitchOn_SaysItCannotBeSwitchedOnNow() =>
        UsageHistoryMessages.CannotSwitchOn.ShouldContain("Usage history cannot be switched on now.", Case.Sensitive);

    [Fact]
    public void Messages_NotWhilePaused_SaysTheActionDoesNotWork() =>
        UsageHistoryMessages.NotWhilePaused.ShouldContain("This does not work while storing usage history is paused.", Case.Sensitive);

    [Fact]
    public void Messages_Paused_SaysNothingIsDeletedAndWhatStays()
    {
        UsageHistoryMessages.Paused.ShouldContain(
            "Storing usage history is paused, because Session Insights cannot tell that every session folder it reads is yours.", Case.Sensitive);
        UsageHistoryMessages.Paused.ShouldContain("No new figures or names are stored.", Case.Sensitive);
        UsageHistoryMessages.Paused.ShouldContain("The pause deletes nothing");
        UsageHistoryMessages.Paused.ShouldContain("also sessions that Session Insights started itself and otherwise removes");
        UsageHistoryMessages.Paused.ShouldContain("You can still use Clear or switch usage history off.");
    }

    /// <summary>The names are read from the class, so that a new message fails until it has a pin.</summary>
    private static Dictionary<string, string> Messages() => typeof(UsageHistoryMessages)
        .GetFields()
        .Where(field => field.IsLiteral)
        .ToDictionary(field => field.Name, field => (string)field.GetRawConstantValue()!);

    [Fact]
    public void Messages_MatchPins()
    {
        var actual = Messages().ToDictionary(message => message.Key, message => ConsentTextGuard.Sha256Hex(message.Value));

        actual.Count.ShouldBe(23);
        var mismatches = actual
            .Where(pair => !ConsentTextPins.Messages.TryGetValue(pair.Key, out var pin) || pin != pair.Value)
            .Select(pair => $"{pair.Key} actual {pair.Value}")
            .Concat(ConsentTextPins.Messages.Keys.Except(actual.Keys).Select(key => $"{key} has a pin but no message"))
            .ToList();
        mismatches.ShouldBeEmpty("a message changed or a pin is missing; re-pin it on purpose");
    }

    [Theory]
    [InlineData(UsageHistoryMessages.WithdrawalNotSavedNewer)]
    [InlineData(UsageHistoryMessages.NamesWithdrawalNotSavedNewer)]
    public void WithdrawalNotSavedWithANewerRecord_SaysTheEarlierPermissionCountsAgain(string message) =>
        message.ShouldEndWith("After the update your earlier permission counts again, and storing goes on until you withdraw again.");

    [Fact]
    public void Messages_HoldNoForbiddenWord()
    {
        foreach (var message in Messages())
        {
            ConsentTextClaimTests.ForbiddenIn(message.Value).ShouldBeEmpty(message.Key);
        }
    }
}
