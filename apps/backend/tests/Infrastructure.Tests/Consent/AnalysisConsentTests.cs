using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SessionInsights.Application.AiCalls;
using SessionInsights.Application.Common;
using SessionInsights.Application.Insights;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Consent;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.Consent.ConsentFixture;

namespace SessionInsights.Infrastructure.Tests.Consent;

/// <summary>The consent layer with the four kinds for AI analysis and data sources (issue #874).</summary>
public sealed class AnalysisConsentTests
{
    private static readonly string Names = Path.Combine("names", "2026-12.jsonl");

    private const string Journal = "write-pending.json";

    private static System.Threading.CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string> Kinds => new(AnalysisConsentKinds.All);

    // The default catalogue has no text for these kinds, so a test that answers one gives it a version itself.
    private static ConsentFixture Fixture()
    {
        var f = new ConsentFixture();
        foreach (var kind in AnalysisConsentKinds.All)
        {
            f.Versions[kind] = 1;
        }

        f.Versions[InsightsConsentKinds.PromptRecords] = 1;
        return f;
    }

    // Every entry of the record except that of the answered kind, so that a change or a new entry of any other kind shows.
    private static Dictionary<string, string> OtherEntries(ConsentFixture f, string answered) =>
        JsonNode.Parse(f.ReadConsents())!["kinds"]!.AsObject().Where(entry => entry.Key != answered)
            .ToDictionary(entry => entry.Key, entry => entry.Value!.ToJsonString());

    // The kinds besides usage-history and agent-names that an answer to one analysis kind must leave alone.
    private static IEnumerable<string> Neighbours(string answered) =>
        AnalysisConsentKinds.All.Append(InsightsConsentKinds.PromptRecords)
            .Where(kind => kind != answered)
            .Select(kind => Kind(kind, Answer("give", 1, 4)));

    private static Dictionary<string, string> Stored(ConsentFixture f) =>
        f.Fs.Directory.GetFiles(f.Folder, "*", SearchOption.AllDirectories).ToDictionary(file => file, f.Fs.File.ReadAllText);

