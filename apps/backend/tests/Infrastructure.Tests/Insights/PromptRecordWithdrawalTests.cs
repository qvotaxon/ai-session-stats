using System;
using System.IO.Abstractions.TestingHelpers;
using SessionInsights.Application.Insights;
using SessionInsights.Infrastructure.Insights;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Insights;

public sealed class PromptRecordWithdrawalTests
{
    private const string Done = PromptStoreFixture.Root + @"\prompts.withdraw-done";
    private const string Consents = PromptStoreFixture.Root + @"\consents.json";
    private const string WithdrawnText = "2026-12-01T10:02:00.070Z";

    private readonly PromptStoreFixture f = new();

    [Fact]
    public void WriteWithdrawDone_TheTimeFromTheConsentRecord_IsWrittenByteForByteAndAlone()
    {
        f.Fs.AddFile(Consents, new MockFileData(
            """{"schemaVersion":1,"kinds":{"prompt-records":{"answers":[{"action":"withdraw","textVersion":1,"at":"""
            + $"\"{WithdrawnText}\"" + "}]}}}"));
        var at = KindWithdrawal.Of(f.Record.Load(), InsightsConsentKinds.PromptRecords, null).WithdrawnAt;

        f.Store.WriteWithdrawDone(at.ShouldNotBeNull());

        f.Fs.File.ReadAllText(Done).ShouldBe($$"""{"withdrawnAt":"{{WithdrawnText}}"}""");
        KindWithdrawal.Of(f.Record.Load(), InsightsConsentKinds.PromptRecords, f.Store.ReadWithdrawDone()).Pending.ShouldBeFalse();
    }

    [Theory]
    [InlineData("""{"withdrawnAt":"2026-12-01T10:02:00.070Z","more":true}""")]
    [InlineData("""{"withdrawnAt":"2026-12-01T10:02:00.070Z","schemaVersion":9}""")]
    public void ReadWithdrawDone_ARecordOfANewerVersion_StillCounts(string content)
    {
        f.Fs.AddFile(Done, new MockFileData(content));

        f.Store.ReadWithdrawDone().ShouldBe(new DateTimeOffset(2026, 12, 1, 10, 2, 0, 70, TimeSpan.Zero));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("cut off")]
    [InlineData("[1]")]
    [InlineData("""{"withdrawnAt":null}""")]
    [InlineData("""{"withdrawnAt":5}""")]
    [InlineData("""{"withdrawnAt":"yesterday"}""")]
    [InlineData("""{"other":"2026-12-01T10:02:00.070Z"}""")]
    [InlineData("""{"withdrawnAt":"2026-12-01T10:02:00.070Z","withdrawnAt":"2026-12-01T10:02:00.070Z"}""")]
    public void ReadWithdrawDone_NoReadableRecord_IsNull(string? content)
    {
        if (content is not null)
        {
            f.Fs.AddFile(Done, new MockFileData(content));
        }

        f.Store.ReadWithdrawDone().ShouldBeNull();
    }
}
