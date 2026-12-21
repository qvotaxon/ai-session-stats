using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using SessionInsights.Infrastructure.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Web.Tests;

public sealed class UsageHistoryHostFactory : IsolatedHostFactory;

/// <summary>
/// The usage history writer inside the composed host (#551). Only the composed host proves that the registration resolves, that the
/// writer starts after the start-up of the consent layer, and that nothing is written while no consent was given.
/// </summary>
[Collection("IsolatedHost")]
public sealed class UsageHistoryHostTests(UsageHistoryHostFactory factory) : IClassFixture<UsageHistoryHostFactory>
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task Host_NoConsent_CreatesNoSnapshotsFolder()
    {
        // A transcript is there to be found: only the missing consent keeps it out.
        var project = Path.Combine(factory.Root, "claude", "proj");
        Directory.CreateDirectory(project);
        await File.WriteAllTextAsync(
            Path.Combine(project, Guid.NewGuid().ToString("D") + ".jsonl"),
            """{"type":"user","timestamp":"2026-12-20T10:00:00.000Z","cwd":"C:/work/app","origin":{"kind":"human"},"message":{"role":"user","content":"hello"}}""" + "\n",
            TestContext.Current.CancellationToken);

        using var client = factory.CreateClient();
        var writer = factory.Services.GetServices<IHostedService>().OfType<UsageHistoryWriter>().Single();

        // The first pass ends only after the application is ready, so the folder check below looks after a pass, not before one.
        await writer.FirstPassEnded.WaitAsync(Limit, TestContext.Current.CancellationToken);

        Directory.Exists(Path.Combine(factory.DataRoot, SnapshotFiles.FolderName)).ShouldBeFalse();
    }

    [Fact]
    public void Host_HostedServicesStartOneAfterAnother()
    {
        // Assumption A1 of #551: the writer starts only after the start-up of the consent layer has finished. That holds while the host
        // starts hosted services in registration order, which is the default and which nothing in the app changes.
        factory.Services.GetRequiredService<IOptions<HostOptions>>().Value.ServicesStartConcurrently.ShouldBeFalse();
    }
}
