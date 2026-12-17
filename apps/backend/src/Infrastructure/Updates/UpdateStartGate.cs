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
    private int startsInFlight;

    public bool IsStarting
    {
        get
        {
            lock (gate) { return IsSet(); }
        }
    }

    public bool HasStartsInFlight
    {
        get
        {
            lock (gate) { return startsInFlight > 0; }
        }
    }

    public IDisposable EnterStart()
    {
        lock (gate)
        {
            if (IsSet()) { throw new ConflictException(UpdateStartGateMessages.Refusal, UpdateStartGateMessages.RefusalCode); }
            startsInFlight++;
        }

        return new Registration(this);
    }

    private void Leave()
    {
        lock (gate) { startsInFlight--; }
    }

    private sealed class Registration(UpdateStartGate owner) : IDisposable
    {
        private int disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) == 0) { owner.Leave(); }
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
