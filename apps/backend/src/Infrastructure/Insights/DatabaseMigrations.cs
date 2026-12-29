using System.Collections.Generic;

namespace SessionInsights.Infrastructure.Insights;

/// <summary>
/// The schema of <c>insights.db</c>, one statement text per version: the first brings a new file to <c>user_version</c> 1. A later
/// version appends here. Until a release creates the database, migration 1 itself may still change (#629 completes it).
/// </summary>
internal static class DatabaseMigrations
{
    public static readonly IReadOnlyList<string> All =
    [
        "CREATE TABLE meta (key TEXT NOT NULL PRIMARY KEY, value TEXT NOT NULL)",
    ];
}
