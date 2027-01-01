using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Mediator;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Domain.Sessions;

namespace SessionInsights.Application.Trends;

/// <summary>The weekly figures of the stored usage history (#550). The days are local, inclusive and written as <c>yyyy-MM-dd</c>.</summary>
public sealed record GetTrendsQuery(string? From = null, string? To = null, string? Source = null, string? Project = null)
    : IQuery<TrendsDto>, IValidatable
{
    private const int ProjectHashLength = 64;

    public string? Validate()
    {
        if (From is not null && ParseDay(From) is null)
        {
            return "from must be a date written as yyyy-MM-dd.";
        }

        if (To is not null && ParseDay(To) is null)
        {
            return "to must be a date written as yyyy-MM-dd.";
        }

        if (ParseDay(From) > ParseDay(To))
        {
            return "from must not be after to.";
        }

        // Whole weeks only (#660): a shorter range would give figures per day, which the API does not have (ADR-0029).
        if (ParseDay(From) is { DayOfWeek: not DayOfWeek.Monday })
        {
            return "from must be a Monday.";
        }

        if (ParseDay(To) is { DayOfWeek: not DayOfWeek.Sunday })
        {
            return "to must be a Sunday.";
        }

        if (Source is not null && !Source.Equals("copilot", StringComparison.OrdinalIgnoreCase) && !Source.Equals("claude", StringComparison.OrdinalIgnoreCase))
        {
            return "source must be 'copilot' or 'claude'.";
        }

        if (Project is not null && (Project.Length != ProjectHashLength || !Project.All(char.IsAsciiHexDigit)))
        {
            return "project must be 64 hexadecimal characters.";
        }

        return null;
    }

    public TrendFilter ToFilter() => new(ParseDay(From), ParseDay(To), Source, Project);

    private static DateOnly? ParseDay(string? value) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;
}

public sealed class GetTrendsQueryHandler(
    ISnapshotStore store, IConsentService consent, IHeldSessionCount held, ISessionIndex index, TimeProvider clock)
    : IQueryHandler<GetTrendsQuery, TrendsDto>
{
    public async ValueTask<TrendsDto> Handle(GetTrendsQuery query, CancellationToken cancellationToken)
    {
        // The marker and the consent state are asked first, and the rows (names included) are not read unless both allow it: a file
        // that another program holds is the usual reason for a failed Clear, and a state without history must not fail on it either.
        var markerBefore = await store.ReadClearMarkerAsync(cancellationToken);
        var mayRead = markerBefore.State == ClearMarkerState.Missing
            && TrendVisibility.ShowsHistory(consent.StateOf(ConsentKinds.UsageHistory));
        var read = mayRead ? await store.ReadAsync(cancellationToken) : null;
        IReadOnlyList<Session> sessions = read is { Rows.Count: > 0 } ? await index.GetAllAsync(cancellationToken) : [];

        // The consent state and the marker are read after the rows, so that a withdrawal or a failed Clear during the read shows nothing.
        var markerAfter = await store.ReadClearMarkerAsync(cancellationToken);
        var status = UsageHistoryStatus.From(
            consent.StateOf(ConsentKinds.UsageHistory), markerBefore, markerAfter, read?.Health, held.Count);

        var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);

        // After an unsaved withdrawal the stored data is not used, although the record still says given (#924).
        var stopped = consent.IsStopped(ConsentKinds.UsageHistory) && status.State != ConsentState.Withdrawn;
        var figures = !stopped && TrendVisibility.ShowsHistory(status)
            ? TrendRules.Build(read?.Rows ?? [], query.ToFilter(), sessions, today)
            : TrendFigures.Empty;

        return new TrendsDto(
            ConsentLabels.Of(status.State),
            status.ClearPending,
            status.StoreUnreadable,
            status.HeldSessions,
            figures.Projects,
            figures.SessionsWithoutProjectName,
            figures.Sources,
            stopped);
    }
}
