using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using SessionInsights.Application.Common;
using SessionInsights.Application.Insights;
using SessionInsights.Application.Sessions;
using SessionInsights.Application.Snapshots;
using SessionInsights.Domain.Sessions;
using SessionInsights.Infrastructure.Insights;
using SessionInsights.Infrastructure.Sessions;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Insights;

/// <summary>Stored records of sessions without a transcript (#254). Made-up data only.</summary>
public sealed class StoredSessionPromptsTests
{
    private const string Id = "0b6f1c2e-1111-2222-3333-abcdefabcdef";

    private static readonly CancellationToken Ct = CancellationToken.None;

    private readonly PromptStoreFixture f = new();
    private readonly IConsentService consent = Substitute.For<IConsentService>();
    private readonly PromptRecordPassTests.FakeExcluded excluded = new();
    private readonly PromptRecordPassTests.FakeReader claude = new(SessionSource.Claude);
    private readonly PromptRecordPassTests.FakeReader copilot = new(SessionSource.Copilot);
    private readonly ListLogger<StoredSessionPrompts> logger = new();

    public StoredSessionPromptsTests()
    {
        consent.StateOf(InsightsConsentKinds.PromptRecords).Returns(ConsentState.Given);

        // Only the folder of Claude Code is there: a user of one CLI.
        f.Fs.AddDirectory(@"D:\claude");
    }

    private StoredSessionPrompts Sut(IPromptRecordStore? store = null) => new(
        consent,
        store ?? f.Store,
        excluded,
        [claude, copilot],
        f.Fs,
        Options.Create(new SessionInsightsOptions { DataRoot = PromptStoreFixture.Root, ClaudeRoot = @"D:\claude", CopilotRoot = @"D:\copilot" }),
        f.Clock,
        logger);

    private async Task SeedAsync()
    {
        var draft = PromptStoreFixture.Draft() with { SessionId = Id };
        (await f.Write(draft with { PromptId = "p3", PromptIndex = 2, ContextTokens = null }, draft)).ShouldBe(InsightsWriteResult.Written);
    }

    private Task<IReadOnlyList<StoredPrompt>?> Read(string id = Id) => Sut().ReadAsync(id, Ct);

    [Fact]
    public async Task Read_TranscriptGone_GivesTheRowsInIndexOrderWithTheirGap()
    {
        await SeedAsync();

        var rows = await Read(Id.ToUpperInvariant());

        rows.ShouldBe([
            new StoredPrompt("claude", 0, new DateOnly(2026, 12, 1), 10),
            new StoredPrompt("claude", 2, new DateOnly(2026, 12, 1), null)]);
    }

    [Theory]
    [InlineData(ConsentState.Given, true)]
    [InlineData(ConsentState.NewTextPending, true)]
    [InlineData(ConsentState.NewTextDeclined, true)]
    [InlineData(ConsentState.Withdrawn, false)]
    [InlineData(ConsentState.Declined, false)]
    [InlineData(ConsentState.NotAsked, false)]
    [InlineData(ConsentState.RecordMissing, false)]
    [InlineData(ConsentState.RecordUnreadable, false)]
    public async Task Read_ConsentState_DecidesWhetherRowsAreServed(ConsentState state, bool served)
    {
        await SeedAsync();
        consent.StateOf(InsightsConsentKinds.PromptRecords).Returns(state);

        ((await Read()) is not null).ShouldBe(served);
    }

    [Fact]
    public async Task Read_WithdrawnDuringTheRead_GivesNothing()
    {
        await SeedAsync();
        consent.StateOf(InsightsConsentKinds.PromptRecords).Returns(ConsentState.Given, ConsentState.Withdrawn);

        (await Read()).ShouldBeNull();
    }

    [Fact]
    public async Task Read_WithAPendingDelete_GivesNothing()
    {
        await SeedAsync();
        f.Add("prompts.delete-pending", "{}");

        (await Read()).ShouldBeNull();
    }

    [Fact]
    public async Task Read_RowsPastRetention_AreLeftOut()
    {
        await SeedAsync();
        f.Clock.Now = f.Clock.Now.AddMonths(InsightsRetention.Months + 1);

        (await Read()).ShouldBeNull();
    }

    [Fact]
    public async Task Read_AnExcludedSession_GivesNothingAlthoughItsRowsAreStored()
    {
        await SeedAsync();
        excluded.Keys.Add(new SessionKeyRef("claude", Id.ToUpperInvariant()));

        (await Read()).ShouldBeNull();
    }

    [Fact]
    public async Task Read_WhenTheExcludedListCannotBeRead_GivesNothing()
    {
        await SeedAsync();
        excluded.Fails = true;

        (await Read()).ShouldBeNull();
    }

    [Fact]
    public async Task Read_WhenTheTranscriptIsStillThere_GivesNothing()
    {
        await SeedAsync();
        claude.Groups[Id] = new SessionFileGroup(Id, "signature", []);

        (await Read()).ShouldBeNull();
    }

    [Fact]
    public async Task Read_WhenTheFolderOfTheRowsIsMissing_GivesNothing()
    {
        await SeedAsync();
        f.Fs.Directory.Delete(@"D:\claude");

        (await Read()).ShouldBeNull();
    }

    [Fact]
    public async Task Read_WhenDiscoveryFails_GivesNothingAndLogsTheTypeOnly()
    {
        await SeedAsync();
        copilot.Throws = new UnauthorizedAccessException(@"C:\sentinel-path");

        (await Read()).ShouldBeNull();

        string.Join('\n', logger.AllText()).ShouldNotContain("sentinel");
    }

    [Fact]
    public async Task Read_WhenTheStoreCannotBeRead_GivesNothing()
    {
        var store = Substitute.For<IPromptRecordStore>();
        store.ReadAsync(Arg.Any<string>(), Arg.Any<InsightsDayRange>(), Arg.Any<CancellationToken>()).Throws(new IOException("held"));

        (await Sut(store).ReadAsync(Id, Ct)).ShouldBeNull();

        logger.Entries.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Read_NothingStored_GivesNothing()
    {
        (await Read()).ShouldBeNull();
    }
}
