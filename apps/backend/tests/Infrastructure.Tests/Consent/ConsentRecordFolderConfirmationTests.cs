using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Consent;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Consent;

/// <summary>The read and write rule of the optional answer field <c>folderConfirmation</c> (issue #657). Parses JSON text, never a built object.</summary>
public sealed class ConsentRecordFolderConfirmationTests
{
    private const string Kind = ConsentKinds.UsageHistory;
    private const string Hash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    private static string Answer(string? extra = null) =>
        "{\"action\":\"give\",\"textVersion\":1,\"at\":\"2026-12-20T09:00:00.000Z\"" + (extra is null ? "" : "," + extra) + "}";

    private static string Document(string answer) =>
        "{\"schemaVersion\":1,\"kinds\":{\"" + Kind + "\":{\"answers\":[" + answer + "]}}}";

    private static ConsentRecord Parse(string answer) => ConsentRecord.Parse(JsonNode.Parse(Document(answer)));

    private static ConsentAnswer ReadOne(string answer) => Parse(answer).Answers(Kind).Single();

    private static string Confirmation(string folder) => "\"folderConfirmation\":{\"folders\":[" + folder + "]}";

    private static string Folder(string source = "claude", string kind = "other-owner", string hash = Hash) =>
        "{\"source\":\"" + source + "\",\"kind\":\"" + kind + "\",\"hash\":\"" + hash + "\"}";

    private static ConsentAnswer GiveWith(FolderConfirmation? confirmation) =>
        new(ConsentAction.Give, 1, DateTimeOffset.UnixEpoch, FolderConfirmation: confirmation);

    [Fact]
    public void ConsentRecord_OldAnswerWithoutField_ReadsAsBefore()
    {
        var answer = ReadOne(Answer());

        answer.FolderConfirmation.ShouldBeNull();
        (answer.Action, answer.TextVersion, answer.Revision, answer.TextVariant, answer.Form, answer.Surface)
            .ShouldBe((ConsentAction.Give, 1, null, null, null, null));
    }

    [Fact]
    public void ConsentRecord_FolderConfirmationNull_ReadsAsNone() =>
        ReadOne(Answer("\"folderConfirmation\":null")).FolderConfirmation.ShouldBeNull();

    [Fact]
    public void ConsentRecord_FolderConfirmationRead_HoldsTheFolders()
    {
        var read = ReadOne(Answer(Confirmation(Folder() + "," + Folder("copilot", "not-local")))).FolderConfirmation;

        read.ShouldNotBeNull();
        read.Folders.ShouldBe([new ConfirmedFolder("claude", "other-owner", Hash), new ConfirmedFolder("copilot", "not-local", Hash)]);
    }

    public static TheoryData<string> WrongTypes => new()
    {
        "\"folderConfirmation\":5",
        "\"folderConfirmation\":\"text\"",
        "\"folderConfirmation\":[]",
        "\"folderConfirmation\":{}",
        "\"folderConfirmation\":{\"folders\":5}",
        "\"folderConfirmation\":{\"folders\":[5]}",
        "\"folderConfirmation\":{\"folders\":[{\"source\":1,\"kind\":\"a\",\"hash\":\"b\"}]}",
        "\"folderConfirmation\":{\"folders\":[{\"source\":\"claude\",\"kind\":{},\"hash\":\"b\"}]}",
        "\"folderConfirmation\":{\"folders\":[{\"source\":\"claude\",\"kind\":\"a\"}]}",
        "\"folderConfirmation\":{\"folders\":[{\"source\":\"claude\",\"kind\":\"a\",\"hash\":null}]}",
    };

    [Theory]
    [MemberData(nameof(WrongTypes))]
    public void ConsentRecord_FolderConfirmationWrongType_Unreadable(string field)
    {
        var ex = Should.Throw<Exception>(() => Parse(Answer(field)));

        (ex is JsonException or FormatException or InvalidOperationException or InvalidCastException or IOException or UnauthorizedAccessException or NullReferenceException)
            .ShouldBeTrue($"{ex.GetType().Name} is not in the catch list of ConsentStore.Load");
    }

    [Fact]
    public void ConsentRecord_UnknownLabelsInFolderConfirmation_KeptAsWritten()
    {
        var read = ReadOne(Answer(Confirmation(Folder("future-source", "future-kind")))).FolderConfirmation;

        read!.Folders.ShouldBe([new ConfirmedFolder("future-source", "future-kind", Hash)]);
    }

    [Fact]
    public void ConsentRecord_MalformedHash_KeptAsWritten()
    {
        var read = ReadOne(Answer(Confirmation(Folder(hash: "not-hex")))).FolderConfirmation;

        read!.Folders.Single().Hash.ShouldBe("not-hex");
    }

    [Fact]
    public void ConsentRecord_UnknownMemberInFolderConfirmation_KeptOnRewrite()
    {
        var record = Parse(Answer("\"folderConfirmation\":{\"folders\":[],\"future\":\"kept\"}"));

        record.Append(Kind, new ConsentAnswer(ConsentAction.Withdraw, 1, DateTimeOffset.UnixEpoch));

        record.Root.ToJsonString().ShouldContain("\"future\":\"kept\"");
        ConsentRecord.Parse(JsonNode.Parse(record.Root.ToJsonString())).Answers(Kind).Count.ShouldBe(2);
    }

    [Fact]
    public void ConsentRecord_AppendWithFolderConfirmation_RoundTrips()
    {
        var record = new ConsentRecord(ConsentFileHealth.Missing, null);
        var confirmation = new FolderConfirmation([new ConfirmedFolder("claude", "other-owner", Hash)]);

        record.Append(Kind, GiveWith(confirmation));

        var read = ConsentRecord.Parse(JsonNode.Parse(record.Root.ToJsonString())).Answers(Kind).Single().FolderConfirmation;
        read!.Folders.ShouldBe(confirmation.Folders);
        record.Root.ToJsonString().ShouldContain("\"folderConfirmation\":{\"folders\":[{\"source\":\"claude\",\"kind\":\"other-owner\",\"hash\":\"" + Hash + "\"}]}");
    }

    [Fact]
    public void ConsentRecord_AppendWithoutFolderConfirmation_LeavesTheFieldOut()
    {
        var record = new ConsentRecord(ConsentFileHealth.Missing, null);

        record.Append(Kind, GiveWith(null));

        record.Root.ToJsonString().ShouldNotContain("folderConfirmation");
    }

    [Fact]
    public void ConsentRecord_WithFolderConfirmation_SchemaVersionStaysOne()
    {
        var record = new ConsentRecord(ConsentFileHealth.Missing, null);

        record.Append(Kind, GiveWith(new FolderConfirmation([new ConfirmedFolder("claude", "not-local", Hash)])));

        ((int)record.Root["schemaVersion"]!).ShouldBe(1);
        ConsentRecord.SchemaVersion.ShouldBe(1);
    }
}
