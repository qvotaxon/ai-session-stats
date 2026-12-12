using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Shouldly;
using SessionInsights.Application.Common;
using SessionInsights.Application.Notifications;
using SessionInsights.Domain.Sessions;
using Xunit;

namespace SessionInsights.Application.Tests;

public sealed class PendingNotificationsTests
{
    // The page grammar shared with the tray and the protocol entry point: case-sensitive names, a GUID in "D" form for a session.
    private static readonly Regex PageGrammar = new(
        "^(sessions|settings|changelog|session/[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})$",
        RegexOptions.CultureInvariant);

    private static readonly string[] WireKinds = ["disk-watcher", "session-waiting"];

    private readonly INotificationIncidentSource source = Substitute.For<INotificationIncidentSource>();
    private readonly INotificationSettings settings = Substitute.For<INotificationSettings>();

    private GetPendingNotificationsQueryHandler Handler() => new(source, settings);

    private static NotificationIncident Incident(string label, NotificationKind kind, NotificationPage page, SessionSource sessionSource = SessionSource.Claude) =>
        new(Guid.NewGuid(), kind, label, sessionSource, page);

    [Fact]
    public async Task A_disabled_switch_gives_enabled_false_and_no_incidents_without_asking_the_source()
    {
        settings.Enabled.Returns(false);

        var result = await Handler().Handle(new GetPendingNotificationsQuery(), CancellationToken.None);

        result.Enabled.ShouldBeFalse();
        result.Incidents.ShouldBeEmpty();
        await source.DidNotReceiveWithAnyArgs().GetPendingAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task An_enabled_switch_with_an_empty_source_gives_an_empty_list()
    {
        settings.Enabled.Returns(true);
        source.GetPendingAsync(Arg.Any<CancellationToken>()).Returns(new List<NotificationIncident>());

        var result = await Handler().Handle(new GetPendingNotificationsQuery(), CancellationToken.None);

        result.Enabled.ShouldBeTrue();
        result.Incidents.ShouldBeEmpty();
    }

    [Fact]
    public async Task An_incident_is_mapped_to_an_opaque_id_a_kind_a_label_a_source_and_a_page()
    {
        var sessionId = Guid.NewGuid();
        var incident = Incident("my-project", NotificationKind.SessionWaiting, NotificationPage.ForSession(sessionId), SessionSource.Copilot);
        settings.Enabled.Returns(true);
        source.GetPendingAsync(Arg.Any<CancellationToken>()).Returns(new List<NotificationIncident> { incident });

        var result = await Handler().Handle(new GetPendingNotificationsQuery(), CancellationToken.None);

        var item = result.Incidents.ShouldHaveSingleItem();
        item.Id.ShouldBe(incident.Id.ToString("D"));
        item.Kind.ShouldBe("session-waiting");
        item.Label.ShouldBe("my-project");
        item.Source.ShouldBe("copilot");
        item.Page.ShouldBe("session/" + sessionId.ToString("D"));
    }

    [Fact]
    public async Task Ids_are_guids_in_d_form_and_kinds_and_sources_come_from_closed_lists()
    {
        var incidents = Enum.GetValues<NotificationKind>()
            .SelectMany(kind => Enum.GetValues<SessionSource>().Select(s => Incident("p", kind, NotificationPage.Sessions, s)))
            .ToList();
        settings.Enabled.Returns(true);
        source.GetPendingAsync(Arg.Any<CancellationToken>()).Returns(incidents);

        var result = await Handler().Handle(new GetPendingNotificationsQuery(), CancellationToken.None);

        result.Incidents.Count.ShouldBe(incidents.Count);
        result.Incidents.ShouldAllBe(item => SessionIdFormat.IsValid(item.Id));
        result.Incidents.Select(item => item.Kind).Distinct().Order().ShouldBe(WireKinds.Order());
        result.Incidents.Select(item => item.Source).Distinct().Order().ShouldBe(new[] { "claude", "copilot" });
    }

    [Fact]
    public async Task Labels_longer_than_the_cap_are_truncated_and_labels_at_the_cap_are_kept()
    {
        var atCap = new string('a', NotificationLimits.MaxLabelLength);
        var over = new string('b', NotificationLimits.MaxLabelLength + 40);
        settings.Enabled.Returns(true);
        source.GetPendingAsync(Arg.Any<CancellationToken>()).Returns(new List<NotificationIncident>
        {
            Incident(atCap, NotificationKind.DiskWatcher, NotificationPage.Settings),
            Incident(over, NotificationKind.DiskWatcher, NotificationPage.Settings),
        });

        var result = await Handler().Handle(new GetPendingNotificationsQuery(), CancellationToken.None);

        NotificationLimits.MaxLabelLength.ShouldBe(64);
        result.Incidents[0].Label.ShouldBe(atCap);
        result.Incidents[1].Label.ShouldBe(over[..NotificationLimits.MaxLabelLength]);
    }

    [Fact]
    public async Task A_label_is_never_cut_between_the_two_halves_of_a_surrogate_pair()
    {
        // The pair starts at the 64th UTF-16 character, so a plain cut at 64 would keep only its first half.
        var pairAtTheCut = new string('a', NotificationLimits.MaxLabelLength - 1) + "\U0001F600" + "tail";
        var pairBeforeTheCut = new string('b', NotificationLimits.MaxLabelLength - 2) + "\U0001F600" + "tail";
        settings.Enabled.Returns(true);
        source.GetPendingAsync(Arg.Any<CancellationToken>()).Returns(new List<NotificationIncident>
        {
            Incident(pairAtTheCut, NotificationKind.DiskWatcher, NotificationPage.Settings),
            Incident(pairBeforeTheCut, NotificationKind.DiskWatcher, NotificationPage.Settings),
        });

        var result = await Handler().Handle(new GetPendingNotificationsQuery(), CancellationToken.None);

        result.Incidents[0].Label.ShouldBe(new string('a', NotificationLimits.MaxLabelLength - 1));
        result.Incidents[1].Label.ShouldBe(new string('b', NotificationLimits.MaxLabelLength - 2) + "\U0001F600");
        result.Incidents.ShouldAllBe(item => item.Label.Length <= NotificationLimits.MaxLabelLength);
        result.Incidents.ShouldAllBe(item => !HasLoneSurrogate(item.Label));
    }

    [Fact]
    public async Task Every_page_a_typed_value_can_produce_matches_the_page_grammar()
    {
        var id = Guid.NewGuid();
        var pages = new[] { NotificationPage.Sessions, NotificationPage.Settings, NotificationPage.Changelog, NotificationPage.ForSession(id) };
        settings.Enabled.Returns(true);
        source.GetPendingAsync(Arg.Any<CancellationToken>()).Returns(pages.Select(page => Incident("p", NotificationKind.DiskWatcher, page)).ToList());

        var result = await Handler().Handle(new GetPendingNotificationsQuery(), CancellationToken.None);

        result.Incidents.Select(item => item.Page).ShouldBe(["sessions", "settings", "changelog", "session/" + id.ToString("D")]);
        result.Incidents.ShouldAllBe(item => PageGrammar.IsMatch(item.Page));
    }

    [Fact]
    public void The_response_types_carry_exactly_the_allowed_properties_and_no_title_or_transcript_field()
    {
        PropertyNames(typeof(PendingNotificationsDto)).ShouldBe(["Enabled", "Incidents"]);
        PropertyNames(typeof(PendingIncidentDto)).ShouldBe(["Id", "Kind", "Label", "Page", "Source"]);
    }

    private static bool HasLoneSurrogate(string value)
    {
        for (var i = 0; i < value.Length; i++)
        {
            if (char.IsHighSurrogate(value[i]) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
            {
                i++;
            }
            else if (char.IsSurrogate(value[i]))
            {
                return true;
            }
        }

        return false;
    }

    private static string[] PropertyNames(Type type) =>
        [.. type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.Name).Order(StringComparer.Ordinal)];
}
