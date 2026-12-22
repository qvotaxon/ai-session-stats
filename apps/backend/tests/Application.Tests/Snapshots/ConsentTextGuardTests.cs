using System;
using System.Collections.Generic;
using System.Linq;
using SessionInsights.Application.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Application.Tests.Snapshots;

public sealed class ConsentTextGuardTests
{
    private const string Kind = ConsentKinds.UsageHistory;

    private static ConsentTextEntry Entry(
        int version = 1,
        int revision = 1,
        ConsentTextClass? textClass = null,
        string? reason = null,
        string? confirmation = null,
        string? released = null,
        string wording = "w",
        string kind = Kind)
    {
        var cls = textClass ?? (version == 1 && revision == 1 ? ConsentTextClass.Initial : revision > 1 ? ConsentTextClass.Editorial : ConsentTextClass.Material);
        var why = reason ?? (cls == ConsentTextClass.Initial ? "Initial text" : cls == ConsentTextClass.Editorial ? "E1: wording" : "M1: new purpose");
        return new ConsentTextEntry(
            kind, version, revision, cls, why, confirmation, released,
            (variant, form) => new ConsentText("Title", "covers", "used", wording + variant + form, "grant", "not grant", "off", null));
    }

    private static ConsentTextEntry Confirmed(int version = 1, int revision = 1, string? released = null, string wording = "w") =>
        Entry(version, revision, confirmation: "#615 2026-12-21", released: released, wording: wording);

    private static (Dictionary<string, string> Text, Dictionary<string, string> Record) PinsOf(IEnumerable<ConsentTextEntry> history)
    {
        var text = new Dictionary<string, string>();
        var record = new Dictionary<string, string>();
        foreach (var entry in history)
        {
            record[ConsentTextGuard.RecordKey(entry)] = ConsentTextGuard.RecordHash(entry);
            foreach (var variant in Enum.GetValues<ConsentTextVariant>())
            {
                foreach (var form in Enum.GetValues<ConsentTextForm>())
                {
                    text[ConsentTextGuard.TextKey(entry, variant, form)] = ConsentTextGuard.TextHash(entry, variant, form);
                }
            }
        }

        return (text, record);
    }

    private static List<string> Check(IReadOnlyList<ConsentTextEntry> history, IReadOnlyList<ConsentTextEntry>? pinnedAs = null)
    {
        var (text, record) = PinsOf(pinnedAs ?? history);
        return ConsentTextGuard.Violations(history, text, record);
    }

    private static void ShouldFailWith(List<string> violations, string rule) =>
        violations.ShouldContain(message => message.StartsWith(rule + ":", StringComparison.Ordinal), $"expected a {rule} violation, got: {string.Join(" / ", violations)}");

    [Fact]
    public void ConsentTextGuard_ReleasedTextChanged_Fails()
    {
        ShouldFailWith(Check([Confirmed(released: "1.12.0", wording: "changed")], [Confirmed(released: "1.12.0")]), "G2");
    }

    [Fact]
    public void ConsentTextGuard_UnreleasedTextChangedPinNotUpdated_Fails()
    {
        ShouldFailWith(Check([Entry(wording: "changed")], [Entry()]), "G3");
    }

    [Fact]
    public void ConsentTextGuard_RecordFieldChanged_Fails()
    {
        ShouldFailWith(Check([Entry(confirmation: "#615 2026-12-21")], [Entry()]), "G9");
    }

    [Fact]
    public void ConsentTextGuard_ReleasedCleared_Fails()
    {
        ShouldFailWith(Check([Confirmed()], [Confirmed(released: "1.12.0")]), "G9");
    }

    [Fact]
    public void ConsentTextGuard_EntryWithoutPin_Fails()
    {
        ShouldFailWith(Check([Entry(), Confirmed(1, 2)], [Entry()]), "G1");
    }

    [Fact]
    public void ConsentTextGuard_PinWithoutEntry_Fails()
    {
        ShouldFailWith(Check([Entry()], [Entry(), Confirmed(1, 2)]), "G1");
    }

    [Fact]
    public void ConsentTextGuard_MissingReason_Fails()
    {
        ShouldFailWith(Check([Entry(reason: " ")]), "G4");
    }

    [Fact]
    public void ConsentTextGuard_EditorialWithMCode_Fails()
    {
        ShouldFailWith(Check([Entry(), Confirmed(1, 2) with { Reason = "M1: new purpose" }]), "G4");
    }

    [Fact]
    public void ConsentTextGuard_MaterialWithECode_Fails()
    {
        ShouldFailWith(Check([Entry(), Entry(2, 1) with { Reason = "E2: wording" }]), "G4");
    }

    [Fact]
    public void ConsentTextGuard_InitialOnLaterEntry_Fails()
    {
        ShouldFailWith(Check([Entry(), Entry(2, 1, ConsentTextClass.Initial, "Initial text")]), "G4");
    }

    [Fact]
    public void ConsentTextGuard_MaterialRevision_Fails()
    {
        ShouldFailWith(Check([Entry(), Entry(1, 2, ConsentTextClass.Material, "M3: new recipient")]), "G5");
    }

    [Fact]
    public void ConsentTextGuard_EditorialVersion_Fails()
    {
        ShouldFailWith(Check([Entry(), Entry(2, 1, ConsentTextClass.Editorial, "E1: wording", "#615 2026-12-21")]), "G5");
    }

