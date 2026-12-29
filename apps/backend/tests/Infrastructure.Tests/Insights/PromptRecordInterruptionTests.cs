using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.Insights;
using SessionInsights.Infrastructure.Insights;
using SessionInsights.Infrastructure.Tests.Consent;
using SessionInsights.Infrastructure.Tests.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Insights;

/// <summary>What changes under the store's feet: the consent, a transcript, a file in use, a crash.</summary>
public sealed class PromptRecordInterruptionTests
{
    private const int SharingViolation = unchecked((int)0x80070020);
    private const string Marker = "prompts.delete-pending";
    private const string Duplicate = """{"clearedAt":"2026-12-10T00:00:00.000Z","clearedAt":"2026-12-11T00:00:00.000Z","schemaVersion":1}""";

    private static readonly CancellationToken Ct = CancellationToken.None;

    [Theory]
    [InlineData("consent", nameof(InsightsWriteResult.NotGiven))]
    [InlineData("flag", nameof(InsightsWriteResult.FolderNotConfirmed))]
    public async Task Backfill_GateClosesDuringTheLastRead_WritesNothing(string what, string expected)
    {
        var f = new PromptStoreFixture();
        var reader = new ChangingReader(() =>
        {
            if (what == "consent")
            {
                f.Gate.Given.Clear();
            }
            else
            {
                f.Folders.Reading = OwnSessionsFixture.Raised(OwnSessionsFixture.ClaudeOtherOwner());
            }
        });

        (await f.Store.BackfillAsync(reader, Ct)).ToString().ShouldBe(expected);

        f.Fs.AllFiles.ShouldNotContain(p => p.EndsWith(".jsonl", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("write")]
    [InlineData("start")]
    [InlineData("grant")]
    public async Task WithdrawalWhileTheDeleteTimeIsRewritten_WritesNoRowAndNoSalt(string operation)
    {
        HookedFile? file = null;
        var f = new PromptStoreFixture(realSalt: true, wrap: fs => new HookedFileSystem(fs, file = new HookedFile(fs), fs.Directory));
        f.Add("consents.json", """{"schemaVersion":1,"kinds":{}}""");
        (await f.Answers.SetClearedAtAsync(InsightsConsentKinds.PromptRecords, DateTimeOffset.Parse("2026-11-01T00:00:00Z", CultureInfo.InvariantCulture), Ct)).ShouldBeTrue();
        var rewritten = false;
        file!.BeforeMove = (_, target) =>
        {
            if (target.EndsWith("cleared.json", StringComparison.Ordinal))
            {
                rewritten = true;
                f.Gate.Given.Clear();
            }
        };

        await (operation switch
        {
            "write" => f.Write(PromptStoreFixture.Draft()),
            "start" => f.Store.StartAsync(Ct),
            _ => f.Store.GrantAsync(Ct),
        });

        rewritten.ShouldBeTrue();
        f.Fs.AllFiles.ShouldNotContain(p => p.EndsWith(".jsonl", StringComparison.Ordinal) || p.EndsWith("insights-salt.json", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WithdrawalWhileTheSaltIsRead_WritesNoRow()
    {
        var f = new PromptStoreFixture();
        f.Salt.OnGetOrCreate = f.Gate.Given.Clear;

        var written = await f.Write(PromptStoreFixture.Draft());

        written.ShouldBe(InsightsWriteResult.NotGiven);
        f.Fs.AllFiles.ShouldNotContain(p => p.EndsWith(".jsonl", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(Marker, nameof(InsightsWriteResult.DeletePending))]
    [InlineData(@"prompts\cleared.json", nameof(InsightsWriteResult.WatermarkUnreadable))]
    public async Task DuplicatePropertyInADeleteTimeFile_PausesAtStartAndDoesNotThrow(string path, string expected)
    {
        var f = new PromptStoreFixture();
        f.Add(path, Duplicate);

        await f.Store.StartAsync(Ct);

        (await f.Write(PromptStoreFixture.Draft())).ToString().ShouldBe(expected);
    }

    [Theory]
    [InlineData(Marker)]
    [InlineData(@"prompts\cleared.json")]
    public async Task DuplicatePropertyInADeleteTimeFile_LeavesDeleteWorking(string path)
    {
        var f = new PromptStoreFixture();
        f.Add(@"prompts\2026-12.jsonl", PromptStoreFixture.Row("old", "2026-12-01") + "\n");
        f.Add(path, Duplicate);

        await f.Store.DeleteAsync(Ct);

        f.Fs.AllFiles.ShouldNotContain(p => p.EndsWith(".jsonl", StringComparison.Ordinal) || p.EndsWith(Marker, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Backfill_ATranscriptThatCannotBeRead_IsSkippedAndTheRestIsStored()
    {
        var f = new PromptStoreFixture();
        var reads = 0;
        var reader = new ChangingReader(
            () =>
            {
                if (++reads == 1)
                {
                    throw new FileNotFoundException("gone");
                }
            },
            "2026-12-01",
            "2026-12-02");

        (await f.Store.BackfillAsync(reader, Ct)).ShouldBe(InsightsWriteResult.Written);

        f.Text(@"prompts\2026-12.jsonl").ShouldContain("p-2026-12-02");
    }

    [Fact]
    public async Task StartGrantAndWrite_WhenTheConsentStartUpDidNotFinish_ChangeNothing()
    {
        var f = new PromptStoreFixture(realSalt: true, startupFinished: false);
        f.Add(Marker, """{"clearedAt":"2026-12-10T00:00:00.000Z","schemaVersion":1}""");
        f.Add(@"prompts\2026-12.jsonl", PromptStoreFixture.Row("old", "2026-12-01") + "\n");
        var before = f.Fs.AllFiles.ToList();

        await f.Store.StartAsync(Ct);
        await f.Store.GrantAsync(Ct);
        var written = await f.Write(PromptStoreFixture.Draft());

        written.ShouldBe(InsightsWriteResult.StartupUnfinished);
        (await f.Store.StartNewSaltAsync(Ct)).ShouldBeFalse();
        f.Fs.AllFiles.ShouldBe(before);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Purge_BoundaryFileInUse_Stays(bool atTheFirstOpen)
    {
        var f = Hooked(out var file);
        f.Add(@"prompts\2025-12.jsonl", PromptStoreFixture.Row("kept", "2025-12-31") + "\n");
        Action<string> inUse = _ => throw new IOException("in use", SharingViolation);
        if (atTheFirstOpen)
        {
            file().BeforeReadAllBytes = inUse;
        }
        else
        {
            file().BeforeReadAllLines = inUse;
        }

        await f.Purge();

        f.Has(@"prompts\2025-12.jsonl").ShouldBeTrue();
    }

    [Fact]
    public async Task Upsert_CrashWhileRowsMoveBetweenMonths_LosesNoRow()
    {
        var f = Hooked(out var file);
        await f.Write(PromptStoreFixture.Draft("a", "2026-10-31"), PromptStoreFixture.Draft("b", "2026-11-30"));
        file().BeforeMove = (_, target) =>
        {
            if (target.EndsWith("2026-12.jsonl", StringComparison.Ordinal))
            {
                throw new IOException("crash");
            }
        };

        await Should.ThrowAsync<IOException>(() => f.Write(PromptStoreFixture.Draft("a", "2026-11-01"), PromptStoreFixture.Draft("b", "2026-12-01")));

        var stored = string.Concat(f.Fs.AllFiles.Where(p => p.EndsWith(".jsonl", StringComparison.Ordinal)).Select(f.Fs.File.ReadAllText));
        stored.ShouldContain("\"promptId\":\"a\"");
        stored.ShouldContain("\"promptId\":\"b\"");
    }

    [Fact]
    public async Task LeftoverSaltTemp_StaysAtAGrant_AndGoesAtStart()
    {
        var f = new PromptStoreFixture(realSalt: true);
        const string Temp = @"insights\insights-salt.json.0123456789abcdef0123456789abcdef.tmp";
        f.Add(Temp, "");

        await f.Store.GrantAsync(Ct);
        f.Has(Temp).ShouldBeTrue();

        await f.Store.StartAsync(Ct);
        f.Has(Temp).ShouldBeFalse();
    }

    private static PromptStoreFixture Hooked(out Func<HookedFile> file)
    {
        HookedFile? hooked = null;
        var f = new PromptStoreFixture(wrap: fs => new HookedFileSystem(fs, hooked = new HookedFile(fs), fs.Directory));
        file = () => hooked!;
        return f;
    }

    private sealed class ChangingReader(Action whileReading, params string[] days) : IPromptHistoryReader
    {
        private readonly StandInReader inner = new(days.Length == 0 ? ["2026-12-01"] : days);

        public IReadOnlyList<PromptSession> ListSessions() => inner.ListSessions();

        public IReadOnlyList<PromptDraft> Read(PromptSession session)
        {
            whileReading();
            return inner.Read(session);
        }
    }
}