    private static ConsentFixture Seeded(params string[] extra)
    {
        var f = Fixture();
        f.Seed(string.Join(
            ',',
            new[] { Kind(ConsentKinds.UsageHistory, Answer("give", 1, 1)), Kind(ConsentKinds.AgentNames, Answer("give", 1, 2)) }.Concat(extra)));
        f.WriteFolder(Names, "old name");
        f.WriteFolder(Journal, "not readable");
        return f;
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task ShippedCatalogue_KindIsOffAndCannotBeAnswered(string kind)
    {
        var f = new ConsentFixture();
        var reader = new ConsentStateReader(f.Store, f.Fs, ConsentCatalogue.Default);
        var service = new ConsentService(f.Store, reader, f.Snapshots, ConsentCatalogue.Default, f.Clock);
        var before = f.AllFiles();

        service.StateOf(kind).ShouldBe(ConsentState.NotAsked);
        new ConsentGate(reader).IsGiven(kind).ShouldBeFalse();
        // Shown is made by hand: the helper that takes only the kind asks the catalogue for a version, and there is none.
        (await service.GiveAsync(kind, OwnSessionsFixture.Shown(), Ct)).ShouldBe(ConsentChangeResult.UnknownKind);
        (await service.DeclineAsync(kind, OwnSessionsFixture.Shown(), Ct)).ShouldBe(ConsentChangeResult.UnknownKind);
        (await service.WithdrawAsync(kind, ConsentSurface.Prompt, Ct)).ShouldBe(ConsentChangeResult.UnknownKind);

        f.AllFiles().ShouldBe(before);
        f.Fs.File.Exists(f.ConsentsPath).ShouldBeFalse();
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Give_LeavesOtherKindsStoredFilesAndAnOpenNamesWithdrawal(string kind)
    {
        var f = Fixture();
        f.Seed(string.Join(
            ',',
            new[] { Kind(ConsentKinds.UsageHistory, Answer("give", 1, 1)), Kind(ConsentKinds.AgentNames, Answer("give", 1, 2), Answer("withdraw", 1, 3)) }
                .Concat(Neighbours(kind))));
        f.WriteFolder(Names, "old name");
        f.WriteFolder(Journal, "not readable");
        // Written before the seeded withdrawal, so that it belongs to the unfinished one.
        f.Fs.File.SetLastWriteTimeUtc(f.Fs.Path.Combine(f.Folder, Journal), new System.DateTime(2026, 12, 1, 9, 0, 0, System.DateTimeKind.Utc));
        var (others, stored) = (OtherEntries(f, kind), Stored(f));

        (await f.Service.GiveAsync(kind, Ct)).ShouldBe(ConsentChangeResult.Done);

        f.Service.StateOf(kind).ShouldBe(ConsentState.Given);
        OtherEntries(f, kind).ShouldBe(others, ignoreOrder: true);
        Stored(f).ShouldBe(stored, ignoreOrder: true);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Decline_LeavesOtherKindsAndStoredFiles(string kind)
    {
        var f = Seeded([.. Neighbours(kind)]);
        var (others, stored) = (OtherEntries(f, kind), Stored(f));

        (await f.Service.DeclineAsync(kind, Ct)).ShouldBe(ConsentChangeResult.Done);

        f.Service.StateOf(kind).ShouldBe(ConsentState.Declined);
        OtherEntries(f, kind).ShouldBe(others, ignoreOrder: true);
        Stored(f).ShouldBe(stored, ignoreOrder: true);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Withdraw_LeavesOtherKindsAndStoredFiles(string kind)
    {
        var f = Seeded([.. Neighbours(kind).Append(Kind(kind, Answer("give", 1, 3)))]);
        var (others, stored) = (OtherEntries(f, kind), Stored(f));

        (await f.Service.WithdrawAsync(kind, Ct)).ShouldBe(ConsentChangeResult.Done);

        f.Service.StateOf(kind).ShouldBe(ConsentState.Withdrawn);
        OtherEntries(f, kind).ShouldBe(others, ignoreOrder: true);
        Stored(f).ShouldBe(stored, ignoreOrder: true);
    }

    [Fact]
    public async Task Classification_FollowsTheConsentOnEveryCall()
    {
        var o = new OwnSessionsFixture();
        o.Fx.Versions[AnalysisConsentKinds.AiPromptAnalysis] = 1;
        var consent = new OwnSessionsConsentGate(o.Fx.Gate, o.Fx.Store, o.Folders, o.Key, NullLogger<OwnSessionsConsentGate>.Instance);
        var processes = Substitute.For<IProcessRunner>();
        processes.RunAsync(Arg.Any<ProcessSpec>(), Arg.Any<System.Threading.CancellationToken>()).Returns(new ProcessResult(0, "", ""));
        var gate = TestAiCalls.Gate(
            processes, TestAiCalls.Policy(consent, o.Service, new OwnSessionsStatusReader(o.Folders, o.Fx.Store, o.Key)));
        var spec = new ProcessSpec("cli", ["-p"], "folder", StandardInput: "text");

        var before = await gate.RunAsync<SessionClassificationPurpose>(spec, Ct);
        before.Decision.ShouldBe(new AiCallDecision(false, AiCallReasons.ConsentRequired, AnalysisConsentKinds.AiPromptAnalysis));
        processes.ReceivedCalls().ShouldBeEmpty();

        (await o.Service.GiveAsync(AnalysisConsentKinds.AiPromptAnalysis, Ct)).ShouldBe(ConsentChangeResult.Done);
        (await gate.RunAsync<SessionClassificationPurpose>(spec, Ct)).Decision.Allowed.ShouldBeTrue();

        (await o.Service.WithdrawAsync(AnalysisConsentKinds.AiPromptAnalysis, Ct)).ShouldBe(ConsentChangeResult.Done);
        (await gate.RunAsync<SessionClassificationPurpose>(spec, Ct)).Decision.Allowed.ShouldBeFalse();
        processes.ReceivedCalls().Count().ShouldBe(1);
    }
}
