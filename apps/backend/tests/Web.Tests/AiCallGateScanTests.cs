using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using SessionInsights.Application.AiCalls;
using SessionInsights.Application.Common;
using SessionInsights.Application.Sessions;
using SessionInsights.Application.Snapshots;
using SessionInsights.Domain.Sessions;
using SessionInsights.Infrastructure.Reports;
using SessionInsights.Infrastructure.Sessions;
using SessionInsights.Infrastructure.Snapshots;
using Shouldly;
using Xunit;
using Scan = SessionInsights.Infrastructure.Tests.NoNetworkScan;

namespace SessionInsights.Web.Tests;

/// <summary>
/// Nothing reaches an AI model past the gate (issue #873). Proofs over the metadata and IL of the five assemblies of the server; they
/// live here because only this project sees all five. Limit: they prove what the backend names and calls, not the arguments it builds
/// at run time, and they do not see reflection, native calls or the separate programs outside the backend. Every widening of a list below is a new
/// way to start something, so look at it as one.
/// </summary>
public sealed class AiCallGateScanTests
{
    private const string Infrastructure = "SessionInsights.Infrastructure.";

    private static readonly Type[] ProductTypes = new[]
        {
            typeof(Session).Assembly,
            typeof(IConsentGate).Assembly,
            typeof(UsageHistoryPass).Assembly,
            typeof(SessionInsights.ServiceDefaults.Extensions).Assembly,
            typeof(Program).Assembly,
        }
        .SelectMany(Scan.AllTypes)
        .ToArray();

    [Fact]
    public void ProcessStarts_AreNamedOnlyByTheGateTheRunnerAndTheNonAiUsers()
    {
        NamersOf(ProductTypes, Scan.IsProcessStart).ShouldBe(
        [
            Infrastructure + "AiCalls.AiCallGate",
            Infrastructure + "DependencyInjection",
            Infrastructure + "Reports.ProcessRunner",
            Infrastructure + "Sessions.HarnessInventory",
            Infrastructure + "Sessions.HarnessUpdates",
            Infrastructure + "Terminals.ClaudeDesktopLauncher",
            Infrastructure + "Terminals.TerminalLauncher",
            Infrastructure + "Updates.AppUpdateStarter",
        ]);
    }

    [Fact]
    public void SystemProcess_IsNamedOnlyByTheRunnerAndTheTerminalLauncher()
    {
        NamersOf(ProductTypes, IsSystemProcess).ShouldBe(
        [
            Infrastructure + "Reports.ProcessRunner",
            Infrastructure + "Terminals.TerminalLauncher",
        ]);
    }

    [Fact]
    public void TerminalLaunch_IsCalledOnlyByContinueSession()
    {
        CallersOf(ProductTypes, IsTerminalLaunch).ShouldBe(["SessionInsights.Application.Terminals.ContinueSessionCommandHandler"]);
    }

    [Fact]
    public void Network_IsNamedOnlyByTheUpdateCheck()
    {
        NamersOf(ProductTypes, t => InNamespace(t, "System.Net.Http")).ShouldBe(
        [
            Infrastructure + "DependencyInjection",
            Infrastructure + "Updates.AppUpdates",
        ]);
        NamersOf(ProductTypes, t => InNamespace(t, "System.Net.Sockets") || InNamespace(t, "System.Net.WebSockets")).ShouldBeEmpty();
        NamersOf(ProductTypes, IsOlderWebClient).ShouldBeEmpty();
        IsOlderWebClient(typeof(System.Net.HttpWebRequest)).ShouldBeTrue();
    }

