using System.Collections.Generic;
using System.Linq;
using SessionInsights.Application.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Application.Tests.Snapshots;

public sealed class ConsentTextHistoryTests
{
    private static readonly string[] Kinds = [ConsentKinds.UsageHistory, ConsentKinds.AgentNames];

    [Fact]
    public void ConsentCatalogue_Default_VersionAndRevisionPerKindFromHistory()
    {
        foreach (var kind in Kinds)
        {
            var entries = ConsentTexts.History.Where(entry => entry.Kind == kind).ToList();
            var version = entries.Max(entry => entry.Version);
            ConsentCatalogue.Default.CurrentVersion(kind).ShouldBe(version);
            ConsentCatalogue.Default.CurrentRevision(kind).ShouldBe(entries.Where(entry => entry.Version == version).Max(entry => entry.Revision));
        }
    }

    [Fact]
    public void ConsentCatalogue_NoRevisions_LatestRevisionIsOne()
    {
        var versions = new Dictionary<string, int> { [ConsentKinds.UsageHistory] = 2 };
        new ConsentCatalogue(versions).LatestRevision(ConsentKinds.UsageHistory, 2).ShouldBe(1);
        new ConsentCatalogue(versions, new Dictionary<(string, int), int>()).CurrentRevision(ConsentKinds.UsageHistory).ShouldBe(1);
    }

    [Fact]
    public void ConsentCatalogue_RevisionsGiven_ReportsThemPerKindAndVersion()
    {
        var catalogue = new ConsentCatalogue(
            new Dictionary<string, int> { [ConsentKinds.UsageHistory] = 1 },
            new Dictionary<(string, int), int> { [(ConsentKinds.UsageHistory, 1)] = 3 });
        catalogue.CurrentRevision(ConsentKinds.UsageHistory).ShouldBe(3);
        catalogue.LatestRevision(ConsentKinds.UsageHistory, 2).ShouldBe(1);
    }

    [Fact]
    public void ConsentCatalogue_OneKindAtV2_OtherStaysV1()
    {
        var catalogue = new ConsentCatalogue(new Dictionary<string, int>
        {
            [ConsentKinds.UsageHistory] = 2,
            [ConsentKinds.AgentNames] = ConsentCatalogue.Default.CurrentVersion(ConsentKinds.AgentNames),
        });
        catalogue.CurrentVersion(ConsentKinds.UsageHistory).ShouldBe(2);
        catalogue.CurrentVersion(ConsentKinds.AgentNames).ShouldBe(1);
    }

    [Fact]
    public void ConsentTexts_EveryEntry_ResolvesForEveryVariantAndForm()
    {
        foreach (var entry in ConsentTexts.History)
        {
            foreach (var variant in System.Enum.GetValues<ConsentTextVariant>())
            {
                foreach (var form in System.Enum.GetValues<ConsentTextForm>())
                {
                    ConsentTexts.Get(entry.Kind, entry.Version, entry.Revision, variant, form).ShouldNotBeNull();
                }
            }
        }
    }

    [Fact]
    public void ConsentTexts_UnknownVersionOrRevision_ReturnsNull()
    {
        foreach (var kind in Kinds)
        {
            ConsentTexts.Get(kind, 99, 1, ConsentTextVariant.DefaultFolder, ConsentTextForm.Normal).ShouldBeNull();
            ConsentTexts.Get(kind, 1, 99, ConsentTextVariant.DefaultFolder, ConsentTextForm.Normal).ShouldBeNull();
            ConsentTexts.Get(kind, 99, ConsentTextVariant.DefaultFolder).ShouldBeNull();
        }

        ConsentTexts.Get("no-such-kind", 1, 1, ConsentTextVariant.DefaultFolder, ConsentTextForm.Normal).ShouldBeNull();
    }

    [Fact]
    public void ConsentTexts_LatestRevisionLookup_EqualsExactLookup()
    {
        foreach (var entry in ConsentTexts.History)
        {
            var latest = ConsentCatalogue.Default.LatestRevision(entry.Kind, entry.Version);
            foreach (var variant in System.Enum.GetValues<ConsentTextVariant>())
            {
                ConsentTexts.Get(entry.Kind, entry.Version, variant)!.Full
                    .ShouldBe(ConsentTexts.Get(entry.Kind, entry.Version, latest, variant, ConsentTextForm.Normal)!.Full);
                ConsentTexts.Get(entry.Kind, entry.Version, variant, storedDataExists: true)!.Full
                    .ShouldBe(ConsentTexts.Get(entry.Kind, entry.Version, latest, variant, ConsentTextForm.StoredData)!.Full);
            }
        }
    }
}
