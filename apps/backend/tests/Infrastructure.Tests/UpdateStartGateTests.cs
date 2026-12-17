using System;
using System.Threading;
using SessionInsights.Application.Common;
using SessionInsights.Infrastructure.Updates;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests;

public sealed class UpdateStartGateTests
{
    private readonly Clock clock = new();

    [Fact]
    public void The_gate_is_open_until_a_start_is_accepted()
    {
        new UpdateStartGate(clock).IsStarting.ShouldBeFalse();
    }

    [Fact]
    public void An_accepted_start_closes_the_gate_and_a_second_start_is_refused()
    {
        var gate = new UpdateStartGate(clock);

        gate.TryMarkStarting().ShouldBeTrue();
        gate.IsStarting.ShouldBeTrue();
        gate.TryMarkStarting().ShouldBeFalse();
    }

    [Fact]
    public void A_failed_start_clears_the_gate_and_a_new_start_is_accepted()
    {
        var gate = new UpdateStartGate(clock);
        gate.TryMarkStarting().ShouldBeTrue();

        gate.Clear();

        gate.IsStarting.ShouldBeFalse();
        gate.TryMarkStarting().ShouldBeTrue();
    }

    [Fact]
    public void The_gate_opens_by_itself_after_ten_minutes()
    {
        var gate = new UpdateStartGate(clock);
        gate.TryMarkStarting().ShouldBeTrue();

        clock.Advance(TimeSpan.FromMinutes(10) - TimeSpan.FromSeconds(1));
        gate.IsStarting.ShouldBeTrue();
        gate.TryMarkStarting().ShouldBeFalse();

        clock.Advance(TimeSpan.FromSeconds(1));
        gate.IsStarting.ShouldBeFalse();
        gate.TryMarkStarting().ShouldBeTrue();
    }

    [Fact]
    public void Setting_the_system_clock_does_not_change_the_ten_minutes()
    {
        var gate = new UpdateStartGate(clock);
        gate.TryMarkStarting().ShouldBeTrue();

        clock.SetUtc(clock.GetUtcNow().AddDays(-2));
        clock.Advance(TimeSpan.FromMinutes(5), utcToo: false);
        gate.IsStarting.ShouldBeTrue();

        clock.SetUtc(clock.GetUtcNow().AddDays(5));
        gate.IsStarting.ShouldBeTrue();

        clock.Advance(TimeSpan.FromMinutes(5), utcToo: false);
        gate.IsStarting.ShouldBeFalse();
    }

    [Fact]
    public void A_start_that_entered_is_counted_until_it_is_disposed_once()
    {
        var gate = new UpdateStartGate(new Clock());

        var first = gate.EnterStart();
        var second = gate.EnterStart();
        gate.HasStartsInFlight.ShouldBeTrue();

        first.Dispose();
        first.Dispose();
        gate.HasStartsInFlight.ShouldBeTrue();
        second.Dispose();
        gate.HasStartsInFlight.ShouldBeFalse();
    }

    [Fact]
    public void A_start_cannot_enter_once_the_gate_is_set_and_enters_again_when_it_is_cleared()
    {
        var gate = new UpdateStartGate(new Clock());
        gate.TryMarkStarting().ShouldBeTrue();

        var refusal = Should.Throw<ConflictException>(() => gate.EnterStart());
        refusal.Message.ShouldBe(UpdateStartGateMessages.Refusal);
        refusal.Code.ShouldBe("update_starting");
        gate.HasStartsInFlight.ShouldBeFalse();

        gate.Clear();
        gate.EnterStart().Dispose();
    }

    private sealed class Clock : TimeProvider
    {
        private long timestamp = 1_000;
        private DateTimeOffset utc = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Interlocked.Read(ref timestamp);

        public override DateTimeOffset GetUtcNow() => utc;

        public void SetUtc(DateTimeOffset value) => utc = value;

        public void Advance(TimeSpan by, bool utcToo = true)
        {
            Interlocked.Add(ref timestamp, by.Ticks);
            if (utcToo) { utc += by; }
        }
    }
}
