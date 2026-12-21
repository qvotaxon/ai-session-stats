using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using SessionInsights.Application.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Snapshots;

/// <summary>The writer's pass against the real consent gate, in every state of <c>usage-history</c> other than given (ADR-0008, ADR-0021).</summary>
public sealed class UsageHistoryPassConsentTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    /// <summary>Every file under the data root with its bytes: the state a pass must leave exactly as it found it.</summary>
    private static Dictionary<string, string> Snapshot(PassHarness h) =>
        h.Fx.AllFiles().ToDictionary(f => f, f => Convert.ToBase64String(h.Fx.Fs.File.ReadAllBytes(h.Fx.Fs.Path.Combine(h.Fx.Root, f))));

    private static async Task ArrangeAsync(PassHarness h, string state)
    {
        switch (state)
        {
            case "not-asked":
                break;
            case "declined":
                (await h.Fx.Service.DeclineAsync(ConsentKinds.UsageHistory, Ct)).ShouldBe(ConsentChangeResult.Done);
                break;
            case "withdrawn":
                await h.GiveHistoryAsync();
                (await h.Fx.Service.WithdrawAsync(ConsentKinds.UsageHistory, Ct)).ShouldBe(ConsentChangeResult.Done);
                break;
            case "new-text-pending":
                await h.GiveHistoryAsync();
                h.Fx.Versions[ConsentKinds.UsageHistory] = 2;
                break;
            case "new-text-declined":
                await h.GiveHistoryAsync();
                h.Fx.Versions[ConsentKinds.UsageHistory] = 2;
                (await h.Fx.Service.DeclineAsync(ConsentKinds.UsageHistory, Ct)).ShouldBe(ConsentChangeResult.Done);
                break;
            case "record-missing":
                await h.GiveHistoryAsync();
                h.Fx.Fs.File.Delete(h.Fx.ConsentsPath);
                break;
            case "record-unreadable":
                await h.GiveHistoryAsync();
                h.Fx.Fs.File.WriteAllText(h.Fx.ConsentsPath, "{ not json");
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(state), state, null);
        }
    }

    [Theory]
    [InlineData("not-asked")]
    [InlineData("declined")]
    [InlineData("withdrawn")]
    [InlineData("new-text-pending")]
    [InlineData("new-text-declined")]
    [InlineData("record-missing")]
    [InlineData("record-unreadable")]
    public async Task Writer_ConsentNotGiven_NothingDiscoveredParsedWrittenOrDeleted(string state)
    {
        var h = new PassHarness();
        await ArrangeAsync(h, state);
        h.AddClaude("s1");
        var before = Snapshot(h);

        await h.RunAsync();

        await h.Index.DidNotReceive().GetAllAsync(Arg.Any<CancellationToken>());
        h.Claude.DiscoverCalls.ShouldBe(0);
        h.Claude.ParseCalls.ShouldBeEmpty();
        h.Store.Upserts.ShouldBeEmpty();
        Snapshot(h).ShouldBe(before);
    }

    [Fact]
    public async Task Writer_NewTextPending_NothingWrittenNothingDeleted()
    {
        var h = new PassHarness();
        await h.GiveHistoryAsync();
        h.AddClaude("s1");
        await h.RunAsync();
        var stored = h.StoredRows();
        stored.ShouldNotBeEmpty();
        h.Fx.Versions[ConsentKinds.UsageHistory] = 2;
        h.AddClaude("s1", signature: "sig2");
        var before = Snapshot(h);

        await h.RunAsync();

        h.Claude.ParseCalls.Count.ShouldBe(1);
        Snapshot(h).ShouldBe(before);
        h.StoredRows().ShouldBe(stored);
    }

    [Fact]
    public async Task Writer_NewTextDeclined_NothingWrittenNothingDeleted()
    {
        var h = new PassHarness();
        await h.GiveHistoryAsync();
        h.AddClaude("s1");
        await h.RunAsync();
        var stored = h.StoredRows();
        h.Fx.Versions[ConsentKinds.UsageHistory] = 2;
        (await h.Fx.Service.DeclineAsync(ConsentKinds.UsageHistory, Ct)).ShouldBe(ConsentChangeResult.Done);
        h.AddClaude("s1", signature: "sig2");
        var before = Snapshot(h);

        await h.RunAsync();

        h.Claude.ParseCalls.Count.ShouldBe(1);
        Snapshot(h).ShouldBe(before);
        h.StoredRows().ShouldBe(stored);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Writer_RecordMissingOrUnreadable_NothingWritten(bool unreadable)
    {
        var h = new PassHarness();
        await h.GiveHistoryAsync();
        h.AddClaude("s1");
        await h.RunAsync();
        var stored = h.StoredRows();
        h.AddClaude("s1", signature: "sig2");
        if (unreadable)
        {
            h.Fx.Fs.File.WriteAllText(h.Fx.ConsentsPath, "{ not json");
        }
        else
        {
            h.Fx.Fs.File.Delete(h.Fx.ConsentsPath);
        }

        var before = Snapshot(h);

        await h.RunAsync();

        h.Claude.ParseCalls.Count.ShouldBe(1);
        Snapshot(h).ShouldBe(before);
        h.StoredRows().ShouldBe(stored);
    }

    [Fact]
    public async Task Writer_WithdrawnBetweenParseAndUpsert_NothingWritten()
    {
        var h = new PassHarness();
        await h.GiveHistoryAsync();
        h.AddClaude("s1");
        h.Claude.Parse = (group, options) =>
        {
            Task.Run(() => h.Fx.Service.WithdrawAsync(ConsentKinds.UsageHistory, Ct)).GetAwaiter().GetResult().ShouldBe(ConsentChangeResult.Done);
            return h.DefaultParseResult(group, options);
        };

        await h.RunAsync();

        h.Store.Upserts.Count.ShouldBe(1);
        h.Fx.Fs.Directory.Exists(h.Fx.Folder).ShouldBeFalse();
        h.StoredRows().ShouldBeEmpty();
        h.Tracker.Count.ShouldBeNull();
    }
}
