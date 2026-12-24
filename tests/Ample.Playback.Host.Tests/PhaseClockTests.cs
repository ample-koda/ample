namespace Ample.Playback.Host.Tests;

/// <summary>The phase log of the start of a song (C4). All of these fail on main: there is no PhaseClock there.</summary>
public class PhaseClockTests
{
    [Fact]
    public void Phases_are_logged_once_each_in_the_order_they_end_with_the_milliseconds_since_open()
    {
        StepClock clock = new();
        List<string> lines = [];
        PhaseClock phases = new(lines.Add, clock);
        clock.Advance(40);
        phases.Mark("prepared");
        clock.Advance(160);
        phases.Mark("parsed");
        phases.Mark("prepared");   // a second mark of a phase says nothing
        clock.Advance(13000);
        phases.Mark("first-pcm");
        Assert.Equal(
            [
                "phase open: 0 ms since open",
                "phase prepared: 40 ms since open",
                "phase parsed: 200 ms since open",
                "phase first-pcm: 13200 ms since open",
            ],
            lines);
        Assert.Equal(["open", "prepared", "parsed", "first-pcm"], phases.Phases);
    }

    [Fact]
    public void A_clock_without_a_log_only_keeps_the_phases()
    {
        PhaseClock phases = new(null, new StepClock());
        phases.Mark("session");
        Assert.Equal(["open", "session"], phases.Phases);
    }

    private sealed class StepClock : TimeProvider
    {
        private long ticks;

        public override long TimestampFrequency => 1000;

        public override long GetTimestamp() => ticks;

        public void Advance(long milliseconds) => ticks += milliseconds;
    }
}
