using System;
using System.Collections.Generic;
using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;
using SessionInsights.Application.Insights;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Consent;
using SessionInsights.Infrastructure.Insights;
using SessionInsights.Infrastructure.Snapshots;
using SessionInsights.Infrastructure.Tests.Consent;
using SessionInsights.Infrastructure.Tests.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Insights;

internal sealed class FakeSalt : IInsightsSalt
{
    public ProjectHasher? Hasher { get; set; } = new("salt-1", [1, 2, 3]);

    public Action? OnGetOrCreate { get; set; }

    public ProjectHasher? GetOrCreate()
    {
        OnGetOrCreate?.Invoke();
        return Hasher;
    }

    public ProjectHasher? StartNew() => Hasher = new("salt-2", [4, 5, 6]);

    public void DeleteLeftoverTemps()
    {
    }
}

internal sealed class FakeConfirmation : IInsightsFolderConfirmation
{
    public bool Confirmed { get; set; }

    public bool IsConfirmed(string consentKind) => Confirmed;
}

internal sealed class FixedClock : TimeProvider
{
    public DateTimeOffset Now { get; set; } = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => Now;

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
}

/// <summary>The store of the per-prompt records over a mock file system. Made-up data only.</summary>
internal sealed class PromptStoreFixture
{
    public const string Root = @"D:\data";

    public PromptStoreFixture(MockFileSystem? fs = null, bool realSalt = false, Func<MockFileSystem, IFileSystem>? wrap = null, bool startupFinished = true, bool hookRecord = false)
    {
        Fs = fs ?? new(new Dictionary<string, MockFileData>(), @"C:\work");
        Gate.Given.Add(InsightsConsentKinds.PromptRecords);
        var options = Options.Create(new SessionInsightsOptions { DataRoot = Root });
        var wrapped = wrap?.Invoke(Fs) ?? Fs;
        // Off by default: tests rely on the consent record passing the hooks.
        Record = new ConsentStore(hookRecord ? wrapped : Fs, options, new FakeFileAccess());
        var snapshots = new SnapshotStore(Fs, options, Gate, Access, new ContributionIdBuilder(), new ListLogger<SnapshotStore>());
        Answers = new InsightsConsent(Record, snapshots);
        if (startupFinished)
        {
            Startup.MarkFinished();
        }

        Store = new PromptRecordStore(
            wrapped,
            options,
            Gate,
            Access,
            Folders,
            Confirmation,
            realSalt ? new InsightsSalt(Fs, options, Access, new ListLogger<InsightsSalt>()) : Salt,
            Answers,
            Record,
            Startup,
            Clock,
            new ListLogger<PromptRecordStore>());
    }

    public ConsentStartupState Startup { get; } = new();

    public MockFileSystem Fs { get; }

    public ConsentStore Record { get; }

    public InsightsConsent Answers { get; }

    public SwitchGate Gate { get; } = new();

    public FakeAccess Access { get; } = new();

    public FakeOwnFolders Folders { get; } = new();

    public FakeConfirmation Confirmation { get; } = new();

    public FakeSalt Salt { get; } = new();

    public FixedClock Clock { get; } = new();

    public PromptRecordStore Store { get; }

    public string At(string relative) => Fs.Path.Combine(Root, relative);

    public string Text(string relative) => Fs.File.ReadAllText(At(relative));

    public void Add(string relative, string content) => Fs.AddFile(At(relative), new MockFileData(content));

    public bool Has(string relative) => Fs.File.Exists(At(relative));

    public Task<InsightsWriteResult> Write(params PromptDraft[] drafts) => Store.UpsertAsync(drafts, CancellationToken.None);

    public Task Purge() => Store.PurgeAsync(CancellationToken.None);

    public static PromptDraft Draft(string promptId = "p1", string day = "2026-12-01", long? tokens = 10) => new()
    {
        Source = "claude",
        SessionId = "s1",
        SessionStartedAt = new DateTimeOffset(DateOnly.Parse(day, System.Globalization.CultureInfo.InvariantCulture), TimeOnly.MinValue, TimeSpan.Zero),
        ProjectKey = @"C:\made-up\project",
        PromptId = promptId,
        PromptIndex = 0,
        Day = DateOnly.Parse(day, System.Globalization.CultureInfo.InvariantCulture),
        ContextTokens = tokens,
    };

    public static string Row(string promptId, string? day, int schemaVersion = 1) =>
        $"{{\"source\":\"claude\",\"sessionId\":\"s1\",\"projectHash\":\"h\",\"saltId\":\"x\",\"promptId\":\"{promptId}\",\"promptIndex\":0,"
        + (day is null ? "" : $"\"day\":\"{day}\",")
        + $"\"schemaVersion\":{schemaVersion}}}";
}

