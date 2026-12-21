using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using SessionInsights.Application.Common;
using SessionInsights.Infrastructure.Consent;
using SessionInsights.Infrastructure.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Snapshots;

/// <summary>The hosted loop around the pass (#551): its schedule, its wait for readiness, its failure handling and its place in the start order.</summary>
public sealed class UsageHistoryWriterTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(0, 60)]
    [InlineData(1, 59)]
    [InlineData(45, 15)]
    [InlineData(59, 1)]
    [InlineData(60, 0)]
    [InlineData(300, 0)]
    [InlineData(-10800, 60)]
    public void WriterSchedule_NextPassNoSoonerThanOneMinuteAfterStart(int secondsTaken, int expectedWaitSeconds)
    {
        var wait = WriterSchedule.DelayAfterPass(Start, Start.AddSeconds(secondsTaken));

        wait.ShouldBe(TimeSpan.FromSeconds(expectedWaitSeconds));
    }

    [Fact]
    public async Task Writer_NotReady_RunsNoPass_ThenOnePassWhenReady()
    {
        var h = new PassHarness();
        await h.GiveHistoryAsync();
        h.AddClaude("s1");
        var readiness = new ApplicationReadiness();
        var writer = new UsageHistoryWriter(h.Pass, readiness, TimeProvider.System, new ListLogger<UsageHistoryWriter>());

        await writer.StartAsync(CancellationToken.None);
        try
        {
            // Only a false pass can come from a wait that is too short; a pass before readiness would be seen.
            await Task.Delay(200, TestContext.Current.CancellationToken);
            writer.FirstPassEnded.IsCompleted.ShouldBeFalse();
            h.Claude.DiscoverCalls.ShouldBe(0);

            readiness.MarkReady();
            await writer.FirstPassEnded.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

            h.Claude.DiscoverCalls.ShouldBe(1);
            writer.PassesEnded.ShouldBe(1);
        }
        finally
        {
            await writer.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task Writer_PassThrows_LogsTypeOnlyAndKeepsRunning()
    {
        var h = new PassHarness();
        await h.GiveHistoryAsync();
        h.Index.GetAllAsync(Arg.Any<CancellationToken>()).Throws(new InvalidOperationException("C:/secret/client-project"));
        var readiness = new ApplicationReadiness();
        readiness.MarkReady();
        var logger = new ListLogger<UsageHistoryWriter>();
        var writer = new UsageHistoryWriter(h.Pass, readiness, TimeProvider.System, logger);

        await writer.StartAsync(CancellationToken.None);
        try
        {
            await writer.FirstPassEnded.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        }
        finally
        {
            await writer.StopAsync(CancellationToken.None);
        }

        logger.AllText().ShouldContain(t => t.Contains(nameof(InvalidOperationException), StringComparison.Ordinal));
        logger.AllText().ShouldAllBe(t => !t.Contains("secret", StringComparison.Ordinal));
        logger.Entries.ShouldAllBe(e => e.Exception == null);
    }

    [Fact]
    public async Task Writer_StoppedBeforeReady_StopsWithoutAPass()
    {
        var h = new PassHarness();
        var writer = new UsageHistoryWriter(h.Pass, new ApplicationReadiness(), TimeProvider.System, new ListLogger<UsageHistoryWriter>());

        await writer.StartAsync(CancellationToken.None);
        await writer.StopAsync(CancellationToken.None);

        writer.PassesEnded.ShouldBe(0);
    }

    [Fact]
    public void Writer_RegisteredAfterConsentStartup()
    {
        var services = new ServiceCollection().AddInfrastructure();

        var hosted = services
            .Where(d => d.ServiceType == typeof(IHostedService))
            .Select(d => d.ImplementationType ?? d.ImplementationFactory?.Method.ReturnType)
            .ToList();

        var consent = hosted.IndexOf(typeof(ConsentStartup));
        var writer = hosted.IndexOf(typeof(UsageHistoryWriter));
        consent.ShouldBe(0, "the start-up invariant of the consent layer starts before every other hosted service");
        writer.ShouldBeGreaterThan(consent);
    }
}
