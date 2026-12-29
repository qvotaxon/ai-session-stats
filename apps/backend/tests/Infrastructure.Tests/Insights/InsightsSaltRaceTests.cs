using System;
using System.Collections.Generic;
using System.IO.Abstractions.TestingHelpers;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;
using SessionInsights.Application.Insights;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Insights;
using SessionInsights.Infrastructure.Tests.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Insights;

/// <summary>
/// The withdrawal of the last other kind with consent, against a grant of <c>prompt-records</c> whose back-fill writes a row. The
/// other kind is a test kind of the shared JSON-lines store in <c>outcomes</c>. Never a row without its salt.
/// </summary>
public sealed class InsightsSaltRaceTests
{
    private const string SaltName = @"insights\insights-salt.json";
    private const string Other = InsightsConsentKinds.BuildTestOutcomes;

    private readonly PromptStoreFixture f = new();
    private readonly InsightsLocks locks;
    private readonly HookedFile file;
    private readonly HookGate gate;
    private readonly PromptRecordStore prompts;
    private readonly InsightsSaltRemoval removal;
    private readonly JsonLinesKindStore<Outcome> outcomes;

    public InsightsSaltRaceTests()
    {
        var options = Options.Create(new SessionInsightsOptions { DataRoot = PromptStoreFixture.Root });
        var fs = new HookedFileSystem(f.Fs, file = new HookedFile(f.Fs), f.Fs.Directory);
        gate = new HookGate(f.Gate);
        f.Gate.Given.Clear();
        locks = new InsightsLocks(f.Fs, options, new ListLogger<InsightsLocks>());
        prompts = new PromptRecordStore(
            f.Fs, options, f.Gate, f.Access, f.Folders, f.Confirmation,
            new InsightsSalt(f.Fs, options, f.Access, new ListLogger<InsightsSalt>()),
            f.Answers, f.Record, f.Startup, f.Clock, new ListLogger<PromptRecordStore>(), locks);
        removal = new InsightsSaltRemoval(fs, PromptStoreFixture.Root, gate, f.Record, locks, new ListLogger<InsightsSalt>());
        outcomes = new JsonLinesKindStore<Outcome>(
            f.Fs, f.Access, PromptStoreFixture.Root,
            new JsonLinesKind<Outcome>(
                "outcomes", OwnInsightsFiles.OutcomeMonth, row => row.CommandCategory, row => row.Day, row => row.CommandCategory is not null),
            locks.Outcomes, new ListLogger<InsightsSalt>());

        // The other kind is given and holds a row, and the salt exists.
        Give(Other);
        f.Add(@"outcomes\2026-12.jsonl", """{"commandCategory":"dotnet:test","day":"2026-12-01","schemaVersion":1}""");
        f.Add(SaltName, """{"saltId":"old","salt":"c2FsdA==","schemaVersion":1}""");
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private void Give(string kind)
    {
        InsightsSaltRemovalTests.Record(f, kind, ConsentAction.Give);
        f.Gate.Given.Add(kind);
    }

    private async Task WithdrawTheOtherKindAsync()
    {
        InsightsSaltRemovalTests.Record(f, Other, ConsentAction.Withdraw, 2);
        f.Gate.Given.Remove(Other);
        await outcomes.LockedAsync(
            () =>
            {
                outcomes.DeleteMonthFiles();
                return true;
            },
            Ct);
    }

    private Task<InsightsWriteResult> Backfill(IPromptHistoryReader? reader = null) =>
        prompts.BackfillAsync(reader ?? new StandInReader("2026-12-01"), Ct);

    private string SaltId() => (string)JsonNode.Parse(f.Text(SaltName))!["saltId"]!;

    private async Task ShouldHoldTheRowWithItsSaltAsync(string saltId)
    {
        SaltId().ShouldBe(saltId);
        var rows = (await prompts.ExportAsync(Ct)).Rows;
        rows.Count.ShouldBe(1);
        rows[0].SaltId.ShouldBe(saltId);
    }

    [Fact]
    public async Task NoGrant_EndsWithoutSaltAndWithoutRow()
    {
        await WithdrawTheOtherKindAsync();

        await removal.RunAsync(Ct);

        f.Has(SaltName).ShouldBeFalse();
        (await prompts.ExportAsync(Ct)).Rows.ShouldBeEmpty();
    }

    [Fact]
    public async Task GiveBeforeTheLook_KeepsTheSalt()
    {
        await WithdrawTheOtherKindAsync();
        Give(InsightsConsentKinds.PromptRecords);

        await removal.RunAsync(Ct);
        await prompts.GrantAsync(Ct);
        await Backfill();

        await ShouldHoldTheRowWithItsSaltAsync("old");
    }

    [Fact]
    public async Task GrantAndBackfillBetweenTheLookAndTheLocks_KeepsTheSalt()
    {
        await WithdrawTheOtherKindAsync();
        gate.OnceAfterTheLook = () =>
        {
            Give(InsightsConsentKinds.PromptRecords);
            prompts.GrantAsync(Ct).GetAwaiter().GetResult();
            Backfill().GetAwaiter().GetResult();
        };

        await removal.RunAsync(Ct);

        await ShouldHoldTheRowWithItsSaltAsync("old");
    }

    [Fact]
    public async Task RemovalWaitingOnARunningBackfill_KeepsTheSalt()
    {
        await WithdrawTheOtherKindAsync();
        using var reading = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        Task<InsightsWriteResult>? backfill = null;
        gate.OnceAfterTheLook = () =>
        {
            Give(InsightsConsentKinds.PromptRecords);
            prompts.GrantAsync(Ct).GetAwaiter().GetResult();
            backfill = Task.Run(() => Backfill(new BlockingReader(reading, release)), Ct);
            reading.Wait(Ct);
        };

        var removing = removal.RunAsync(Ct);

        removing.IsCompleted.ShouldBeFalse();
        release.Set();
        await removing;
        await backfill!;
        await ShouldHoldTheRowWithItsSaltAsync("old");
    }

    [Fact]
    public async Task GiveBetweenTheCheckAndTheDelete_EndsWithANewSaltAndItsRow()
    {
        await WithdrawTheOtherKindAsync();
        var queued = new List<Task>();
        file.BeforeDelete = path =>
        {
            if (path.EndsWith("insights-salt.json", StringComparison.Ordinal))
            {
                Give(InsightsConsentKinds.PromptRecords);
                queued.Add(prompts.GrantAsync(Ct));
                queued.Add(Backfill());
                queued.ShouldAllBe(task => !task.IsCompleted);
            }
        };

        await removal.RunAsync(Ct);
        await Task.WhenAll(queued);

        queued.Count.ShouldBe(2);
        var saltId = SaltId();
        saltId.ShouldNotBe("old");
        await ShouldHoldTheRowWithItsSaltAsync(saltId);
    }

    [Fact]
    public async Task RemovalBetweenGrantAndBackfill_KeepsTheSalt()
    {
        await WithdrawTheOtherKindAsync();
        Give(InsightsConsentKinds.PromptRecords);
        await prompts.GrantAsync(Ct);

        await removal.RunAsync(Ct);
        await Backfill();

        await ShouldHoldTheRowWithItsSaltAsync("old");
    }

    private sealed record Outcome(string CommandCategory, DateOnly Day);

    /// <summary>The removal asks the gate last, for the three kinds in order: after the third answer its look is done.</summary>
    private sealed class HookGate(IConsentGate inner) : IConsentGate
    {
        private int calls;

        public Action? OnceAfterTheLook { get; set; }

        public bool IsGiven(string consentKind)
        {
            var given = inner.IsGiven(consentKind);
            if (++calls == 3 && OnceAfterTheLook is { } hook)
            {
                OnceAfterTheLook = null;
                hook();
            }

            return given;
        }
    }

    private sealed class BlockingReader(ManualResetEventSlim reading, ManualResetEventSlim release) : IPromptHistoryReader
    {
        private readonly StandInReader inner = new("2026-12-01");

        public IReadOnlyList<PromptSession> ListSessions() => inner.ListSessions();

        public IReadOnlyList<PromptDraft> Read(PromptSession session)
        {
            reading.Set();
            release.Wait(TestContext.Current.CancellationToken);
            return inner.Read(session);
        }
    }
}
