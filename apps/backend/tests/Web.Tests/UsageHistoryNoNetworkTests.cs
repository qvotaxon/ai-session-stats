using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Web.Tests;

/// <summary>Counts every request that reaches the primary handler of any client the factory builds, and answers none of them.</summary>
public sealed class RequestCountingHandler : HttpMessageHandler
{
    private int requests;

    public int Requests => Volatile.Read(ref requests);

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref requests);
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
    }
}

/// <summary>An install layout that says the app is not installed, so the update check of the host returns at once and sends nothing.</summary>
internal sealed class NotInstalledLayout : IInstallLayout
{
    public bool IsInstalled => false;

    public string AppPath => Path.Combine(Path.GetTempPath(), "si-not-installed", "app");

    public string ToolsPath => Path.Combine(Path.GetTempPath(), "si-not-installed", "tools");
}

public sealed class CountingHostFactory : IsolatedHostFactory
{
    public RequestCountingHandler Handler { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureServices(services =>
        {
            // Every client the factory builds ends in the counting handler, whatever its name.
            services.ConfigureHttpClientDefaults(b => b.ConfigurePrimaryHttpMessageHandler(() => Handler));

            // The update check is a factory-registered hosted service, which cannot be removed by type: a stub layout switches it off.
            services.RemoveAll<IInstallLayout>();
            services.AddSingleton<IInstallLayout, NotInstalledLayout>();
        });
    }
}

/// <summary>
/// Proof (a) of the "no network" criterion of #551: while the usage history writer writes, no HTTP request leaves the composed host.
/// Only the composed host proves it, because the client factory defaults exist only there.
/// </summary>
[Collection("IsolatedHost")]
public sealed class UsageHistoryNoNetworkTests(CountingHostFactory factory) : IClassFixture<CountingHostFactory>
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task Writer_DuringWrite_NoHttpRequest()
    {
        var ct = TestContext.Current.CancellationToken;
        var project = Path.Combine(factory.Root, "claude", "proj");
        Directory.CreateDirectory(project);
        var transcript = Path.Combine(project, Guid.NewGuid().ToString("D") + ".jsonl");
        await File.WriteAllTextAsync(
            transcript,
            """{"type":"user","timestamp":"2026-12-20T10:00:00.000Z","cwd":"C:/work/app","origin":{"kind":"human"},"message":{"role":"user","content":"hello"}}""" + "\n"
            + """{"type":"assistant","timestamp":"2026-12-20T10:00:05.000Z","message":{"id":"msg_1","model":"claude-x","usage":{"input_tokens":5,"output_tokens":10,"cache_read_input_tokens":0},"content":[]}}""" + "\n",
            ct);
        File.SetLastWriteTimeUtc(transcript, DateTime.UtcNow.AddHours(-1));

        using var client = factory.CreateClient();
        var writer = factory.Services.GetServices<IHostedService>().OfType<UsageHistoryWriter>().Single();

        // The writer's own first pass ends first (no consent yet), so the pass below is the only one that runs while the file is written.
        await writer.FirstPassEnded.WaitAsync(Limit, ct);
        var shown = new ConsentShown(
            ConsentCatalogue.Default.CurrentVersion(ConsentKinds.UsageHistory),
            ConsentCatalogue.Default.CurrentRevision(ConsentKinds.UsageHistory),
            ConsentTextVariant.DefaultFolder,
            ConsentTextForm.Normal,
            ConsentSurface.Prompt);
        var given = await factory.Services.GetRequiredService<IConsentService>().GiveAsync(ConsentKinds.UsageHistory, shown, ct);
        given.ShouldBe(ConsentChangeResult.Done);

        await factory.Services.GetRequiredService<UsageHistoryPass>().RunAsync(ct);

        Directory.GetFiles(Path.Combine(factory.DataRoot, SnapshotFiles.FolderName), "*.jsonl").ShouldNotBeEmpty("the pass should have written a month file");
        factory.Handler.Requests.ShouldBe(0);
    }

    [Fact]
    public void ProcessRunnerUsers_InWebApplicationAndInfrastructure_ReferenceNoSnapshotsOrConsentType()
    {
        // Proof (c) over the three assemblies. The Infrastructure.Tests copy cannot see the Web assembly, so the same scan runs here.
        var types = new[] { typeof(Program), typeof(IConsentGate), typeof(UsageHistoryPass) }
            .Select(t => t.Assembly).Distinct()
            .SelectMany(Infrastructure.Tests.NoNetworkScan.AllTypes);

        Infrastructure.Tests.NoNetworkScan.ProcessRunnerUsersTouchingSnapshots(types).ShouldBeEmpty();
    }
}
