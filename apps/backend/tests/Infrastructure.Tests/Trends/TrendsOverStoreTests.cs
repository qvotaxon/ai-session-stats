using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Application.Trends;
using SessionInsights.Domain.Sessions;
using SessionInsights.Infrastructure.Sessions;
using SessionInsights.Infrastructure.Tests.Consent;
using SessionInsights.Infrastructure.Tests.Snapshots;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.ClaudeTranscriptRows;

namespace SessionInsights.Infrastructure.Tests.Trends;

/// <summary>The trends query over the real consent layer and store (#550): what only the store, the Clear or a reader can prove.</summary>
public sealed class TrendsOverStoreTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<TrendsDto> TrendsAsync(ConsentFixture f, TimeProvider? clock = null, params Session[] sessions)
    {
        var index = Substitute.For<ISessionIndex>();
        index.GetAllAsync(Arg.Any<CancellationToken>()).Returns(_ => new ValueTask<IReadOnlyList<Session>>(sessions));
        var handler = new GetTrendsQueryHandler(f.Snapshots, f.Service, Substitute.For<IHeldSessionCount>(), index, clock ?? f.Clock);
        return await handler.Handle(new GetTrendsQuery(), Ct);
    }

    private static int? SessionCount(TrendsDto trends) => trends.Sources.Single().Weeks.Sum(w => w.Sessions);

    [Fact]
    public async Task Trends_JournalPresent_SeriesFromOverlay()
    {
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();
        await f.UpsertAsync(await f.SliceAsync("s1"));
        var second = await f.SliceAsync("s2");
        f.Rows.Hooked!.BeforeMove = (_, destination) =>
        {
            if (destination.EndsWith(".jsonl", StringComparison.Ordinal))
            {
                throw new IOException("The process was killed before a month file was written.");
            }
        };
        await Should.ThrowAsync<IOException>(() => f.UpsertAsync(second));
        f.Fs.File.Exists(f.Rows.JournalPath).ShouldBeTrue("the killed write left its journal");

        var trends = await TrendsAsync(f);

        SessionCount(trends).ShouldBe(2);
    }

    [Fact]
    public async Task Trends_ClearFailedHalfway_NoSeriesUntilRetryWorks()
    {
        var f = new ConsentFixture();
        await f.GiveHistoryAsync();
        await f.UpsertAsync(await f.SliceAsync());
        f.Rows.Hooked!.BeforeDelete = path =>
        {
            if (path.EndsWith("2026-12.jsonl", StringComparison.Ordinal))
            {
                throw new IOException("Another program holds the file.");
            }
        };
        (await f.NewClear().ClearAsync(Ct)).ShouldBe(ClearResult.Failed);

        var pending = await TrendsAsync(f);
        f.Rows.Hooked.BeforeDelete = null;
        (await f.NewClear().ClearAsync(Ct)).ShouldBe(ClearResult.Done);
        var cleared = await TrendsAsync(f);

        pending.ClearPending.ShouldBeTrue();
        pending.Sources.ShouldBeEmpty();
        cleared.ClearPending.ShouldBeFalse();
        cleared.Sources.ShouldBeEmpty();
    }

    [Fact]
    public async Task Trends_ProjectOfASessionOnDisk_IsNamedAcrossReaderWriterAndStore()
    {
        var scenario = new WriterScenario();
        await scenario.GiveHistoryAsync();
        scenario.Main(
            TimeSpan.FromHours(1),
            """{"type":"user","timestamp":"2026-12-16T10:00:00.000Z","cwd":"C:/work/app","origin":{"kind":"human"},"message":{"role":"user","content":"hello"}}""",
            Asst(D(16, 10, 1, 12), "m1"));
        await scenario.PassOnlyAsync();
        var reader = new ClaudeSessionReader(
            scenario.Fx.Fs, TestSupport.Options(), NullLogger<ClaudeSessionReader>.Instance, scenario.Zone, new ContributionIdBuilder());
        var session = reader.Parse(new SessionFileGroup(scenario.Id, "", [scenario.MainPath]), scenario.Clock.GetUtcNow());

        var trends = await TrendsAsync(scenario.Fx, scenario.Clock, session.ShouldNotBeNull());

        trends.Projects.Single().Name.ShouldBe("app");
        trends.SessionsWithoutProjectName.ShouldBeEmpty();
    }
}
