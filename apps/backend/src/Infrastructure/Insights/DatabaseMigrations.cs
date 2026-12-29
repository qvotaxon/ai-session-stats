using System.Collections.Generic;

namespace SessionInsights.Infrastructure.Insights;

/// <summary>
/// The schema of <c>insights.db</c>, one statement text per version: the first brings a new file to <c>user_version</c> 1. A later
/// version appends here. Until a release creates the database, migration 1 itself may still change (#629 completes it).
/// </summary>
internal static class DatabaseMigrations
{
    /// <summary>
    /// SQLite keeps this text as written in the first page of the file, where it tells a ratings database with a damaged mark from
    /// another program's file (<see cref="InsightsFiles.CarriesTrace"/>). It is written the way SQLite stores it: keywords in
    /// capitals, single spaces. A later change of the table keeps this text as a second trace.
    /// </summary>
    public const string EffortRatingsTable =
        "CREATE TABLE effort_ratings (source TEXT NOT NULL, session_id TEXT NOT NULL, day TEXT NOT NULL, "
        + "rating TEXT NOT NULL CHECK (rating IN ('smooth', 'someFriction', 'hardGoing')), rated_at TEXT NOT NULL, "
        + "project_hash TEXT NOT NULL, salt_id TEXT NOT NULL, PRIMARY KEY (source, session_id))";

    public static readonly IReadOnlyList<string> All =
    [
        "CREATE TABLE meta (key TEXT NOT NULL PRIMARY KEY, value TEXT NOT NULL); " + EffortRatingsTable,
    ];
}
