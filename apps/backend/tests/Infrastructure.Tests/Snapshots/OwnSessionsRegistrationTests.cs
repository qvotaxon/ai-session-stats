using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Common;
using SessionInsights.Infrastructure.Consent;
using SessionInsights.Infrastructure.Tests.Consent;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.Consent.OwnSessionsFixture;

namespace SessionInsights.Infrastructure.Tests.Snapshots;

/// <summary>The gate that the container hands to the store is the own-sessions decorator (issue #657).</summary>
public sealed class OwnSessionsRegistrationTests
{
    [Fact]
    public async Task Store_UpsertWhilePaused_RefusedThroughTheRegisteredGate()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Real user-only files on Windows.");
        var root = Path.Combine(Path.GetTempPath(), "si-registration-" + Guid.NewGuid().ToString("N"));
        try
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton(Options.Create(new SessionInsightsOptions { DataRoot = root }));
            services.AddInfrastructure();
            var folders = new FakeOwnFolders();
            services.AddSingleton<IOwnSessionsFolders>(folders);
            await using var provider = services.BuildServiceProvider();
            var shown = Shown();
            (await provider.GetRequiredService<ConsentService>().GiveAsync(ConsentKinds.UsageHistory, shown, CancellationToken.None)).ShouldBe(ConsentChangeResult.Done);
            var store = provider.GetRequiredService<ISnapshotStore>();
            var written = await store.UpsertAsync([], [], [], StoreFixture.Built, CancellationToken.None);
            written.Result.ShouldNotBe(SnapshotStoreResult.NoConsent);
            folders.Reading = Raised(ClaudeOtherOwner());

            var paused = await store.UpsertAsync([], [], [], StoreFixture.Built, CancellationToken.None);

            paused.Result.ShouldBe(SnapshotStoreResult.NoConsent);
            provider.GetRequiredService<IConsentGate>().ShouldBeOfType<OwnSessionsConsentGate>();
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }
}
