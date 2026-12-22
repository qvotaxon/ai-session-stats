using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Consent;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.Consent.ConsentFixture;

namespace SessionInsights.Infrastructure.Tests.Consent;

/// <summary>The read and write rule of the answer fields revision, textVariant, form and surface (#615, D4). Parses JSON text, never a built object.</summary>
public sealed class ConsentRecordTests
{
    private const string Kind = ConsentKinds.UsageHistory;

    private static string Document(string answer) =>
        "{\"schemaVersion\":1,\"kinds\":{\"" + Kind + "\":{\"answers\":[" + answer + "]}}}";

    private static ConsentAnswer ReadOne(string answer) => ConsentRecord.Parse(JsonNode.Parse(Document(answer))).Answers(Kind).Single();

    /// <summary>The exception the read throws, which <c>ConsentStore.Load</c> must catch to report the file as unreadable.</summary>
    private static Exception ReadFails(string answer) =>
        Should.Throw<Exception>(() => ConsentRecord.Parse(JsonNode.Parse(Document(answer))));

    private static void ShouldBeCaughtByLoad(Exception ex) =>
        (ex is JsonException or FormatException or InvalidOperationException or InvalidCastException or IOException or UnauthorizedAccessException or NullReferenceException)
            .ShouldBeTrue($"{ex.GetType().Name} is not in the catch list of ConsentStore.Load");

    private static readonly string All = "\"revision\":2,\"textVariant\":\"configured-folder\",\"form\":\"stored-data\",\"surface\":\"settings\"";

    [Fact]
    public void ConsentRecord_AnswerWithoutNewFields_ReadsValidWithNulls()
    {
        var answer = ReadOne(Answer("give", 1, 1));
        (answer.Revision, answer.TextVariant, answer.Form, answer.Surface).ShouldBe((null, null, null, null));
    }

    [Fact]
    public void ConsentRecord_AnswerWithAllFields_ReadsThem()
    {
        var answer = ReadOne(AnswerWith("give", 1, 1, All));
        (answer.Revision, answer.TextVariant, answer.Form, answer.Surface).ShouldBe((2, "configured-folder", "stored-data", "settings"));
    }

    [Fact]
    public void ConsentRecord_NullField_ReadsAsAbsent()
    {
        var answer = ReadOne(AnswerWith("give", 1, 1, "\"revision\":null", "\"textVariant\":null", "\"form\":null", "\"surface\":null"));
        (answer.Revision, answer.TextVariant, answer.Form, answer.Surface).ShouldBe((null, null, null, null));
    }

    [Theory]
    [InlineData("revision")]
    [InlineData("textVariant")]
    [InlineData("form")]
    [InlineData("surface")]
    public void ConsentRecord_EachFieldAbsentAlone_ReadsValid(string absent)
    {
        var members = All.Split(',').Where(member => !member.StartsWith("\"" + absent + "\"", StringComparison.Ordinal)).ToArray();
        members.Length.ShouldBe(3);
        Should.NotThrow(() => ReadOne(AnswerWith("give", 1, 1, members)));
    }

    [Theory]
    [InlineData("\"revision\":\"2\"")]
    [InlineData("\"revision\":1.5")]
    [InlineData("\"revision\":0")]
    [InlineData("\"revision\":-3")]
    [InlineData("\"revision\":99999999999")]
    [InlineData("\"revision\":{}")]
    [InlineData("\"surface\":1")]
    [InlineData("\"surface\":{}")]
    [InlineData("\"textVariant\":5")]
    [InlineData("\"textVariant\":{\"a\":1}")]
    [InlineData("\"form\":true")]
    [InlineData("\"form\":[]")]
    public void ConsentRecord_FieldOfWrongTypeOrRange_FailsInTheCatchListOfLoad(string member)
    {
        ShouldBeCaughtByLoad(ReadFails(AnswerWith("give", 1, 1, member)));
    }

    [Fact]
    public void ConsentRecord_RevisionBelowOne_IsAFormatException()
    {
        ReadFails(AnswerWith("give", 1, 1, "\"revision\":0")).ShouldBeOfType<FormatException>();
    }

    [Fact]
    public void ConsentRecord_RevisionAboveKnown_ReadsValid()
    {
        ReadOne(AnswerWith("give", 1, 1, "\"revision\":9")).Revision.ShouldBe(9);
    }

    [Fact]
    public void ConsentRecord_UnknownVariantString_ReadAsWritten()
    {
        var answer = ReadOne(AnswerWith("give", 1, 1, "\"textVariant\":\"flag-with-confirmation\"", "\"form\":\"future-form\"", "\"surface\":\"tray\""));
        (answer.TextVariant, answer.Form, answer.Surface).ShouldBe(("flag-with-confirmation", "future-form", "tray"));
    }