public sealed class PromptRecordStoreTests
{
    private const string December = @"prompts\2026-12.jsonl";

    private readonly PromptStoreFixture f = new();

    [Fact]
    public async Task Upsert_Twice_EqualsOnce()
    {
        (await f.Write(PromptStoreFixture.Draft())).ShouldBe(InsightsWriteResult.Written);
        var once = f.Text(December);

        (await f.Write(PromptStoreFixture.Draft())).ShouldBe(InsightsWriteResult.Written);

        f.Text(December).ShouldBe(once);
        once.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length.ShouldBe(1);
    }

    [Fact]
    public async Task Upsert_DayMovedToAnotherMonth_LeavesOneRow()
    {
        await f.Write(PromptStoreFixture.Draft(day: "2026-11-30"));

        await f.Write(PromptStoreFixture.Draft(day: "2026-12-01"));

        f.Has(@"prompts\2026-11.jsonl").ShouldBeFalse();
        f.Text(December).Split('\n', StringSplitOptions.RemoveEmptyEntries).Length.ShouldBe(1);
    }

    [Fact]
    public async Task Upsert_RowsMovingInAChain_KeepsEveryRowOnce()
    {
        await f.Write(PromptStoreFixture.Draft("a", "2026-10-31"), PromptStoreFixture.Draft("b", "2026-11-30"));

        await f.Write(PromptStoreFixture.Draft("a", "2026-11-01"), PromptStoreFixture.Draft("b", "2026-12-01"));

        f.Has(@"prompts\2026-10.jsonl").ShouldBeFalse();
        f.Text(@"prompts\2026-11.jsonl").ShouldContain("\"promptId\":\"a\"");
        f.Text(@"prompts\2026-11.jsonl").ShouldNotContain("\"promptId\":\"b\"");
        f.Text(December).ShouldContain("\"promptId\":\"b\"");
    }

    [Fact]
    public async Task Purge_EmptyFolderThatItDidNotEmpty_Stays()
    {
        f.Fs.AddDirectory(f.At("prompts"));

        await f.Purge();

        f.Fs.Directory.Exists(f.At("prompts")).ShouldBeTrue();
    }

    [Fact]
    public async Task Upsert_WritesNoProjectPathAndNoAgentWorkingTime()
    {
        await f.Write(PromptStoreFixture.Draft());

        var text = f.Text(December);
        text.ShouldNotContain("made-up");
        text.ShouldNotContain("agentWorkingMs");
        text.ShouldContain("\"saltId\":\"salt-1\"");
        text.ShouldContain("\"schemaVersion\":1");
    }

    [Fact]
    public async Task Upsert_WithoutConsent_WritesNothingAndCreatesNoFolder()
    {
        f.Gate.Given.Remove(InsightsConsentKinds.PromptRecords);

        (await f.Write(PromptStoreFixture.Draft())).ShouldBe(InsightsWriteResult.NotGiven);

        f.Fs.AllFiles.ShouldBeEmpty();
        f.Fs.Directory.Exists(PromptStoreFixture.Root).ShouldBeFalse();
        f.Folders.Reads.ShouldBe(0);
    }

    [Fact]
    public async Task Upsert_FlagRaisedAndNotConfirmed_WritesNothingAndReportsIt()
    {
        f.Folders.Reading = OwnSessionsFixture.Raised(OwnSessionsFixture.ClaudeOtherOwner());

        (await f.Write(PromptStoreFixture.Draft())).ShouldBe(InsightsWriteResult.FolderNotConfirmed);

        f.Fs.AllFiles.ShouldBeEmpty();
        f.Store.Gate().ShouldBe(InsightsWriteResult.FolderNotConfirmed);
    }

    [Fact]
    public async Task Upsert_FlagRaisedAndConfirmed_Writes()
    {
        f.Folders.Reading = OwnSessionsFixture.Raised(OwnSessionsFixture.ClaudeOtherOwner());
        f.Confirmation.Confirmed = true;

        (await f.Write(PromptStoreFixture.Draft())).ShouldBe(InsightsWriteResult.Written);
    }

    [Fact]
    public async Task Upsert_LeftoverTempFile_LeavesPreviousMonthReadable()
    {
        await f.Write(PromptStoreFixture.Draft());
        f.Add(December + ".tmp", "{\"promptId\":\"half");

        (await f.Write(PromptStoreFixture.Draft("p2"))).ShouldBe(InsightsWriteResult.Written);

        f.Text(December).Split('\n', StringSplitOptions.RemoveEmptyEntries).Length.ShouldBe(2);
    }

