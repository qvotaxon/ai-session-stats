using System;
using System.Collections.Generic;
using System.IO.Abstractions.TestingHelpers;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;
using SessionInsights.Infrastructure.Insights;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Insights;

public sealed class InsightsLocksTests
{
    private readonly MockFileSystem fs = new(new Dictionary<string, MockFileData>(), @"C:\work");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AllAsync_OutcomesLockHeld_HoldsPromptsAndWaitsBeforeRatings()
    {
        var locks = Locks();
        var release = new TaskCompletionSource<bool>();
        var holder = locks.Outcomes.RunAsync(() => release.Task, Ct);

        var all = locks.AllAsync(() => true, Ct);
        var prompts = locks.Prompts.RunAsync(() => true, Ct);
        var ratings = locks.Ratings.RunAsync(() => true, Ct);

        all.IsCompleted.ShouldBeFalse();
        prompts.IsCompleted.ShouldBeFalse();
        ratings.IsCompleted.ShouldBeTrue();
        release.SetResult(true);
        await Task.WhenAll(holder, all, prompts);
    }

    [Fact]
    public async Task AllAsync_RatingsLockHeld_HoldsPromptsAndOutcomes()
    {
        var locks = Locks();
        var release = new TaskCompletionSource<bool>();
        var holder = locks.Ratings.RunAsync(() => release.Task, Ct);

        var all = locks.AllAsync(() => true, Ct);
        var prompts = locks.Prompts.RunAsync(() => true, Ct);
        var outcomes = locks.Outcomes.RunAsync(() => true, Ct);

        all.IsCompleted.ShouldBeFalse();
        prompts.IsCompleted.ShouldBeFalse();
        outcomes.IsCompleted.ShouldBeFalse();
        release.SetResult(true);
        await Task.WhenAll(holder, all, prompts, outcomes);
    }

    [Fact]
    public async Task AllAsync_ALaterLockFails_ReleasesTheEarlierOnes()
    {
        var locks = Locks();
        var release = new TaskCompletionSource<bool>();
        var holder = locks.Ratings.RunAsync(() => release.Task, Ct);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var all = locks.AllAsync(() => true, stop.Token);

        await stop.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => all);
        (await locks.Prompts.RunAsync(() => true, Ct)).ShouldBeTrue();
        (await locks.Outcomes.RunAsync(() => true, Ct)).ShouldBeTrue();
        release.SetResult(true);
        await holder;
    }

    private InsightsLocks Locks() => new(
        fs, Options.Create(new SessionInsightsOptions { DataRoot = @"D:\data" }), NullLogger<InsightsLocks>.Instance);
}