    [Theory]
    [InlineData("StartReportCommand", ".ctor", "SessionInsights.Web.Controllers.SessionsController")]
    [InlineData("AnalyzeSkillsQuery", ".ctor", "SessionInsights.Web.Controllers.EvolveController")]
    [InlineData("IReportCoordinator", "StartAsync", "SessionInsights.Application.Reports.StartReportCommandHandler")]
    [InlineData("ISkillAnalyzer", "AnalyzeAsync", "SessionInsights.Application.Sessions.EvolveQueryHandler")]
    public void AnAiRun_IsStartedOnlyByTheUsersRequest(string declaringType, string method, string onlyCaller)
    {
        // A record also calls its own constructor to copy itself; that is not a new request.
        CallersOf(ProductTypes, m => IsRunStart(m, declaringType, method))
            .Where(caller => !caller.EndsWith("." + declaringType, StringComparison.Ordinal))
            .ShouldBe([onlyCaller]);
    }

    [Theory]
    [InlineData("IReportCoordinator", "StartAsync")]
    [InlineData("ISkillAnalyzer", "AnalyzeAsync")]
    public void Scan_FindsARunStartedOnTheConcreteType(string contract, string method)
    {
        CallersOf(WithNested(typeof(StartsARunOnTheConcreteTypes)), m => IsRunStart(m, contract, method))
            .ShouldBe([typeof(StartsARunOnTheConcreteTypes).FullName!]);
    }

    [Fact]
    public void Gate_IsNamedOnlyByTheTwoAiCallers()
    {
        NamersOf(ProductTypes, t => t == typeof(IAiCallGate)).ShouldBe(
        [
            Infrastructure + "AiCalls.AiCallGate",
            Infrastructure + "DependencyInjection",
            Infrastructure + "Reports.ReportCoordinator",
            Infrastructure + "Sessions.SkillAnalyzer",
        ]);
    }

    [Fact]
    public void Gate_IsCalledOnlyWithTheCallersOwnPurpose()
    {
        GateCalls(ProductTypes).ShouldBe(
        [
            (Infrastructure + "Reports.ReportCoordinator", nameof(SessionReportPurpose)),
            (Infrastructure + "Sessions.SkillAnalyzer", nameof(SkillAnalysisPurpose)),
        ]);
    }

    [Theory]
    [InlineData(typeof(SessionReportPurpose), "Reports.ReportCoordinator")]
    [InlineData(typeof(SkillAnalysisPurpose), "Sessions.SkillAnalyzer")]
    public void Purpose_IsNamedOnlyByItsCallerAndTheList(Type purpose, string caller)
    {
        NamersOf(ProductTypes, t => t == purpose).ShouldBe(["SessionInsights.Application.AiCalls.AiCallPurposes", Infrastructure + caller]);
    }

    // Registered before its caller exists: #259 replaces this with a row of the theory above.
    [Fact]
    public void ClassificationPurpose_IsNamedOnlyByTheList()
    {
        NamersOf(ProductTypes, t => t == typeof(SessionClassificationPurpose)).ShouldBe(["SessionInsights.Application.AiCalls.AiCallPurposes"]);
    }

    [Fact]
    public void Gate_NamesNoConsentType()
    {
        string[] consentNamespaces = [Scan.SnapshotsApplication, Scan.SnapshotsInfrastructure, Scan.ConsentInfrastructure, Scan.UsageHistoryApplication];

        NamersOf(ProductTypes, t => consentNamespaces.Contains(t.Namespace))
            .ShouldNotContain(Infrastructure + "AiCalls.AiCallGate");
    }

    [Fact]
    public void Scan_FindsAForeignPurpose_AlsoFromAnAsyncMethodAndATypeParameter()
    {
        GateCalls(WithNested(typeof(UsesAForeignPurpose))).ShouldBe([(typeof(UsesAForeignPurpose).FullName!, nameof(SessionReportPurpose))]);
        GateCalls(WithNested(typeof(PassesItsOwnTypeParameter))).ShouldBe([(typeof(PassesItsOwnTypeParameter).FullName!, "TPurpose")]);
    }

    [Fact]
    public void Scan_FindsANewRunnerAndALaunch_InControlTypes()
    {
        NamersOf(WithNested(typeof(StartsItsOwnRunner)), Scan.IsProcessStart).ShouldBe([typeof(StartsItsOwnRunner).FullName!]);
        CallersOf(WithNested(typeof(LaunchesATerminal)), IsTerminalLaunch).ShouldBe([typeof(LaunchesATerminal).FullName!]);
    }