    [Theory]
    [InlineData(2, nameof(InsightsWriteResult.NewerVersion))]
    [InlineData(0, nameof(InsightsWriteResult.UnreadableMonthFile))]
    public async Task Upsert_NewerOrDamagedMonthFile_WritesNothing(int schemaVersion, string expected)
    {
        var content = PromptStoreFixture.Row("old", "2026-11-01", schemaVersion) + "\n";
        f.Add(@"prompts\2026-11.jsonl", content);

        (await f.Write(PromptStoreFixture.Draft())).ToString().ShouldBe(expected);

        f.Has(December).ShouldBeFalse();
        f.Text(@"prompts\2026-11.jsonl").ShouldBe(content);
    }

    [Fact]
    public async Task Upsert_ForeignFileUnderOurName_IsRenamedAsideAndTheWriteGoesOn()
    {
        f.Add(December, "{\"recipe\":\"soup\"}\n");

        (await f.Write(PromptStoreFixture.Draft())).ShouldBe(InsightsWriteResult.Written);

        f.Text(@"prompts\2026-12.not-from-session-insights.jsonl").ShouldBe("{\"recipe\":\"soup\"}\n");
        f.Text(December).ShouldContain("\"promptId\":\"p1\"");
    }

    [Fact]
    public async Task Upsert_SaltUnavailable_WritesNothing()
    {
        f.Salt.Hasher = null;

        (await f.Write(PromptStoreFixture.Draft())).ShouldBe(InsightsWriteResult.SaltUnavailable);

        f.Has(December).ShouldBeFalse();
    }

    [Fact]
    public async Task Upsert_FolderCannotBeRestricted_WritesNothing()
    {
        f.Access.Succeeds = false;

        (await f.Write(PromptStoreFixture.Draft())).ShouldBe(InsightsWriteResult.FolderNotRestricted);

        f.Fs.Directory.Exists(f.At("prompts")).ShouldBeFalse();
    }

    [Fact]
    public async Task Upsert_RowPastRetention_IsNotStored()
    {
        (await f.Write(PromptStoreFixture.Draft(day: "2025-12-14"))).ShouldBe(InsightsWriteResult.Written);

        f.Fs.Directory.Exists(f.At("prompts")).ShouldBeFalse();
    }

    [Fact]
    public async Task Purge_WholeMonthPast_DeletesTheFile_AlsoNewerAndWithoutConsent()
    {
        f.Gate.Given.Clear();
        f.Add(@"prompts\2025-10.jsonl", PromptStoreFixture.Row("a", "2025-10-31", 2) + "\n");
        f.Add(@"prompts\2025-11.jsonl", "not json\n");

        await f.Purge();

        f.Fs.AllFiles.ShouldNotContain(path => path.EndsWith(".jsonl", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Purge_NewerBoundaryMonth_RemovesExpiredLinesAndKeepsTheRestByteForByte()
    {
        // Cut-off 2025-12-15. A line without a readable day counts as 2025-12-01.
        var kept1 = PromptStoreFixture.Row("kept", "2025-12-15", 2) + "\r\n";
        var kept2 = "  {\"promptId\":\"odd\",  \"day\":\"2025-12-31\",\"schemaVersion\":2,\"new\":1}";
        f.Add(
            @"prompts\2025-12.jsonl",
            PromptStoreFixture.Row("expired", "2025-12-14", 2) + "\n" + kept1 + PromptStoreFixture.Row("undated", null, 2) + "\n" + kept2);

        await f.Purge();

        f.Text(@"prompts\2025-12.jsonl").ShouldBe(kept1 + kept2);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Purge_UnreadableMonthFile_GoesOnceItsFirstDayIsPast(bool past)
    {
        var name = past ? @"prompts\2025-12.jsonl" : @"prompts\2026-01.jsonl";
        f.Add(name, "{\"promptId\":\"cut off");

        await f.Purge();

        f.Has(name).ShouldBe(!past);
    }

    [Fact]
    public async Task Purge_LeavesAForeignFile_AndCreatesNothingWithoutAFolder()
    {
        await f.Purge();
        f.Fs.Directory.Exists(PromptStoreFixture.Root).ShouldBeFalse();

        f.Add(@"prompts\2020-01.jsonl", "{\"recipe\":\"soup\"}\n");
        await f.Purge();

        f.Has(@"prompts\2020-01.jsonl").ShouldBeTrue();
    }
}
