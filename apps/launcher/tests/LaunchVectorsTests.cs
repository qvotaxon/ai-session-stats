using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Shouldly;
using Xunit;

namespace SessionInsights.Open.Tests;

// The rows of the shared vectors file, run through the C# rules, and the parity checks against the tray script.
public sealed class LaunchVectorsTests
{
    public static IEnumerable<object[]> AcceptedLinks => LauncherVectors.Accepted.Select(link => new object[] { link });

    public static IEnumerable<object[]> RefusedLinks => LauncherVectors.Refused.Select(link => new object[] { link });

    public static IEnumerable<object[]> RouteRows => LauncherVectors.Routes.Select(row => new object[] { row.Page, row.Route });

    public static IEnumerable<object[]> OutcomeRows => Enumerable.Range(0, LauncherVectors.Outcomes.Count()).Select(index => new object[] { index });

    public static IEnumerable<object[]> StartupRows => Enumerable.Range(0, LauncherVectors.StartupUris.Count()).Select(index => new object[] { index });

    [Theory]
    [MemberData(nameof(AcceptedLinks))]
    public void An_accepted_link_passes_the_link_rule(string link)
    {
        LinkRule.IsValid(link).ShouldBeTrue();
    }

    [Theory]
    [MemberData(nameof(RefusedLinks))]
    public void A_refused_link_fails_the_link_rule(string link)
    {
        LinkRule.IsValid(link).ShouldBeFalse();
    }

    [Theory]
    [MemberData(nameof(RouteRows))]
    public void A_page_opens_its_fixed_route(string page, string route)
    {
        DashboardRoute.FromLink(LinkRule.Prefix + page).ShouldBe(route);
    }

    [Theory]
    [MemberData(nameof(RefusedLinks))]
    public void A_refused_link_has_no_route(string link)
    {
        DashboardRoute.FromLink(link).ShouldBeNull();
    }

    [Theory]
    [MemberData(nameof(OutcomeRows))]
    public void The_launch_outcome_follows_the_shared_row(int index)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The startup address is a Windows path.");
        var row = LauncherVectors.Outcomes.ElementAt(index);
        var tokenReads = 0;
        string? ReadToken()
        {
            tokenReads++;
            return row.TokenState switch
            {
                "valid" => LauncherVectors.Token + "\r\n",
                "invalid" => "not a token",
                _ => null,
            };
        }

        var target = LaunchTarget.Build(
            LauncherVectors.State(row.First),
            row.Health == "ok",
            LauncherVectors.State(row.Recheck),
            ReadToken,
            row.Route,
            LauncherVectors.OwnFolder);

        target.Kind.ToString().ShouldBe(row.Kind, StringCompareShould.IgnoreCase);
        target.Url.ShouldBe(row.Url);
        // The token file is read only when the address is built from it.
        tokenReads.ShouldBe(row.Kind == "dashboard" ? 1 : 0);
    }

    [Theory]
    [MemberData(nameof(StartupRows))]
    public void The_startup_page_address_escapes_the_app_folder(int index)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The startup address is a Windows path.");
        var (folder, expected) = LauncherVectors.StartupUris.ElementAt(index);

        var target = LaunchTarget.Build(ListenerState.None, false, ListenerState.None, () => null, "sessions", folder);

        target.Kind.ShouldBe(LaunchKind.Startup);
        target.Url.ShouldBe(expected + "#port=5180");
    }

    [Fact]
    public void The_dashboard_address_starts_with_the_loopback_host_and_the_port()
    {
        var target = LaunchTarget.Build(ListenerState.Installed, true, ListenerState.Installed, () => null, "sessions", LauncherVectors.OwnFolder);

        target.Url.ShouldNotBeNull().ShouldStartWith("http://127.0.0.1:5180/");
    }

    [Fact]
    public void The_port_and_the_host_are_the_fixed_ones()
    {
        DashboardRoute.Port.ShouldBe(5180);
        DashboardRoute.Host.ShouldBe("127.0.0.1");
    }

    [Fact]
    public void The_lock_has_the_session_local_name()
    {
        ClickLock.DefaultName.ShouldBe(@"Local\SessionInsights.ProtocolOpen");
    }

    // Parity with the PowerShell launchers until they move to .NET: the grammar text and the link prefix are the same in
    // both languages, and every route the shared file lists is one the tray's own function produces.
    [Fact]
    public void The_page_grammar_text_is_the_same_in_the_tray_script()
    {
        // The Start Menu launcher is SessionInsights.exe now and shares LinkRule itself (issue 531), so only the tray script
        // keeps a second copy of the grammar.
        var text = File.ReadAllText(Path.Combine(LinkRuleTests.RepositoryRoot(), "scripts", "tray.ps1"));

        text.ShouldContain($"$Page -cmatch '{LinkRule.PagePattern}'");
    }

    [Fact]
    public void The_link_prefix_is_the_same_in_the_tray_script()
    {
        var text = File.ReadAllText(Path.Combine(LinkRuleTests.RepositoryRoot(), "scripts", "tray.ps1"));

        text.ShouldContain($"'{LinkRule.Prefix}'");
    }

    [Fact]
    public void The_tray_maps_a_session_page_to_the_sessions_route_the_shared_file_lists()
    {
        var text = File.ReadAllText(Path.Combine(LinkRuleTests.RepositoryRoot(), "scripts", "tray.ps1"));

        text.ShouldContain("return 'sessions/' + $Page.Substring(8)");
        LauncherVectors.Routes.ShouldContain(row => row.Route.StartsWith("sessions/", StringComparison.Ordinal));
    }
}
