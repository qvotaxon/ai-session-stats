using System;
using System.Linq;
using SessionInsights.Application.Snapshots;
using SessionInsights.Application.UsageHistory;
using SessionInsights.Infrastructure.Consent;
using SessionInsights.Infrastructure.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Snapshots;

/// <summary>
/// Proofs (b) and (c) of the "no network" criterion of #551. Both read the metadata and IL of the types with BCL reflection only.
/// Limit: they do not follow a call into another namespace (for example into a session reader), so they prove what these types
/// name themselves, and proof (a) in the composed host covers what actually runs. There is no "Consents" namespace: the consent
/// types live in <c>Application.Snapshots</c> and <c>Infrastructure.Consent</c>.
/// </summary>
public sealed class NoNetworkTests
{
    private static readonly string[] Namespaces =
        [NoNetworkScan.SnapshotsApplication, NoNetworkScan.SnapshotsInfrastructure, NoNetworkScan.ConsentInfrastructure, NoNetworkScan.UsageHistoryApplication];

    private static readonly System.Reflection.Assembly Application = typeof(IConsentGate).Assembly;
    private static readonly System.Reflection.Assembly Infrastructure = typeof(UsageHistoryPass).Assembly;

    [Fact]
    public void SnapshotsAndConsent_ReferenceNoNetworkOrProcessMember()
    {
        var types = NoNetworkScan.TypesIn(Application, Namespaces).Concat(NoNetworkScan.TypesIn(Infrastructure, Namespaces)).ToList();
        types.ShouldContain(typeof(UsageHistoryPass), "the scan must cover the writer itself");
        types.ShouldContain(typeof(UsageHistoryExport), "the scan must cover the export itself");
        types.ShouldContain(typeof(UsageHistoryRules), "the scan must cover the rules of the usage history answer");
        types.Count.ShouldBeGreaterThan(20);

        var hits = types
            .SelectMany(t => NoNetworkScan.ReferencedTypes(t).Where(NoNetworkScan.IsNetworkOrProcess).Select(r => t.FullName + " -> " + r.FullName))
            .Distinct()
            .ToList();

        hits.ShouldBeEmpty();
    }

    [Fact]
    public void ProcessRunnerUsers_ReferenceNoSnapshotsOrConsentType()
    {
        NoNetworkScan.ProcessRunnerUsersTouchingSnapshots(NoNetworkScan.AllTypes(Application).Concat(NoNetworkScan.AllTypes(Infrastructure))).ShouldBeEmpty();
    }

    [Fact]
    public void Scan_FindsAKnownNetworkAndProcessReference()
    {
        // The scan must be able to fail: the update check names an HTTP client factory, and the report coordinator names the process runner.
        NoNetworkScan.ReferencedTypes(typeof(SessionInsights.Infrastructure.Updates.AppUpdates)).Any(NoNetworkScan.IsNetworkOrProcess).ShouldBeTrue();
        NoNetworkScan.ReferencedTypes(typeof(SessionInsights.Infrastructure.Reports.ReportCoordinator)).Any(NoNetworkScan.IsProcessRunner).ShouldBeTrue();
    }
}
