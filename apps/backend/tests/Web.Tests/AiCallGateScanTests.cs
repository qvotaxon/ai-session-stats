using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Snapshots;
using Shouldly;
using Xunit;
using Scan = SessionInsights.Infrastructure.Tests.NoNetworkScan;

namespace SessionInsights.Web.Tests;

/// <summary>
/// Nothing reaches an AI model past the gate (issue #873). Proofs over the metadata and IL of the four assemblies of the server; they
/// live here because only this project sees all four. Limit: they prove what the backend names and calls, not the arguments it builds
/// at run time, and they do not see reflection or the separate programs outside the backend. Every widening of a list below is a new
/// way to start something, so look at it as one.
/// </summary>
public sealed class AiCallGateScanTests
{
    private const string Infrastructure = "SessionInsights.Infrastructure.";

    private static readonly Type[] ProductTypes = new[]
        {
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
    }

    [Theory]
    [InlineData("StartReportCommand", ".ctor", "SessionInsights.Web.Controllers.SessionsController")]
    [InlineData("AnalyzeSkillsQuery", ".ctor", "SessionInsights.Web.Controllers.EvolveController")]
    [InlineData("IReportCoordinator", "StartAsync", "SessionInsights.Application.Reports.StartReportCommandHandler")]
    [InlineData("ISkillAnalyzer", "AnalyzeAsync", "SessionInsights.Application.Sessions.EvolveQueryHandler")]
    public void AnAiRun_IsStartedOnlyByTheUsersRequest(string declaringType, string method, string onlyCaller)
    {
        // A record also calls its own constructor to copy itself; that is not a new request.
        CallersOf(ProductTypes, m => m.Name == method && m.DeclaringType?.Name == declaringType)
            .Where(caller => !caller.EndsWith("." + declaringType, StringComparison.Ordinal))
            .ShouldBe([onlyCaller]);
    }

    [Fact]
    public void Scan_FindsANewRunnerAndALaunch_InControlTypes()
    {
        NamersOf(WithNested(typeof(StartsItsOwnRunner)), Scan.IsProcessStart).ShouldBe([typeof(StartsItsOwnRunner).FullName!]);
        CallersOf(WithNested(typeof(LaunchesATerminal)), IsTerminalLaunch).ShouldBe([typeof(LaunchesATerminal).FullName!]);
    }

    private static bool InNamespace(Type type, string ns) =>
        type.Namespace is { } actual && (actual == ns || actual.StartsWith(ns + ".", StringComparison.Ordinal));

    private static bool IsSystemProcess(Type type) =>
        type.FullName is { } name && name.StartsWith("System.Diagnostics.Process", StringComparison.Ordinal);

    private static bool IsTerminalLaunch(MethodBase method) =>
        method.Name == "Launch" && method.DeclaringType?.Name is "ITerminalLauncher" or "TerminalLauncher";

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

    private sealed class LaunchesATerminal
    {
        public static void Launch(SessionInsights.Application.Common.ITerminalLauncher launcher) => launcher.Launch("", "", "", []);
    }
}
