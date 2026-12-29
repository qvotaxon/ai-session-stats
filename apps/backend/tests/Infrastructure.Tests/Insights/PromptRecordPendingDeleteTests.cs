using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.Insights;
using SessionInsights.Infrastructure.Tests.Snapshots;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.Consent.ConsentFixture;

namespace SessionInsights.Infrastructure.Tests.Insights;

/// <summary>A delete of a pending or completed withdrawal while the consent record is in use (#906). Made-up data only.</summary>
public sealed class PromptRecordPendingDeleteTests
{
    private const string December = @"prompts\2026-12.jsonl";
    private const string Consents = "consents.json";

    private static readonly CancellationToken Ct = CancellationToken.None;

    /// <summary>
    /// Every read of the record can be the first one that fails, the one inside the completion among them. It stays in use for one
    /// read with its retry, for two such reads, or until the delete has ended. A completed withdrawal has its record in
    /// <c>prompts.withdraw-done</c> and a month file that was left.
    /// </summary>
    [Theory]
    [InlineData(false, false, false, 2)]
    [InlineData(false, false, false, 4)]
    [InlineData(false, false, false, int.MaxValue)]
    [InlineData(false, true, false, 2)]
    [InlineData(false, true, false, 4)]
    [InlineData(false, true, false, int.MaxValue)]
    [InlineData(false, false, true, 2)]
    [InlineData(false, false, true, 4)]
    [InlineData(false, false, true, int.MaxValue)]
    [InlineData(true, false, false, 2)]
    [InlineData(true, false, false, 4)]
    [InlineData(true, false, false, int.MaxValue)]
    [InlineData(true, true, false, 2)]
    [InlineData(true, true, false, 4)]
    [InlineData(true, true, false, int.MaxValue)]
    [InlineData(true, false, true, 2)]
    [InlineData(true, false, true, 4)]
    [InlineData(true, false, true, int.MaxValue)]
    public async Task Delete_Withdrawal_RecordInUse_NeverSucceedsWhileMonthFilesRemain(
        bool withdrawDelete, bool givenAgain, bool completed, int failingReads)
    {
        var runsWithAFailingRead = 0;
        for (var first = 1; ; first++)
        {
            HookedFile file = null!;
            var f = new PromptStoreFixture(wrap: mock => new HookedFileSystem(mock, file = new HookedFile(mock), mock.Directory), hookRecord: true);
            string[] answers = givenAgain
                ? [Answer("give", 1, 1), Answer("withdraw", 1, 2), Answer("give", 1, 3)]
                : [Answer("give", 1, 1), Answer("withdraw", 1, 2)];
            f.Add(Consents, "{\"schemaVersion\":1,\"kinds\":{" + Kind(InsightsConsentKinds.PromptRecords, answers) + "}}");
            f.Add(December, PromptStoreFixture.Row("old", "2026-12-01") + "\n");
            if (completed)
            {
                f.Add("prompts.withdraw-done", "{\"withdrawnAt\":\"2026-12-01T10:02:00.000Z\"}");
            }

            if (!givenAgain)
            {
                f.Gate.Given.Clear();
            }

            var reads = 0;
            var failed = 0;
            file.BeforeReadAllText = path =>
            {
                if (path.EndsWith(Consents, StringComparison.Ordinal) && ++reads >= first && reads - first < failingReads)
                {
                    failed++;
                    throw new IOException("in use", unchecked((int)0x80070020));
                }
            };

            var refused = false;
            try
            {
                await (withdrawDelete ? f.Store.WithdrawDeleteAsync(Ct) : f.Store.DeleteAsync(Ct));
            }
            catch (IOException)
            {
                refused = true;
            }

            (refused || !f.Has(December)).ShouldBeTrue($"the reads from number {first} failed");
            if (failed == 0)
            {
                refused.ShouldBeFalse();
                break;
            }

            runsWithAFailingRead++;

            // Once the record is free again, the withdrawal can be completed.
            file.BeforeReadAllText = null;
            await f.Store.WithdrawDeleteAsync(Ct);
            f.Has(December).ShouldBeFalse($"the reads from number {first} failed");
        }

        // Without this the test passes when the hook is not wired.
        runsWithAFailingRead.ShouldBeGreaterThan(0);
    }
}