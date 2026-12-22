using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Consent;
using SessionInsights.Infrastructure.Sessions;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.TestSupport;

namespace SessionInsights.Infrastructure.Tests.Snapshots;

/// <summary>The composition root hands the Clear flow and the writer the singletons they must share (#552): one store, and one session index.</summary>
public sealed class UsageHistoryRegistrationTests
{
    [Fact]
    public void UsageHistoryProjectKey_Registered_SingletonCreatesNothing()
    {
        var fs = new MockFileSystem();
        var services = new ServiceCollection();
        services.AddSingleton<IFileSystem>(fs);
        services.AddSingleton(Options());
        services.AddLogging();
        services.AddInfrastructure();
        using var provider = services.BuildServiceProvider();

        var action = provider.GetService<IUsageHistoryProjectKey>();

        action.ShouldNotBeNull();
        provider.GetService<IUsageHistoryProjectKey>().ShouldBeSameAs(action, "the action is a singleton");
        action.ShouldBeOfType<UsageHistoryProjectKey>();
        fs.AllFiles.ShouldBeEmpty("resolving the action writes nothing");
    }

    [Fact]
    public void UsageHistoryClear_Registered_ResolvesSingletonStore()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IFileSystem>(new MockFileSystem());
        services.AddSingleton(Options());
        services.AddLogging();
        services.AddInfrastructure();
        using var provider = services.BuildServiceProvider();

        var clear = provider.GetRequiredService<IUsageHistoryClear>();
        provider.GetRequiredService<IUsageHistoryClear>().ShouldBeSameAs(clear, "the Clear flow is a singleton");
        clear.ShouldBeOfType<UsageHistoryClear>();

        // One store behind the Clear flow, the writer and the consent layer: the lock and the in-memory state are not duplicated.
        provider.GetRequiredService<ISnapshotStore>().ShouldBeSameAs(provider.GetRequiredService<ISnapshotStore>());

        // The writer asks the one session index for both the filtered list and the excluded list.
        var index = provider.GetRequiredService<ISessionIndex>();
        provider.GetRequiredService<IExcludedSessionList>().ShouldBeSameAs(index);
        index.ShouldBeOfType<SessionIndex>();
    }

    [Fact]
    public void UsageHistoryExport_Registered_SingletonOnTheOneStore()
    {
        var fs = new MockFileSystem();
        var services = new ServiceCollection();
        services.AddSingleton<IFileSystem>(fs);
        services.AddSingleton(Options());
        services.AddLogging();
        services.AddInfrastructure();
        using var provider = services.BuildServiceProvider();

        var export = provider.GetService<IUsageHistoryExport>();

        export.ShouldNotBeNull("the export is registered");
        provider.GetService<IUsageHistoryExport>().ShouldBeSameAs(export, "the export is a singleton");
        export.ShouldBeOfType<UsageHistoryExport>();
        fs.AllFiles.ShouldBeEmpty("resolving the export writes nothing");
    }
}
