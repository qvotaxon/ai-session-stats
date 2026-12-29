using System;
using System.Text.Json.Nodes;
using SessionInsights.Application.Insights;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Consent;
using SessionInsights.Infrastructure.Insights;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Insights;

public sealed class KindWithdrawalTests
{
    private const string Kind = InsightsConsentKinds.PromptRecords;

    private static readonly DateTimeOffset Start = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    // Answers are "action@minute", in list order. A completed minute of -1 is "no readable withdrawal record".
    [Theory]
    [InlineData("", -1, null, false, false, false)]
    [InlineData("give@1", -1, null, false, false, true)]
    [InlineData("give@1 decline@2", -1, null, false, false, true)]
    [InlineData("give@1 withdraw@2", -1, 2, true, true, false)]
    [InlineData("give@1 withdraw@2", 2, 2, false, true, false)]
    [InlineData("give@1 withdraw@2", 1, 2, true, true, false)]
    [InlineData("give@1 withdraw@2", 3, 2, true, true, false)]
    [InlineData("give@1 withdraw@2 decline@3", 2, 2, false, true, false)]
    [InlineData("give@1 withdraw@2 give@3", -1, 2, true, false, true)]
    [InlineData("give@1 withdraw@2 give@3", 2, 2, false, false, true)]
    [InlineData("give@5 withdraw@6 give@3", 6, 6, false, false, true)]
    [InlineData("give@1 withdraw@2 give@3 withdraw@4", 2, 4, true, true, false)]
    [InlineData("give@1", 2, null, false, false, true)]
    public void Of_Answers_StandAsTheRuleSays(
        string answers, int completed, int? withdrawnAt, bool pending, bool withdrawn, bool hasConsent)
    {
        var state = KindWithdrawal.Of(Record(answers), Kind, completed < 0 ? null : Start.AddMinutes(completed));

        state.ShouldBe(new KindWithdrawal(withdrawnAt is { } minute ? Start.AddMinutes(minute) : null, pending, hasConsent));
        state.Withdrawn.ShouldBe(withdrawn);
        state.GiveFollows.ShouldBe(withdrawnAt is not null && !withdrawn);
    }

    [Theory]
    [InlineData("Missing")]
    [InlineData("Unreadable")]
    public void Of_NoReadableConsentRecord_HoldsNothing(string health) =>
        KindWithdrawal.Of(new ConsentRecord(Enum.Parse<ConsentFileHealth>(health), null), Kind, Start)
            .ShouldBe(new KindWithdrawal(null, false, false));

    [Fact]
    public void Of_AWithdrawalWithMoreDigits_EqualsItsMillisecond()
    {
        var record = Record("give@1");
        record.Root["kinds"]![Kind]!["answers"]!.AsArray().Add(
            new JsonObject { ["action"] = "withdraw", ["textVersion"] = 1, ["at"] = "2026-12-01T10:02:00.0001234Z" });

        KindWithdrawal.Of(record, Kind, Start.AddMinutes(2)).Pending.ShouldBeFalse();
    }

    private static ConsentRecord Record(string answers)
    {
        var record = new ConsentRecord(ConsentFileHealth.Ok, null);
        foreach (var answer in answers.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = answer.Split('@');
            var action = Enum.Parse<ConsentAction>(parts[0], ignoreCase: true);
            record.Append(Kind, new ConsentAnswer(action, 1, Start.AddMinutes(int.Parse(parts[1], null)), null, null, null, null, null));
        }

        return record;
    }
}
