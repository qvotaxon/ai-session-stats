using System.Collections.Generic;
using SessionInsights.Application.Snapshots;

namespace SessionInsights.Application.UsageHistory;

/// <summary>A consent file that was renamed aside: its leaf name (never a path) and size.</summary>
public sealed record AsideFileFact(string Name, long Bytes);

/// <summary>What the files on disk say, read without taking the store lock and without writing (#554, D1).</summary>
/// <param name="UsageHistoryAnswers">The answers of <c>usage-history</c>; empty for a missing or unreadable record.</param>
/// <param name="AgentNamesAnswers">The answers of <c>agent-names</c>; empty for a missing or unreadable record.</param>
/// <param name="AsideFiles">The consent files renamed aside, in any order.</param>
/// <param name="StoreBytes">The total size of the files under <c>snapshots/</c> that have one of the app's own names (issue #695), by name only.</param>
/// <param name="NamesHeld">A name file exists.</param>
/// <param name="SaltExists"><c>salt.json</c> exists.</param>
/// <param name="SnapshotsFolderExists">The <c>snapshots/</c> folder holds a file under one of the app's names, or nothing at all. A folder with only other files does not count.</param>
/// <param name="DataFolder">The effective data root.</param>
/// <param name="FolderFlags">The folder flags.</param>
public sealed record UsageHistoryFileFacts(
    IReadOnlyList<ConsentAnswer> UsageHistoryAnswers,
    IReadOnlyList<ConsentAnswer> AgentNamesAnswers,
    IReadOnlyList<AsideFileFact> AsideFiles,
    long StoreBytes,
    bool NamesHeld,
    bool SaltExists,
    bool SnapshotsFolderExists,
    string DataFolder,
    FolderFlags FolderFlags,
    bool FolderKeyExists = false,
    bool HeldUnknown = false,
    ConsentRecordProblem RecordProblem = ConsentRecordProblem.None);

/// <summary>Everything <see cref="UsageHistoryRules.Compose"/> needs, fetched by the handler in the order of #554 D3.</summary>
/// <param name="UsageHistory">The consent state of <c>usage-history</c>.</param>
/// <param name="AgentNames">The consent state of <c>agent-names</c>.</param>
/// <param name="MarkerBefore">The Clear marker read before the rows.</param>
/// <param name="MarkerAfter">The Clear marker read after the rows.</param>
/// <param name="Read">The stored rows; null when they were not read or the read failed.</param>
/// <param name="HeldSessions">The writer's count of held sessions; null until its first pass wrote.</param>
/// <param name="ProjectHasherAvailable">The project hasher could be built from the salt.</param>
/// <param name="ClearedAt">The Clear time of <c>cleared.json</c>; null when its read failed ("not known").</param>
/// <param name="GateGiven">The consent gate answers that <c>usage-history</c> is given and writing is not paused.</param>
/// <param name="Facts">The file facts.</param>
/// <param name="ExcludedSessionsUnreadable">The list of the app's own sessions cannot be read, so usage history waits (#743).</param>
public sealed record UsageHistoryInputs(
    ConsentState UsageHistory,
    ConsentState AgentNames,
    ClearMarkerRead MarkerBefore,
    ClearMarkerRead MarkerAfter,
    SnapshotRead? Read,
    int? HeldSessions,
    bool ProjectHasherAvailable,
    ClearedAtRead? ClearedAt,
    bool GateGiven,
    UsageHistoryFileFacts Facts,
    bool ExcludedSessionsUnreadable = false);
