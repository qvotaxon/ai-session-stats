using System.Linq;
using SessionInsights.Infrastructure.Common;
using SessionInsights.Infrastructure.Tests.Common;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Insights;

/// <summary>The uninstall removal over the files of the insights stores (issue #626, correction 6).</summary>
public sealed class OwnDataRemovalInsightsTests
{
    private const string Row = """{"source":"claude","sessionId":"s","saltId":"x","promptId":"p","day":"2026-12-01","schemaVersion":1}""";
    private const string Salt = """{"saltId":"x","salt":"c2FsdA==","schemaVersion":1}""";
    private const string SaltTemp = @"insights\insights-salt.json.0123456789abcdef0123456789abcdef.tmp";

    private readonly OwnDataRemovalFixture f = new();

    [Fact]
    public void Run_RemovesEveryInsightsFileAndFolder()
    {
        f.Add(@"prompts\2026-12.jsonl", Row + "\n");
        f.Add(@"prompts\2026-11.jsonl", Row.Replace("\"schemaVersion\":1", "\"schemaVersion\":2") + "\n");
        f.Add(@"prompts\2026-12.jsonl.tmp", "{\"promptId\":\"half");
        f.Add(@"prompts\cleared.json", OwnDataRemovalFixture.Cleared);
        f.Add(@"prompts\cleared.json.tmp");
        f.Add(@"insights\insights-salt.json", Salt);
        f.Add(SaltTemp);
        f.Add("prompts.lock");
        f.Add("prompts.delete-pending", OwnDataRemovalFixture.Cleared);
        f.Add("prompts.delete-pending.tmp");

        var result = f.Run();

        result.Outcome.ShouldBe(OwnDataRemovalOutcome.Removed);
        result.Left.ShouldBeEmpty();
        f.Files().ShouldBeEmpty();
        f.Has("prompts").ShouldBeFalse();
        f.Has("insights").ShouldBeFalse();
    }

    [Theory]
    [InlineData(@"prompts\2026-12.jsonl", "{\"recipe\":\"soup\"}")]
    [InlineData(@"prompts\cleared.json", "{\"recipe\":\"soup\"}")]
    [InlineData(@"insights\insights-salt.json", "{\"recipe\":\"soup\"}")]
    [InlineData("prompts.delete-pending", "buy milk")]
    [InlineData("prompts.lock", "buy milk")]
    public void Run_SomebodyElsesFileUnderOurName_StaysAndIsNamed(string path, string content)
    {
        f.Add(path, content);

        var result = f.Run();

        f.Has(path).ShouldBeTrue();
        result.Left.ShouldNotBeEmpty();
    }

    [Fact]
    public void Run_ForeignFileInOurFolders_StaysAndIsNamed()
    {
        f.Add(@"prompts\2026-12.jsonl", Row + "\n");
        f.Add(@"prompts\notes.txt", "mine");
        f.Add(@"insights\insights-salt.json", Salt);
        f.Add(@"insights\notes.txt", "mine");

        var result = f.Run();

        f.Files().Count.ShouldBe(2);
        result.Left.Order().ShouldBe([@"insights\notes.txt", @"prompts\notes.txt"]);
    }

    [Theory]
    [InlineData("prompts")]
    [InlineData("insights")]
    public void Run_LinkedFolder_IsNotFollowed(string folder)
    {
        f.Add(folder + @"\2026-12.jsonl", Row + "\n");
        f.Add(folder + @"\insights-salt.json", Salt);
        f.Links.LinkFromCall[f.At(folder)] = 1;

        var result = f.Run();

        f.Files().Count.ShouldBe(2);
        result.Left.ShouldContain(folder);
    }
}
