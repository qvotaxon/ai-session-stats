using System;
using System.Threading;
using SessionInsights.Application.Common;

namespace SessionInsights.Infrastructure.Updates;

/// <summary>The 10 minutes are measured on the monotonic clock, so setting the system clock changes nothing.</summary>
internal sealed class UpdateStartGate(TimeProvider clock) : IUpdateStartGate
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    private readonly Lock gate = new();
    private bool marked;
    private long markedAt;

    public bool IsStarting
    {
        get
        {
            lock (gate) { return IsSet(); }
        }
    }

    public bool TryMarkStarting()
    {
        lock (gate)
        {
            if (IsSet()) { return false; }
            marked = true;
            markedAt = clock.GetTimestamp();
            return true;
        }
    }

    public void Clear()
    {
        lock (gate) { marked = false; }
    }

    private bool IsSet() => marked && clock.GetElapsedTime(markedAt) < Lifetime;
}
