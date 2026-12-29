using System.Collections.Generic;
using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SessionInsights.Application.Common;
using SessionInsights.Application.Insights;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Insights;
using SessionInsights.Infrastructure.Tests.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Insights;

/// <summary>The registration and the start and grant calls of the insights store, and its no-network proof (finding F20).</summary>
public sealed class InsightsWiringTests
{
    private const string SaltPath = @"insights\insights-salt.json";
    private const string Marker = "prompts.delete-pending";

    private static readonly CancellationToken Ct = CancellationToken.None;

    [Fact]
    public async Task Start_FinishesAnInterruptedDelete()
    {
        var f = new PromptStoreFixture();
        f.Gate.Given.Clear();
        f.Add(Marker, """{"clearedAt":"2026-12-10T00:00:00.000Z","schemaVersion":1}""");
        f.Add(@"prompts\2026-12.jsonl", PromptStoreFixture.Row("old", "2026-12-01") + "\n");

        await Startup(f).StartAsync(Ct);

        f.Has(Marker).ShouldBeFalse();
        f.Has(@"prompts\2026-12.jsonl").ShouldBeFalse();
    }

    [Theory]
    [InlineData(InsightsConsentKinds.PromptRecords, ConsentAction.Give, true)]
    [InlineData(InsightsConsentKinds.PromptRecords, ConsentAction.Withdraw, false)]
    [InlineData(InsightsConsentKinds.EffortRatings, ConsentAction.Give, false)]
    public async Task Grant_CreatesTheSaltForItsOwnKindOnly(string kind, ConsentAction action, bool created)
    {
        var f = new PromptStoreFixture(realSalt: true);
        f.Gate.Given.Clear();
        var startup = Startup(f);
        await startup.StartAsync(Ct);
        f.Gate.Given.Add(InsightsConsentKinds.PromptRecords);

        f.Answers.Publish(kind, action);
        await startup.StopAsync(Ct);

        f.Has(SaltPath).ShouldBe(created);
    }

    [Fact]
    public async Task StartGrantAndNewSalt_WithoutConsent_CreateNothing()
    {
        var f = new PromptStoreFixture(realSalt: true);
        f.Gate.Given.Clear();

        await f.Store.StartAsync(Ct);
        await f.Store.GrantAsync(Ct);
        (await f.Store.StartNewSaltAsync(Ct)).ShouldBeFalse();
        await f.Store.DeleteAsync(Ct);

        f.Fs.AllFiles.ShouldBeEmpty();
        f.Fs.Directory.Exists(PromptStoreFixture.Root).ShouldBeFalse();
    }

    [Fact]
    public async Task Write_WhenNoGrantWasNotified_CreatesTheSaltFirst()
    {
        var f = new PromptStoreFixture(realSalt: true);

        (await f.Write(PromptStoreFixture.Draft())).ShouldBe(InsightsWriteResult.Written);

        f.Has(SaltPath).ShouldBeTrue();
    }

    [Fact]
    public void AddInfrastructure_ResolvesTheStoreAndItsStart()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddOptions<SessionInsightsOptions>().Configure(o => o.DataRoot = PromptStoreFixture.Root);
        services.AddSingleton<IFileSystem>(new MockFileSystem(new Dictionary<string, MockFileData>(), @"C:\work"));
        services.AddInfrastructure();
        using var provider = services.BuildServiceProvider();

        provider.GetRequiredService<IPromptRecordStore>().ShouldBeOfType<PromptRecordStore>();
        provider.GetRequiredService<IInsightsFolderConfirmation>().IsConfirmed(InsightsConsentKinds.PromptRecords).ShouldBeFalse();
        services.ShouldContain(d => d.ServiceType == typeof(IHostedService) && d.ImplementationType == typeof(InsightsStartup));
    }

    [Fact]
    public void InsightsNamespaces_ReferenceNoNetworkOrProcessMember()
    {
        var types = NoNetworkScan.TypesIn(typeof(IPromptRecordStore).Assembly, ["SessionInsights.Application.Insights"])
            .Concat(NoNetworkScan.TypesIn(typeof(PromptRecordStore).Assembly, ["SessionInsights.Infrastructure.Insights"]))
            .ToList();
        types.ShouldContain(typeof(PromptRecordStore), "the scan must cover the store itself");

        types.SelectMany(t => NoNetworkScan.ReferencedTypes(t).Where(NoNetworkScan.IsNetworkOrProcess).Select(r => t.FullName + " -> " + r.FullName))
            .ShouldBeEmpty();
    }

    private static InsightsStartup Startup(PromptStoreFixture f) =>
        new(f.Store, f.Answers, new ListLogger<InsightsStartup>());
}