    private static bool InNamespace(Type type, string ns) =>
        type.Namespace is { } actual && (actual == ns || actual.StartsWith(ns + ".", StringComparison.Ordinal));

    // System.Net.WebClient, System.Net.WebRequest and its kinds (HttpWebRequest, FtpWebRequest, FileWebRequest).
    private static bool IsOlderWebClient(Type type) =>
        type.Namespace == "System.Net"
        && (type.Name == "WebClient" || type.Name.EndsWith("WebRequest", StringComparison.Ordinal));

    private static bool IsSystemProcess(Type type) =>
        type.FullName is { } name && name.StartsWith("System.Diagnostics.Process", StringComparison.Ordinal);

    private static bool IsTerminalLaunch(MethodBase method) =>
        method.Name == "Launch" && method.DeclaringType?.Name is "ITerminalLauncher" or "TerminalLauncher";

    // By the interface or by the concrete class of the same name without its "I".
    private static bool IsRunStart(MethodBase called, string declaringType, string method) =>
        called.Name == method && called.DeclaringType?.Name is { } name && (name == declaringType || "I" + name == declaringType);

    // The type argument of every call to the gate, under the type that wrote the call.
    private static (string Caller, string Purpose)[] GateCalls(IEnumerable<Type> types) =>
        types
            .SelectMany(t => Scan.CalledMethods(t)
                .Where(m => m.IsGenericMethod && m.DeclaringType?.Name is nameof(IAiCallGate) or "AiCallGate")
                .Select(m => (Caller: Scan.Outermost(t).FullName!, Purpose: m.GetGenericArguments()[0].Name)))
            .Distinct()
            .OrderBy(call => call.Caller, StringComparer.Ordinal)
            .ThenBy(call => call.Purpose, StringComparer.Ordinal)
            .ToArray();

    private static IEnumerable<Type> WithNested(Type type) =>
        type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic).SelectMany(WithNested).Prepend(type);

    private static string[] NamersOf(IEnumerable<Type> types, Func<Type, bool> match) =>
        OuterNames(types.Where(t => Scan.ReferencedTypes(t).Any(match)));

    private static string[] CallersOf(IEnumerable<Type> types, Func<MethodBase, bool> match) =>
        OuterNames(types.Where(t => Scan.CalledMethods(t).Any(match)));

    private static string[] OuterNames(IEnumerable<Type> types) =>
        types.Select(t => Scan.Outermost(t).FullName!).Distinct().Order(StringComparer.Ordinal).ToArray();

    // Negative controls: never run, only scanned.
    private sealed class StartsItsOwnRunner
    {
        public static object Make() => new SessionInsights.Infrastructure.Reports.ProcessRunner();
    }

    private sealed class UsesAForeignPurpose
    {
        public static async Task<AiCallResult> RunAsync(IAiCallGate gate, ProcessSpec spec)
        {
            await Task.Yield();
            return await gate.RunAsync<SessionReportPurpose>(spec, CancellationToken.None);
        }
    }

    private sealed class PassesItsOwnTypeParameter
    {
        public static AiCallDecision Check<TPurpose>(IAiCallGate gate)
            where TPurpose : IAiCallPurpose => gate.Check<TPurpose>();
    }

    private sealed class StartsARunOnTheConcreteTypes
    {
        public static async Task StartAsync(ReportCoordinator coordinator, SkillAnalyzer analyzer)
        {
            await coordinator.StartAsync("", CancellationToken.None);
            await analyzer.AnalyzeAsync([], null, null, SessionSource.Claude, SkillAnalysisScope.Session, CancellationToken.None);
        }
    }

    private sealed class LaunchesATerminal
    {
        public static void Launch(ITerminalLauncher launcher) => launcher.Launch("", "", "", []);
    }
}
