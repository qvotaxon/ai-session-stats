using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Consent;
using SessionInsights.Infrastructure.Tests.Consent;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.Consent.OwnSessionsFixture;

namespace SessionInsights.Infrastructure.Tests.Snapshots;

/// <summary>The writer while a raised folder flag is not covered by the latest give (issue #657): it pauses, deletes nothing and resumes on a new confirmation.</summary>
public sealed class UsageHistoryPassOwnSessionsTests
{
    private const string History = ConsentKinds.UsageHistory;
    private static CancellationToken Ct => CancellationToken.None;

    private readonly OwnSessionsPass p = new();

    private PassHarness H => p.H;

    private OwnSessionsFixture O => p.O;

    private async Task GiveAsync(params ConfirmedKind[] kinds) =>
        (await O.Service.GiveAsync(History, Shown(kinds: kinds), Ct)).ShouldBe(ConsentChangeResult.Done);

    private Dictionary<string, string> Files() =>
        O.Fx.AllFiles().ToDictionary(f => f, f => O.Fx.Fs.File.ReadAllText(O.Fx.Fs.Path.Combine(O.Fx.Root, f)));

    private static string[] Sessions(PassHarness h) => [.. h.StoredRows().Select(r => r.SessionId).Distinct().Order()];

    [Fact]
    public async Task Writer_FlagRaisedDuringThePass_UpsertRefusedAndNothingChanged()
    {
        await GiveAsync();
        H.AddClaude("s1");
        H.Claude.Parse = (group, options) =>
        {
            O.Folders.Reading = Raised(ClaudeOtherOwner());
            return H.DefaultParseResult(group, options);
        };
        var before = Files();

        await H.RunAsync();

        H.Store.Results.ShouldAllBe(r => r.Result == SnapshotStoreResult.NoConsent);
        H.Store.Results.ShouldNotBeEmpty();
        Files().ShouldBe(before);
    }

    [Fact]
    public async Task Writer_FlagRaisedAfterGrant_PausesUntilConfirmed()
    {
        await GiveAsync();
        H.AddClaude("s1");
        await H.RunAsync();
        Sessions(H).ShouldBe(["s1"]);
        O.Folders.Reading = Raised(ClaudeOtherOwner());
        H.AddClaude("s2");

        await H.RunAsync();
        Sessions(H).ShouldBe(["s1"]);

        await GiveAsync(ClaudeKind());
        await H.RunAsync();
        Sessions(H).ShouldBe(["s1", "s2"]);
    }

    [Fact]
    public async Task Writer_FolderFlagConfirmed_WritesAgain()
    {
        O.Folders.Reading = Raised(ClaudeOtherOwner());
        await GiveAsync(ClaudeKind());
        H.AddClaude("s1");

        await H.RunAsync();

        Sessions(H).ShouldBe(["s1"]);
    }

