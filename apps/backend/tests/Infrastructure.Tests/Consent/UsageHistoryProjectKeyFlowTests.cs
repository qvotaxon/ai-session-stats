using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Consent;

/// <summary>The user's action "start a new project key" through the real consent layer (issue #641, step 3).</summary>
public sealed class UsageHistoryProjectKeyFlowTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    private const string History = ConsentKinds.UsageHistory;

    private static Dictionary<string, string> BytesUnderRoot(ConsentFixture f) =>
        f.AllFiles().ToDictionary(file => file, file => Convert.ToBase64String(f.Fs.File.ReadAllBytes(f.Fs.Path.Combine(f.Root, file))));

    private static void Setup(ConsentFixture f, string row)
    {
        switch (row)
        {
            case "fresh-install":
                break;
            case "not-asked":
                f.Seed("");
                break;
            case "declined":
                f.Seed(ConsentFixture.Kind(History, ConsentFixture.Answer("decline", 1, 1)));
                break;
            case "withdrawn-finished":
                f.Seed(ConsentFixture.Kind(History, ConsentFixture.Answer("give", 1, 1), ConsentFixture.Answer("withdraw", 1, 2)));
                break;
            case "withdrawn-unfinished":
                f.Seed(ConsentFixture.Kind(History, ConsentFixture.Answer("give", 1, 1), ConsentFixture.Answer("withdraw", 1, 2)));
                f.WriteFolder("2026-12.jsonl", "row");
                break;
            case "new-text-pending":
                f.Seed(ConsentFixture.Kind(History, ConsentFixture.Answer("give", 1, 1)));
                f.Versions[History] = 2;
                break;
            case "new-text-declined":
                f.Seed(ConsentFixture.Kind(History, ConsentFixture.Answer("give", 1, 1), ConsentFixture.Answer("decline", 2, 2)));
                f.Versions[History] = 2;
                break;
            case "record-missing":
                f.WriteFolder("2026-12.jsonl", "row");
                break;
            case "record-unreadable":
                f.WriteRoot("consents.json", "{ this is not json");
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(row), row, null);
        }
    }

    [Theory]
    [InlineData("fresh-install", ConsentState.NotAsked)]
    [InlineData("not-asked", ConsentState.NotAsked)]
    [InlineData("declined", ConsentState.Declined)]
    [InlineData("withdrawn-finished", ConsentState.Withdrawn)]
    [InlineData("withdrawn-unfinished", ConsentState.Withdrawn)]
    [InlineData("new-text-pending", ConsentState.NewTextPending)]
    [InlineData("new-text-declined", ConsentState.NewTextDeclined)]
    [InlineData("record-missing", ConsentState.RecordMissing)]
    [InlineData("record-unreadable", ConsentState.RecordUnreadable)]
    public async Task NewProjectKey_ConsentStates_NotGivenWritesNothing(string row, ConsentState state)
    {
        var f = new ConsentFixture();
        Setup(f, row);
        f.Service.StateOf(History).ShouldBe(state);
        var rootExisted = f.Fs.Directory.Exists(f.Root);
        var filesBefore = BytesUnderRoot(f);
        var lockBefore = f.Fs.File.Exists(f.Rows.LockPath);

        var result = await f.NewProjectKey().StartNewProjectKeyAsync(Ct);

        result.ShouldBe(NewProjectKeyResult.NotGiven);
        BytesUnderRoot(f).ShouldBe(filesBefore);
        f.Fs.File.Exists(f.Rows.LockPath).ShouldBe(lockBefore, "the lock file is present after exactly when it was present before");
        f.AsideFiles().ShouldBeEmpty();
        f.Fs.Directory.Exists(f.Root).ShouldBe(rootExisted, "a refused action creates no data root");
        f.Fs.File.Exists(f.Rows.SaltPath).ShouldBe(filesBefore.ContainsKey("snapshots\\salt.json"));
    }

    [Fact]
    public async Task NewProjectKey_GivenSaltMissing_CreatesSalt()
    {
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();
        f.Fs.File.Delete(f.Rows.SaltPath);
        f.Service.StateOf(History).ShouldBe(ConsentState.Given);
        var filesBefore = BytesUnderRoot(f);
        var consentsBefore = f.ReadConsents();

        var result = await f.NewProjectKey().StartNewProjectKeyAsync(Ct);

        result.ShouldBe(NewProjectKeyResult.Created);
        f.Fs.File.Exists(f.Rows.SaltPath).ShouldBeTrue();
        BytesUnderRoot(f).ShouldNotBe(filesBefore);
        f.ReadConsents().ShouldBe(consentsBefore);
        f.Service.StateOf(History).ShouldBe(ConsentState.Given);
        (await f.Snapshots.GetProjectHasherAsync(Ct)).ShouldNotBeNull();
    }

    [Theory]
    [InlineData("given")]
    [InlineData("declined")]
    [InlineData("not-asked")]
    public async Task NewProjectKey_DoesNotChangeConsentState(string namesState)
    {
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();
        switch (namesState)
        {
            case "given":
                (await f.Service.GiveAsync(ConsentKinds.AgentNames, Ct)).ShouldBeDone();
                break;
            case "declined":
                (await f.Service.DeclineAsync(ConsentKinds.AgentNames, Ct)).ShouldBeDone();
                break;
        }

        f.Fs.File.Delete(f.Rows.SaltPath);
        var consentsBefore = f.ReadConsents();
        var historyBefore = f.Service.StateOf(History);
        var namesBefore = f.Service.StateOf(ConsentKinds.AgentNames);

        var result = await f.NewProjectKey().StartNewProjectKeyAsync(Ct);

        result.ShouldBe(NewProjectKeyResult.Created);
        f.ReadConsents().ShouldBe(consentsBefore);
        f.Service.StateOf(History).ShouldBe(historyBefore);
        f.Service.StateOf(ConsentKinds.AgentNames).ShouldBe(namesBefore);
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    public async Task NewProjectKey_WriteFails_ReturnsFailedAndStaysPaused(Type failure)
    {
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();
        f.Fs.File.Delete(f.Rows.SaltPath);
        var consentsBefore = f.ReadConsents();
        var flow = f.NewProjectKey();
        var fired = 0;
        f.Rows.Hooked!.BeforeMove = (_, destination) =>
        {
            if (destination.EndsWith("salt.json", StringComparison.Ordinal) && fired++ == 0)
            {
                throw (Exception)Activator.CreateInstance(failure, "disk full")!;
            }
        };

        NewProjectKeyResult result = default;
        await Should.NotThrowAsync(async () => result = await flow.StartNewProjectKeyAsync(Ct));

        fired.ShouldBe(1, "the salt move was tried and failed");
        result.ShouldBe(NewProjectKeyResult.Failed);
        f.ReadConsents().ShouldBe(consentsBefore);
        (await f.Snapshots.GetProjectHasherAsync(Ct)).ShouldBeNull("the store stays paused");

        (await flow.StartNewProjectKeyAsync(Ct)).ShouldBe(NewProjectKeyResult.Created);
        (await f.Snapshots.GetProjectHasherAsync(Ct)).ShouldNotBeNull();
    }
}
