namespace SessionInsights.Application.Snapshots;

/// <summary>The kinds a name row can have (ADR-0008, amendment of 2026-12-20).</summary>
public static class NameKinds
{
    public const string Skill = "skill";
    public const string Agent = "agent";
    public const string Subagent = "subagent";
    public const string Plugin = "plugin";
}

/// <summary>
/// One name row, stored in <c>snapshots/names/YYYY-MM.jsonl</c> under the <c>agent-names</c> consent: one row per
/// (slice <see cref="ContributionId"/>, kind, name) with a count. It holds no other field, so no day, model, session or
/// project: a Clear or a withdrawal finds these rows through the shared slice id.
/// </summary>
public sealed record NameRecord(string ContributionId, string Kind, string Name, long Count);