    [Fact]
    public void ConsentRecord_AppendWithFields_RoundTrips()
    {
        var record = new ConsentRecord(ConsentFileHealth.Missing, null);
        var at = new DateTimeOffset(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);
        record.Append(Kind, new ConsentAnswer(ConsentAction.Give, 1, at, 2, "synchronised-folder", "prompt", "stored-data"));

        var back = ConsentRecord.Parse(JsonNode.Parse(record.Root.ToJsonString())).Answers(Kind).Single();
        (back.Revision, back.TextVariant, back.Surface, back.Form).ShouldBe((2, "synchronised-folder", "prompt", "stored-data"));
    }

    [Fact]
    public void ConsentRecord_WithdrawAnswer_HasNoTextVariantOrForm()
    {
        var record = new ConsentRecord(ConsentFileHealth.Missing, null);
        record.Append(Kind, new ConsentAnswer(ConsentAction.Withdraw, 1, DateTimeOffset.UnixEpoch, 3, null, "settings", null));

        var written = record.Root["kinds"]![Kind]!["answers"]![0]!.AsObject();
        written.ContainsKey("textVariant").ShouldBeFalse();
        written.ContainsKey("form").ShouldBeFalse();
        written["revision"]!.GetValue<int>().ShouldBe(3);
        written["surface"]!.GetValue<string>().ShouldBe("settings");
    }

    [Fact]
    public void ConsentRecord_AppendWithoutFields_WritesTheOldShape()
    {
        var record = new ConsentRecord(ConsentFileHealth.Missing, null);
        record.Append(Kind, new ConsentAnswer(ConsentAction.Give, 1, DateTimeOffset.UnixEpoch));
        record.Root["kinds"]![Kind]!["answers"]![0]!.AsObject().Select(pair => pair.Key).ShouldBe(["action", "textVersion", "at"]);
    }

    [Fact]
    public void ConsentRecord_KebabMap_PinsEveryEnumValue()
    {
        Enum.GetValues<ConsentTextVariant>().Select(ConsentLabels.Of).ShouldBe(
            ["default-folder", "configured-folder", "synchronised-folder", "synchronised-default-folder", "network-folder", "network-default-folder"]);
        Enum.GetValues<ConsentTextForm>().Select(ConsentLabels.Of).ShouldBe(["normal", "stored-data"]);
        Enum.GetValues<ConsentSurface>().Select(ConsentLabels.Of).ShouldBe(["prompt", "settings"]);
    }

    [Theory]
    [InlineData("\"revision\":\"2\"")]
    [InlineData("\"revision\":0")]
    [InlineData("\"surface\":7")]
    public void ConsentStore_AnswerFieldWrongType_RecordUnreadable(string member)
    {
        var f = new ConsentFixture();
        f.Seed(Kind(ConsentKinds.UsageHistory, AnswerWith("give", 1, 1, member)));
        f.Service.StateOf(ConsentKinds.UsageHistory).ShouldBe(ConsentState.RecordUnreadable);
    }

    [Theory]
    [InlineData("\"revision\":1", "\"revision\":2")]
    [InlineData("\"surface\":\"prompt\"", "\"surface\":\"settings\"")]
    [InlineData("\"textVariant\":\"default-folder\"", "\"textVariant\":\"default-folder\"")]
    [InlineData("\"form\":\"normal\"", "\"form\":\"stored-data\"")]
    [InlineData("\"unknownField\":1", "\"unknownField\":2")]
    public void ConsentStore_DuplicateKeyInANewField_RecordUnreadable(string first, string second)
    {
        var f = new ConsentFixture();
        f.Seed(Kind(ConsentKinds.UsageHistory, AnswerWith("give", 1, 1, first, second)));
        f.Service.StateOf(ConsentKinds.UsageHistory).ShouldBe(ConsentState.RecordUnreadable);
    }

    [Theory]
    [InlineData("\"action\":\"give\"", "\"action\":\"decline\"")]
    [InlineData("\"textVersion\":1", "\"textVersion\":2")]
    [InlineData("\"at\":\"2026-12-01T10:05:00Z\"", "\"at\":\"2026-12-01T10:06:00Z\"")]
    public void ConsentStore_DuplicateKeyInAnOlderField_RecordUnreadable(string first, string second)
    {
        var f = new ConsentFixture();
        f.Seed(Kind(ConsentKinds.UsageHistory, AnswerWith("give", 1, 1, first, second)));
        f.Service.StateOf(ConsentKinds.UsageHistory).ShouldBe(ConsentState.RecordUnreadable);
    }

    [Fact]
    public void ConsentStore_AnswerWithAllFields_ReadsAsGiven()
    {
        var f = new ConsentFixture();
        f.Seed(Kind(ConsentKinds.UsageHistory, AnswerWith("give", 1, 1, All)));
        f.Service.StateOf(ConsentKinds.UsageHistory).ShouldBe(ConsentState.Given);
    }
}
