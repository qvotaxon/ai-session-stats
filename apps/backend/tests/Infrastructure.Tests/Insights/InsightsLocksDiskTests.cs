using System;
using System.IO;
using System.IO.Abstractions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;
using SessionInsights.Infrastructure.Insights;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Insights;

/// <summary>On a real disk, because the mock file system does not enforce file sharing.</summary>
public sealed class InsightsLocksDiskTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("si-locks-").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AllAsync_AnotherHolderOfTheOutcomesLockFile_WaitsForIt()
    {
        var locks = new InsightsLocks(
            new FileSystem(), Options.Create(new SessionInsightsOptions { DataRoot = root }), NullLogger<InsightsLocks>.Instance);
        Task<bool> all;
        using (new FileStream(Path.Combine(root, "outcomes.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            all = locks.AllAsync(() => true, Ct);

            all.IsCompleted.ShouldBeFalse();
        }

        (await all).ShouldBeTrue();
    }

    public void Dispose() => Directory.Delete(root, recursive: true);
}
