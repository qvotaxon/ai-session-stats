using System;

namespace SessionInsights.Domain.Sessions;

public enum SessionEventKind
{
    Compaction,
    Interruption,
    Question,
}

/// <summary>Something the main agent's transcript says happened (#871): a kind and a time, no text, id or tool argument. Held in memory only.</summary>
public sealed record SessionEvent(SessionEventKind Kind, DateTimeOffset At);
