using System;
using System.IO;
using System.Linq;
using System.Text;
using SessionInsights.Application.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Application.Tests.Snapshots;

/// <summary>
/// The appendix <c>docs/privacy/consent-texts-v1.md</c> is rendered from the code (#634). When a text changes, this test writes the new
/// rendering to the test output folder: copy that file over the document, never retype it.
/// </summary>
public sealed class ConsentTextAppendixTests
{
    private const string Document = "consent-texts-v1.md";
    private const string Rendered = "consent-texts-v1.rendered.md";

    [Fact]
    public void ConsentTextAppendix_EqualsTheCode()
    {
        var rendered = Render();
        var document = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, Document)).ReplaceLineEndings("\n");

        if (document != rendered)
        {
            var target = Path.Combine(AppContext.BaseDirectory, Rendered);
            File.WriteAllText(target, rendered);
            Assert.Fail($"docs/privacy/{Document} differs from the code. Copy {target} over it.");
        }

        document.ShouldBe(rendered);
    }

    private static string Render()
    {
        var page = new StringBuilder();
        void Add(string block) => page.Append(block).Append("\n\n");

        Add("# Consent texts `usage-history` v1 and `agent-names` v1");
        Add("> **AI-assisted wording, not legal advice.** An AI agent wrote these texts (#634). This page is not the review of #653 (F1), "
            + "and it makes no statement that consent is enough or that the app meets any law.");
        Add("This page is rendered from the code, and shows the code of the same commit as this file: the test "
            + "`ConsentTextAppendix_EqualsTheCode` fails when the two differ. The consent prompt and the Usage history card in Settings show these texts (#555).");
        Add("Contents: the 24 consent texts (2 kinds, 6 variants, 2 forms), each with the prompt and the \"More information\" layer; "
            + "the own-sessions block; and the status messages.");

        foreach (var entry in ConsentTexts.History)
        {
            Add($"## `{entry.Kind}`, version {entry.Version}, revision {entry.Revision}");
            foreach (var variant in Enum.GetValues<ConsentTextVariant>())
            {
                foreach (var form in Enum.GetValues<ConsentTextForm>())
                {
                    Add($"### `{entry.Kind}`: {variant}, {form}");
                    Add($"Shown when {Condition(variant)}, and {Condition(form)}.");
                    Add("---");
                    Add(entry.Text(variant, form).Full);
                    Add("---");
                }
            }
        }

        foreach (var entry in ConsentTexts.History.Where(entry => entry.OwnSessions is not null))
        {
            Add($"## Own-sessions block of `{entry.Kind}`, version {entry.Version}, revision {entry.Revision}");
            Add("Shown with that text, apart from \"Keep\", only while a session folder raises a flag. It is not part of the texts above. "
                + "The confirmation is unticked. A reason is shown only for a folder it applies to; the word before its colon is the "
                + "name of the case in the code and is not shown. The reasons `NotLocal` and `NotFullyQualified` mean the folder cannot be "
                + "confirmed: they are shown with the `CannotCheck` message instead, and never with this block.");
            Add("---");
            Add(entry.OwnSessions!.Full);
            Add("---");
        }

        Add("## Status messages");
        Add("They are not consent texts: no answer is recorded for them and they have no version.");
        Message("CannotSwitchOn", "when a flag is raised, a folder cannot be confirmed and the state is not given", UsageHistoryMessages.CannotSwitchOn);
        Message("CannotCheck", "when a flag is raised and a folder cannot be confirmed, in any state; no confirmation box is shown", UsageHistoryMessages.CannotCheck);
        Message("Paused", "when the state is given, a flag is raised and the latest confirmation does not cover it", UsageHistoryMessages.Paused);
        Message("Resume", "with `Paused`, when the raised folders can be confirmed", UsageHistoryMessages.Resume);
        Message("NotWhilePaused", "beside \"Start a new project key\", while paused", UsageHistoryMessages.NotWhilePaused);
        Message("StoredWithoutRecord", "when usage history is stored, a withdrawal of it did not finish and no permission for it is on record", UsageHistoryMessages.StoredWithoutRecord);
        Message("RecordLost", "when usage history is stored and no permission or withdrawal for it is on record", UsageHistoryMessages.RecordLost);
        Message("NamesRecordLost", "when names are stored, no permission or withdrawal for them is on record and the `RecordLost` message does not show", UsageHistoryMessages.NamesRecordLost);
        Message("HistoryEarlierPermission", "while a new text about usage history is not answered or was declined", UsageHistoryMessages.HistoryEarlierPermission);
        Message("NamesEarlierPermission", "while a new text about names is not answered or was declined", UsageHistoryMessages.NamesEarlierPermission);
        Message("RecordCannotOpen", "while the file with the answers cannot be opened", UsageHistoryMessages.RecordCannotOpen);
        Message("RecordNewer", "while the file with the answers is from a newer version", UsageHistoryMessages.RecordNewer);
        Message("RestartNeeded", "when usage history is given and the start-up work of the consent layer is not done", UsageHistoryMessages.RestartNeeded);
        Message("AnswerNotSavedCannotOpen", "when an answer is refused because the file with the answers cannot be opened", UsageHistoryMessages.AnswerNotSavedCannotOpen);
        Message("AnswerNotSavedNewer", "when an answer is refused because the file with the answers is from a newer version", UsageHistoryMessages.AnswerNotSavedNewer);
        Message("WithdrawalNotSaved", "when a withdrawal of usage history could not be saved", UsageHistoryMessages.WithdrawalNotSaved);
        Message("NamesWithdrawalNotSaved", "when a withdrawal of names could not be saved", UsageHistoryMessages.NamesWithdrawalNotSaved);
        Message("WithdrawalNotSavedCannotOpen", "as `WithdrawalNotSaved`, while the file with the answers cannot be opened", UsageHistoryMessages.WithdrawalNotSavedCannotOpen);
        Message("NamesWithdrawalNotSavedCannotOpen", "as `NamesWithdrawalNotSaved`, while the file with the answers cannot be opened", UsageHistoryMessages.NamesWithdrawalNotSavedCannotOpen);
        Message("WithdrawalNotSavedNewer", "as `WithdrawalNotSaved`, while the file with the answers is from a newer version", UsageHistoryMessages.WithdrawalNotSavedNewer);
        Message("NamesWithdrawalNotSavedNewer", "as `NamesWithdrawalNotSaved`, while the file with the answers is from a newer version", UsageHistoryMessages.NamesWithdrawalNotSavedNewer);
        Message("DeletionUnfinished", "when usage history is withdrawn and something of it is still held", UsageHistoryMessages.DeletionUnfinished);
        Message("DeletionUnknown", "when usage history is withdrawn and the files cannot be listed", UsageHistoryMessages.DeletionUnknown);

        return page.ToString().TrimEnd('\n') + "\n";

        void Message(string name, string shownWhen, string text)
        {
            Add($"### `{name}`");
            Add($"Shown {shownWhen}.");
            Add("---");
            Add(text);
            Add("---");
        }
    }

    private static string Condition(ConsentTextVariant variant) => variant switch
    {
        ConsentTextVariant.DefaultFolder => "the data is in the default folder",
        ConsentTextVariant.ConfiguredFolder => "the data is in a configured folder",
        ConsentTextVariant.SynchronisedFolder => "the data is in a configured folder that looks synchronised",
        ConsentTextVariant.SynchronisedDefaultFolder => "the data is in the default folder and that folder looks synchronised",
        ConsentTextVariant.NetworkFolder => "the data is in a configured folder on a network location",
        ConsentTextVariant.NetworkDefaultFolder => "the data is in the default folder and that folder is on a network location",
        _ => throw new ArgumentOutOfRangeException(nameof(variant)),
    };

    private static string Condition(ConsentTextForm form) => form switch
    {
        ConsentTextForm.Normal => "no data of this kind is stored yet",
        ConsentTextForm.StoredData => "data of this kind is already stored",
        _ => throw new ArgumentOutOfRangeException(nameof(form)),
    };
}
