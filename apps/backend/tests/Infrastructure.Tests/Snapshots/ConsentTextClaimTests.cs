using System.Linq;
using System.Threading.Tasks;
using SessionInsights.Application.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Snapshots;

/// <summary>Claims of the consent texts that only the store can show (#634).</summary>
public sealed class ConsentTextClaimTests
{
    /// <summary>The <c>agent-names</c> text says that the names are stored exactly as written.</summary>
    [Fact]
    public async Task Upsert_Names_StoredVerbatim()
    {
        var fx = new StoreFixture();
        fx.Gate.Given.Add(ConsentKinds.AgentNames);
        await fx.GrantAsync();
        var row = fx.Slice(null, StoreFixture.Day(12, 20));
        string[] written =
        [
            "  Padded  Name With  Spaces  ",
            "MixedCase-Skill",
            "mixedcase-skill",
            "Zo\u00EB-na\u00EFve-\u00E9tude",
            "plugin-name:folder/Skill Name",
        ];

        await fx.UpsertAsync([row], [.. written.Select(name => new NameRecord(row.ContributionId, NameKinds.Skill, name, 1))]);

        fx.StoredNames("2026-12").Select(stored => stored.Name).ShouldBe(written, ignoreOrder: true);
    }
}
