using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NSubstitute;
using SessionInsights.Application.Common;
using SessionInsights.Application.Reports;
using SessionInsights.Infrastructure.Sessions;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests;

/// <summary>What the index warmer writes to the log when a refresh fails: never the exception object, which can hold a file path (ADR-0008).</summary>
public sealed class SessionIndexWarmerLoggingTests
{
    private const string Sentinel = "sentinel-user-4f2a";

    // A PeriodicTimer rejects a zero interval, so not the shared test options.
    private static readonly Microsoft.Extensions.Options.IOptions<SessionInsightsOptions> Options =
        Microsoft.Extensions.Options.Options.Create(new SessionInsightsOptions { IndexRefreshInterval = TimeSpan.FromHours(1) });

    private static IHostApplicationLifetime StartedLifetime()
    {
        var lifetime = Substitute.For<IHostApplicationLifetime>();
        lifetime.ApplicationStarted.Returns(new CancellationToken(true));
        return lifetime;
    }

    private static async Task<bool> WaitUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++)
        {
            await Task.Delay(25);
        }

        return condition();
    }

    [Fact]
    public async Task Refresh_Failure_LogsTypeOnly()
    {
        var services = Substitute.For<IServiceProvider>();
        services.GetService(typeof(IReportCoordinator)).Returns(_ => throw new IOException($@"Could not read C:\Users\{Sentinel}\data\file"));
        var logger = new ListLogger<SessionIndexWarmer>();
        var readiness = new ApplicationReadiness();
        using var warmer = new SessionIndexWarmer(services, StartedLifetime(), readiness, Options, logger);

        await warmer.StartAsync(CancellationToken.None);
        (await WaitUntilAsync(() => logger.Entries.Count > 0)).ShouldBeTrue();
        await warmer.StopAsync(CancellationToken.None);

        var entry = logger.Entries[0];
        entry.Level.ShouldBe(LogLevel.Error);
        entry.Exception.ShouldBeNull(); // an exception object would put the file path and user name in the log
        entry.Properties["ExceptionType"].ShouldBe(nameof(IOException));
        logger.AllText().ShouldNotContain(text => text.Contains(Sentinel, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Refresh_Success_LogsNothing()
    {
        var services = Substitute.For<IServiceProvider>();
        services.GetService(typeof(IReportCoordinator)).Returns(Substitute.For<IReportCoordinator>());
        var index = Substitute.For<ISessionIndex>();
        services.GetService(typeof(ISessionIndex)).Returns(index);
        var logger = new ListLogger<SessionIndexWarmer>();
        var readiness = new ApplicationReadiness();
        using var warmer = new SessionIndexWarmer(services, StartedLifetime(), readiness, Options, logger);

        await warmer.StartAsync(CancellationToken.None);
        (await WaitUntilAsync(() => readiness.Status == "ready")).ShouldBeTrue();
        await warmer.StopAsync(CancellationToken.None);

        logger.Entries.ShouldBeEmpty();
    }
}
