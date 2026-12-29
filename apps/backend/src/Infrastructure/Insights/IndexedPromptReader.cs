using System;
using System.Collections.Generic;
using System.Linq;
using SessionInsights.Domain.Sessions;

namespace SessionInsights.Infrastructure.Insights;

/// <summary>Gives the store the prompts of sessions that are parsed already (#254). Only the fields of a record; a prompt without an id or a time is left out.</summary>
internal sealed class IndexedPromptReader(IReadOnlyList<Session> sessions, TimeZoneInfo zone) : IPromptHistoryReader
{
    private readonly Dictionary<PromptSession, Session> listed = [];

    public static string SourceOf(Session session) => session.Source.ToString().ToLowerInvariant();

    public IReadOnlyList<PromptSession> ListSessions()
    {
        foreach (var session in sessions)
        {
            listed[new PromptSession(SourceOf(session), session.Id, session.StartedAt)] = session;
        }

        return [.. listed.Keys];
    }

    public IReadOnlyList<PromptDraft> Read(PromptSession session) => Drafts(listed[session], zone);

    /// <summary>One record per prompt id; where an id repeats, the first wins.</summary>
    internal static IReadOnlyList<PromptDraft> Drafts(Session session, TimeZoneInfo zone) =>
    [
        .. Stored(session).Select(p => new PromptDraft
        {
            Source = SourceOf(session),
            SessionId = session.Id,
            SessionStartedAt = session.StartedAt,
            ProjectKey = session.Cwd ?? string.Empty,
            PromptId = p.Id!,
            PromptIndex = p.Index,
            Day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(p.At!.Value, zone).DateTime),
            ContextTokens = p.ContextTokens,
            PermissionWaits = p.PermissionWaits,
        }),
    ];

    /// <summary>The prompts of a session that can have a record.</summary>
    internal static IEnumerable<SessionPrompt> Stored(Session session) =>
        session.Prompts.Where(p => !string.IsNullOrEmpty(p.Id) && p.At is not null).DistinctBy(p => p.Id, StringComparer.Ordinal);
}