    [Fact]
    public async Task Writer_Paused_DeletesNothing()
    {
        await GiveAsync();
        H.AddClaude("s1");
        await H.RunAsync();
        O.Folders.Reading = Raised(ClaudeOtherOwner());
        var before = Files();
        H.AddClaude("s2");

        await H.RunAsync();

        Files().ShouldBe(before);
        H.Claude.ParseCalls.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Writer_UnconfirmableFolderAfterGrant_StaysPaused()
    {
        await GiveAsync();
        H.AddClaude("s1");
        O.Folders.Reading = Raised(ClaudeOtherOwner(path: null));

        await H.RunAsync();
        (await O.Service.GiveAsync(History, Shown(kinds: ClaudeKind()), Ct)).ShouldBe(ConsentChangeResult.FolderNotConfirmable);
        await H.RunAsync();

        Sessions(H).ShouldBeEmpty();
    }

    [Fact]
    public async Task Writer_FinalPathChangedAfterConfirmation_Pauses()
    {
        O.Folders.Reading = Raised(ClaudeOtherOwner());
        await GiveAsync(ClaudeKind());
        H.AddClaude("s1");
        await H.RunAsync();
        O.Folders.Reading = Raised(ClaudeOtherOwner(ClaudeFinal + "-moved"));
        H.AddClaude("s2");

        await H.RunAsync();

        Sessions(H).ShouldBe(["s1"]);
    }

    [Fact]
    public async Task Writer_KeyLost_PausesUntilANewConfirmation()
    {
        O.Folders.Reading = Raised(ClaudeOtherOwner());
        await GiveAsync(ClaudeKind());
        H.AddClaude("s1");
        await H.RunAsync();
        O.Fx.Fs.File.Delete(O.Fx.Fs.Path.Combine(O.Fx.Root, "folder-confirmation.key"));
        H.AddClaude("s2");

        await H.RunAsync();
        Sessions(H).ShouldBe(["s1"]);
        await GiveAsync(ClaudeKind());
        await H.RunAsync();

        Sessions(H).ShouldBe(["s1", "s2"]);
    }

    [Fact]
    public async Task Writer_PausedThenResumed_BackFillsTheSessionsOfThePause()
    {
        await GiveAsync();
        O.Folders.Reading = Raised(ClaudeOtherOwner());
        H.AddClaude("s1");
        H.AddClaude("s2");

        await H.RunAsync();
        Sessions(H).ShouldBeEmpty();
        await GiveAsync(ClaudeKind());
        await H.RunAsync();

        Sessions(H).ShouldBe(["s1", "s2"]);
    }

    [Fact]
    public async Task Writer_Paused_ExcludedReportForksRemovedOnlyAfterThePause()
    {
        await GiveAsync();
        H.AddClaude("s1");
        await H.RunAsync();
        Sessions(H).ShouldBe(["s1"]);
        H.Excluded.Keys.Add(new SessionKeyRef("claude", "s1"));
        O.Folders.Reading = Raised(ClaudeOtherOwner());

        await H.RunAsync();
        Sessions(H).ShouldBe(["s1"]);
        await GiveAsync(ClaudeKind());
        await H.RunAsync();

        Sessions(H).ShouldBeEmpty();
    }

    [Fact]
    public async Task Clear_WhilePaused_ClearsAndKeepsTheConfirmation()
    {
        O.Folders.Reading = Raised(ClaudeOtherOwner());
        await GiveAsync(ClaudeKind());
        H.AddClaude("s1");
        await H.RunAsync();
        O.Folders.Reading = Raised(ClaudeOtherOwner(ClaudeFinal + "-moved"));

        await O.Fx.NewClear().ClearAsync(Ct);

        H.StoredRows().ShouldBeEmpty();
        O.Fx.ReadConsents().ShouldContain("folderConfirmation");
        O.Fx.Fs.File.Exists(O.Fx.Fs.Path.Combine(O.Fx.Root, "folder-confirmation.key")).ShouldBeTrue();
    }

    [Fact]
    public async Task Withdraw_WhilePaused_DeletesTheHistoryAndKeepsTheKey()
    {
        O.Folders.Reading = Raised(ClaudeOtherOwner());
        await GiveAsync(ClaudeKind());
        H.AddClaude("s1");
        await H.RunAsync();
        O.Folders.Reading = Raised(ClaudeOtherOwner(ClaudeFinal + "-moved"));

        (await O.Service.WithdrawAsync(History, ConsentSurface.Settings, Ct)).ShouldBe(ConsentChangeResult.Done);

        O.Fx.Fs.Directory.Exists(O.Fx.Rows.Folder).ShouldBeFalse();
        O.Fx.Fs.File.Exists(O.Fx.Fs.Path.Combine(O.Fx.Root, "folder-confirmation.key")).ShouldBeTrue();
    }

    [Fact]
    public async Task GiveAfterWithdraw_FlagRaised_NeedsANewConfirmation()
    {
        O.Folders.Reading = Raised(ClaudeOtherOwner());
        await GiveAsync(ClaudeKind());
        await O.Service.WithdrawAsync(History, ConsentSurface.Settings, Ct);

        (await O.Service.GiveAsync(History, Shown(), Ct)).ShouldBe(ConsentChangeResult.FolderConfirmationRequired);
        await GiveAsync(ClaudeKind());
    }

    [Fact]
    public async Task Startup_WhilePaused_RecoveryWaitsAndDeletesNothing()
    {
        await GiveAsync();
        await O.Fx.Rows.RefreshHasherAsync();
        var slice = O.Fx.Rows.Slice("main.jsonl", StoreFixture.Day(12, 20), session: "s1");
        O.Fx.Rows.Hooked!.BeforeMove = (_, destination) =>
        {
            if (destination.EndsWith(".jsonl", StringComparison.Ordinal))
            {
                throw new System.IO.IOException("The process was killed before a month file was written.");
            }
        };
        await Should.ThrowAsync<System.IO.IOException>(() => p.Decorated.UpsertAsync([slice], [], StoreFixture.SessionsOf([slice]), StoreFixture.Built, Ct));
        O.Fx.Rows.Hooked.BeforeMove = null;
        O.Folders.Reading = Raised(ClaudeOtherOwner());
        var before = Files();

        await O.Service.StartAsync(Ct);

        Files().ShouldBe(before);
        O.Fx.Fs.File.Exists(O.Fx.Rows.JournalPath).ShouldBeTrue();
        O.Fx.Rows.Stored("2026-12").ShouldBeEmpty();
    }
}
