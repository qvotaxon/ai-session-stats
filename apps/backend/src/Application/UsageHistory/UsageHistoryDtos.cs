using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace SessionInsights.Application.UsageHistory;

/// <summary>
/// The answer of <c>GET /api/v1/usage-history</c> (#554). It holds no name of an agent, skill or plugin, no session id and no
/// transcript path. While a Clear is not finished it holds no figure and no name: <see cref="Summary"/> and
/// <see cref="AsideConsentFiles"/> are null and <see cref="HeldSessions"/> is absent.
/// </summary>
public sealed record UsageHistoryDto(
    string UsageHistory,
    string AgentNames,
    ConsentTextVersionsDto UsageHistoryText,
    ConsentTextVersionsDto AgentNamesText,
    bool ClearPending,
    bool StoreUnreadable,
    bool ExcludedSessionsUnreadable,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? HeldSessions,
    string ProjectKey,
    UsageHistorySummaryDto? Summary,
    IReadOnlyList<AsideConsentFileDto>? AsideConsentFiles,
    string DataFolder,
    FolderFlagsDto FolderFlags,
    UsageHistoryActionsDto Actions);

/// <summary>The current text version of a consent kind and the version of the latest give; null when there is none.</summary>
public sealed record ConsentTextVersionsDto(int Current, int? Given);

/// <summary>
/// What the store holds. The row figures are null when the rows could not be read ("not known", never 0); <see cref="Bytes"/> and
/// <see cref="NamesHeld"/> come from the folder listing and are always given.
/// </summary>
public sealed record UsageHistorySummaryDto(int? Months, DateOnly? EarliestDay, int? Rows, long Bytes, bool NamesHeld, int? NameRows);

/// <summary>A consent file that was renamed aside: its leaf name and size.</summary>
public sealed record AsideConsentFileDto(string Name, long Bytes);

/// <summary>The folder flags a screen needs; <see cref="NeedsOwnSessionsConfirmation"/> says a flag is raised, not that writing is paused.</summary>
public sealed record FolderFlagsDto(
    bool DataRootConfigured,
    bool DataRootSynchronised,
    bool DataRootNetwork,
    bool SourceOrConfigFolderConfigured,
    bool ProcessUserDiffersFromSourceOwner,
    bool NeedsOwnSessionsConfirmation);

public sealed record UsageHistoryActionsDto(ActionAvailabilityDto Clear, ActionAvailabilityDto NewProjectKey);

/// <summary>Whether an action can do something now. <see cref="Reason"/> is null when it can, else one of <see cref="UsageHistoryCodes"/>.</summary>
public sealed record ActionAvailabilityDto(bool Available, string? Reason);

/// <summary>The body of a successful DELETE or POST.</summary>
public sealed record ResultDto(string Result);