    [Fact]
    public void ConsentTextGuard_FirstEntryNotInitial_Fails()
    {
        ShouldFailWith(Check([Entry(1, 1, ConsentTextClass.Material, "M1: new purpose")]), "G5");
    }

    [Fact]
    public void ConsentTextGuard_GapInRevisions_Fails()
    {
        ShouldFailWith(Check([Entry(), Confirmed(1, 3)]), "G6");
    }

    [Fact]
    public void ConsentTextGuard_GapInVersions_Fails()
    {
        ShouldFailWith(Check([Entry(), Entry(3, 1)]), "G6");
    }

    [Fact]
    public void ConsentTextGuard_EditorialUnconfirmed_Fails()
    {
        ShouldFailWith(Check([Entry(), Entry(1, 2)]), "G7");
    }

    [Fact]
    public void ConsentTextGuard_ReleasedUnconfirmed_Fails()
    {
        ShouldFailWith(Check([Entry(released: "1.12.0")]), "G7");
    }

    [Fact]
    public void ConsentTextGuard_UnreleasedInitialUnconfirmed_Passes()
    {
        Check([Entry()]).ShouldBeEmpty();
    }

    [Fact]
    public void ConsentTextGuard_MalformedConfirmation_Fails()
    {
        ShouldFailWith(Check([Entry(confirmation: "yes")]), "G7");
    }

    [Theory]
    [InlineData("1.12.0-preview.3")]
    [InlineData("v1.12.0")]
    [InlineData("1.12")]
    public void ConsentTextGuard_ReleasedNotAStableVersion_Fails(string released)
    {
        ShouldFailWith(Check([Confirmed(released: released)]), "G7");
    }

    [Theory]
    [InlineData("1.12.0\n")]
    [InlineData("1.12.\u0660")]
    [InlineData("\u0661.12.0")]
    public void ConsentTextGuard_ReleasedWithNewlineOrNonAsciiDigit_Fails(string released)
    {
        ShouldFailWith(Check([Confirmed(released: released)]), "G7");
    }

    [Theory]
    [InlineData("#615 2026-12-21\n")]
    [InlineData("#\u0666\u0661\u0665 2026-12-21")]
    [InlineData("#615 2026-12-2\u0661")]
    public void ConsentTextGuard_ConfirmationWithNewlineOrNonAsciiDigit_Fails(string confirmation)
    {
        ShouldFailWith(Check([Entry(confirmation: confirmation)]), "G7");
    }

    [Fact]
    public void ConsentTextGuard_ReleasedAfterUnreleasedPredecessor_Fails()
    {
        ShouldFailWith(Check([Confirmed(), Confirmed(1, 2, released: "1.12.0")]), "G8");
    }

    [Fact]
    public void ConsentTextGuard_NewEditorialRevisionWithRecords_Passes()
    {
        Check([Confirmed(released: "1.12.0"), Confirmed(1, 2)]).ShouldBeEmpty();
    }

    [Fact]
    public void ConsentTextGuard_ReleasedMaterialVersion_Passes()
    {
        Check([Confirmed(released: "1.12.0"), Entry(2, 1, confirmation: "#700 2026-12-30", released: "1.13.0")]).ShouldBeEmpty();
    }

    private static ConsentTextEntry WithBlock(string wording = "w", string? released = null) =>
        Entry(confirmation: "#615 2026-12-21", released: released) with
        {
            OwnSessions = new OwnSessionsText("Heading", wording, [], "confirmation", "consequence", "record"),
        };

    private static List<string> CheckBlock(ConsentTextEntry history, ConsentTextEntry? pinnedAs)
    {
        var (text, record) = PinsOf([history]);
        var blocks = pinnedAs is null
            ? new Dictionary<string, string>()
            : new Dictionary<string, string> { [ConsentTextGuard.RecordKey(pinnedAs)] = ConsentTextGuard.BlockHash(pinnedAs) };
        return ConsentTextGuard.Violations([history], text, record, blocks);
    }

    [Fact]
    public void ConsentTextGuard_BlockPinMissing_Fails()
    {
        ShouldFailWith(CheckBlock(WithBlock(), pinnedAs: null), "G1");
    }

    [Fact]
    public void ConsentTextGuard_BlockPinWithoutBlock_Fails()
    {
        ShouldFailWith(CheckBlock(Confirmed(), pinnedAs: WithBlock()), "G1");
    }

    [Fact]
    public void ConsentTextGuard_ReleasedBlockChanged_Fails()
    {
        ShouldFailWith(CheckBlock(WithBlock("changed", "1.12.0"), WithBlock(released: "1.12.0")), "G2");
    }

    [Fact]
    public void ConsentTextGuard_UnreleasedBlockChanged_Fails()
    {
        ShouldFailWith(CheckBlock(WithBlock("changed"), WithBlock()), "G3");
    }

    [Fact]
    public void ConsentTexts_MatchBlockPins()
    {
        ConsentTextGuard.Violations(ConsentTexts.History, ConsentTextPins.Text, ConsentTextPins.Records, ConsentTextPins.Blocks).ShouldBeEmpty();
    }

    [Fact]
    public void ConsentTexts_MatchPinsAndRecords()
    {
        ConsentTextGuard.Violations(ConsentTexts.History, ConsentTextPins.Text, ConsentTextPins.Records).ShouldBeEmpty();
    }
}
