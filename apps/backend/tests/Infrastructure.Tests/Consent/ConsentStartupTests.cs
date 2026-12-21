using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Consent;
using SessionInsights.Infrastructure.Tests.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Consent;

/// <summary>
/// The start-up of the consent layer records whether it ran to the end (#551, D14, ADR-0008 "Durable writes, pauses and the start
/// order"). A start-up that failed returns normally, so the host goes on to the next hosted service; only this state keeps the usage
/// history writer out until the next start.
/// </summary>
public sealed class ConsentStartupTests
{
    private static ConsentStartup Create(IConsentService consent, ConsentStartupState state) =>
        new(consent, state, new ListLogger<ConsentStartup>());

    [Fact]
    public async Task ConsentStartup_Succeeded_StateFinished()
    {
        var state = new ConsentStartupState();
        var consent = Substitute.For<IConsentService>();

        await Create(consent, state).StartAsync(CancellationToken.None);

        await consent.Received(1).StartAsync(Arg.Any<CancellationToken>());
        state.Finished.ShouldBeTrue();
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    public async Task ConsentStartup_Failed_StateNotFinished(Type failure)
    {
        var state = new ConsentStartupState();
        var consent = Substitute.For<IConsentService>();
        consent.StartAsync(Arg.Any<CancellationToken>()).Returns<Task>(_ => throw (Exception)Activator.CreateInstance(failure, "disk says no")!);

        // The failure is logged and the host goes on: StartAsync returns normally.
        await Create(consent, state).StartAsync(CancellationToken.None);

        state.Finished.ShouldBeFalse();
    }

    [Fact]
    public async Task ConsentStartup_FailedWithOtherException_StateNotFinishedAndExceptionStillThrown()
    {
        var state = new ConsentStartupState();
        var consent = Substitute.For<IConsentService>();
        consent.StartAsync(Arg.Any<CancellationToken>()).Returns<Task>(_ => throw new InvalidOperationException("bug"));

        await Should.ThrowAsync<InvalidOperationException>(() => Create(consent, state).StartAsync(CancellationToken.None));

        state.Finished.ShouldBeFalse();
    }

    [Fact]
    public async Task Writer_ConsentStartupFailed_RunsNoPassUntilNextStart()
    {
        var h = new PassHarness(startupFinished: false);
        await h.GiveHistoryAsync();
        h.AddClaude("s1");
        var consent = Substitute.For<IConsentService>();
        consent.StartAsync(Arg.Any<CancellationToken>()).Returns<Task>(_ => throw new IOException("disk says no"));

        await Create(consent, h.Startup).StartAsync(CancellationToken.None);
        await h.RunAsync();

        h.Claude.DiscoverCalls.ShouldBe(0);
        h.Store.Upserts.ShouldBeEmpty();
    }

    [Fact]
    public async Task Writer_ConsentStartupSucceeded_RunsThePass()
    {
        var h = new PassHarness(startupFinished: false);
        await h.GiveHistoryAsync();
        h.AddClaude("s1");

        await Create(Substitute.For<IConsentService>(), h.Startup).StartAsync(CancellationToken.None);
        await h.RunAsync();

        h.Claude.DiscoverCalls.ShouldBe(1);
        h.Store.Upserts.Count.ShouldBe(1);
    }
}
