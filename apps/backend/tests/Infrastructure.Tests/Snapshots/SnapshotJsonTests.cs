using System;
using System.Text.Json;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Snapshots;

public sealed class SnapshotJsonTests
{
    private static readonly ContributionIdBuilder Ids = new();

    private static ContributionRecord Row(string? sessionTotalKind, string? model = null) => new()
    {
        ContributionId = sessionTotalKind is null
            ? Ids.ForSlice("claude", "s1", ContributionId.MainFileKey, new DateOnly(2026, 12, 20), model)
            : Ids.ForSessionTotal("copilot", "s1", sessionTotalKind),
        Source = sessionTotalKind is null ? "claude" : "copilot",
        SessionId = "s1",
        Day = new DateOnly(2026, 12, 20),
        Model = model,
        SessionTotalKind = sessionTotalKind,
        InputTokens = 10,
        ProjectHash = "p",
        SaltId = "salt",
        ReadKind = ReadKind.Complete,
        SchemaVersion = 1,
        FileKey = sessionTotalKind is null ? ContributionId.MainFileKey : null,
    };

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement;

    [Fact]
    public void Serialize_SliceRow_HasNoIsSessionTotalKey()
    {
        var json = Parse(SnapshotJson.Serialize(Row(null, "m1")));

        json.TryGetProperty("isSessionTotal", out _).ShouldBeFalse();
        json.TryGetProperty("sessionTotalKind", out _).ShouldBeFalse();
    }

    [Fact]
    public void Serialize_SessionTotalRow_HasSessionTotalKindAndNoIsSessionTotalKey()
    {
        const string kind = "model:m1";
        var json = Parse(SnapshotJson.Serialize(Row(kind)));

        json.GetProperty("sessionTotalKind").GetString().ShouldBe(kind);
        json.TryGetProperty("isSessionTotal", out _).ShouldBeFalse();
    }

    [Fact]
    public void RoundTrip_SessionTotalRow_IsSessionTotalTrueAndKindEqualsIdKind()
    {
        const string kind = "model:m1";
        SnapshotJson.TryParse(SnapshotJson.Serialize(Row(kind)), out ContributionRecord? back).ShouldBeTrue();

        back!.IsSessionTotal.ShouldBeTrue();
        back.SessionTotalKind.ShouldBe(kind);
        // The kind is the text that went into the contributionId, so the id can be checked against it.
        Ids.ForSessionTotal(back.Source, back.SessionId, back.SessionTotalKind!).ShouldBe(back.ContributionId);
    }

    [Fact]
    public void Read_RowWithoutSessionTotalKind_IsSliceRow()
    {
        var line = """{"contributionId":"abc","source":"claude","sessionId":"s1","day":"2026-12-20","projectHash":"p","saltId":"salt","readKind":"complete","schemaVersion":1}""";

        SnapshotJson.TryParse(line, out ContributionRecord? row).ShouldBeTrue();

        row!.SessionTotalKind.ShouldBeNull();
        row.IsSessionTotal.ShouldBeFalse();
    }

    [Theory]
    [InlineData("""{"contributionId":"abc","source":"claude","sessionId":"s1","day":"2026-12-20","projectHash":"p","saltId":"salt","readKind":"complete","schemaVersion":1,"isSessionTotal":true}""", false)]
    [InlineData("""{"contributionId":"abc","source":"claude","sessionId":"s1","day":"2026-12-20","projectHash":"p","saltId":"salt","readKind":"complete","schemaVersion":1,"sessionTotalKind":"nano-aiu","isSessionTotal":false}""", true)]
    public void Read_RowWithStoredIsSessionTotal_ValueIgnored(string line, bool expected)
    {
        SnapshotJson.TryParse(line, out ContributionRecord? row).ShouldBeTrue();

        row!.IsSessionTotal.ShouldBe(expected);
    }

    [Fact]
    public void Serialize_Row_HasNoFileKey()
    {
        var text = SnapshotJson.Serialize(Row(null, "m1"));

        text.ShouldNotContain("fileKey", Case.Insensitive);
        text.ShouldNotContain(ContributionId.MainFileKey + "\"", Case.Sensitive);
    }

    [Fact]
    public void Serialize_Row_HasSchemaVersionAndLowercaseEnums()
    {
        var json = Parse(SnapshotJson.Serialize(Row(null, "m1") with { HarnessUsed = true }));

        json.GetProperty("schemaVersion").GetInt32().ShouldBe(1);
        json.TryGetProperty("readKind", out _).ShouldBeFalse();
        json.TryGetProperty("harnessEvidence", out _).ShouldBeFalse();
        json.GetProperty("harnessUsed").GetBoolean().ShouldBeTrue();
        json.GetProperty("day").GetString().ShouldBe("2026-12-20");
    }

    [Theory]
    [InlineData("userTurns")]
    [InlineData("assistantTurns")]
    [InlineData("subagentAssistantTurns")]
    [InlineData("permissionDenials")]
    [InlineData("harnessVersion")]
    [InlineData("cliVersion")]
    [InlineData("costUsd")]
    [InlineData("costPremiumRequests")]
    [InlineData("costNanoAiu")]
    [InlineData("costLabel")]
    [InlineData("requests")]
    public void ReadThenSerialize_OldLineWithDroppedField_DoesNotWriteItBack(string name)
    {
        var line = """{"contributionId":"abc","source":"claude","sessionId":"s1","day":"2026-12-20","projectHash":"p","saltId":"salt","userTurns":1,"assistantTurns":1,"subagentAssistantTurns":1,"permissionDenials":1,"harnessVersion":"1.0.0","cliVersion":"1.0.0","costUsd":1,"costPremiumRequests":1,"costNanoAiu":1,"costLabel":"reported","requests":1,"schemaVersion":1}""";

        SnapshotJson.TryParse(line, out ContributionRecord? row).ShouldBeTrue();

        Parse(SnapshotJson.Serialize(row!)).TryGetProperty(name, out _).ShouldBeFalse();
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("""{"contributionId":"abc"}""")]
    [InlineData("""{"contributionId":"abc","source":"claude","sessionId":"s1","day":"not a day","projectHash":"p","saltId":"salt","readKind":"complete","schemaVersion":1}""")]
    public void Read_MalformedOrIncompleteLine_IsRejected(string line) =>
        SnapshotJson.TryParse(line, out ContributionRecord? _).ShouldBeFalse();
}
