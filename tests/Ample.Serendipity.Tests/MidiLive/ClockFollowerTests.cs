using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity.Tests.MidiLive;

/// <summary>
/// M25 LK9: the song follows a MIDI clock. A model of a device and of a player, with a clock of a million ticks a second: the ticks of the device come up to 2 ms
/// early or late, the player tells its place in steps of a buffer of 512 frames. No wait, no device.
/// </summary>
public sealed class ClockFollowerTests
{
    private const double Second = 1_000_000;

    [Fact]
    public void Ten_minutes_with_jitter_stay_within_5_ms_and_the_speed_hardly_moves()
    {
        Model model = new(120, _ => 126);
        List<double> speeds = [];
        double worst = 0;
        model.Run(600, () =>
        {
            if (model.Seconds < 5) return;
            speeds.Add(model.Speed);
            worst = Math.Max(worst, Math.Abs(model.Behind));
        });
        Assert.InRange(worst, 0, 0.005);
        // 40 steps are a second: half a percent of speed is the bound; the pitch does not follow the speed at all (SongSpeedTests)
        for (int i = 40; i < speeds.Count; i++) Assert.InRange(Math.Abs(speeds[i] - speeds[i - 40]), 0, 0.005);
        Assert.Equal(1.05, speeds.Average(), 4);
        Assert.Equal(1, model.Plays);
        Assert.Equal(0, model.Seeks);
    }

    [Fact]
    public void A_tempo_step_is_followed_within_a_second_and_the_place_within_four()
    {
        Model model = new(120, t => t < 10 ? 120 : 126);
        model.Run(20, () =>
        {
            if (model.Seconds is > 5 and < 10) Assert.InRange(model.Speed, 0.995, 1.005);
            if (model.Seconds > 11) Assert.InRange(model.Speed, 1.04, 1.06);
            if (model.Seconds > 14) Assert.InRange(Math.Abs(model.Behind), 0, 0.005);
        });
        Assert.Equal(0, model.Seeks);
    }

    [Fact]
    public void The_speed_never_jumps()
    {
        Model model = new(120, t => t < 5 ? 100 : 180);
        double before = double.NaN;
        model.Run(10, () =>
        {
            if (model.Seconds > 1 && !double.IsNaN(before)) Assert.InRange(Math.Abs(model.Speed - before), 0, 0.0126);   // half a unit a second, 25 ms a step
            before = model.Speed;
        });
        Assert.InRange(model.Speed, 1.48, 1.52);
    }

    [Fact]
    public void A_song_that_starts_late_jumps_to_the_clock_once()
    {
        Model model = new(120, _ => 120) { StartsAfter = 0.8 };
        model.Run(10, () =>
        {
            if (model.Seconds > 6) Assert.InRange(Math.Abs(model.Behind), 0, 0.005);
        });
        Assert.Equal(1, model.Seeks);
    }

    [Theory]
    [InlineData(false, ClockFollowState.NoClock, false)]
    [InlineData(true, ClockFollowState.Free, true)]
    public void A_clock_that_is_lost_for_half_a_second_stops_the_song_or_lets_it_run_on(bool runsOn, ClockFollowState state, bool plays)
    {
        Model model = new(120, _ => 126) { EndsAt = 5 };
        model.Follower.RunsOn = runsOn;
        model.Run(5.4, () => Assert.True(model.Seconds < 1 || model.Playing));
        model.Run(1, () => { });
        Assert.Equal((state, plays), (model.State, model.Playing));
        if (runsOn) Assert.InRange(model.Speed, 1.045, 1.055);
    }

    [Theory]
    [InlineData(300)]
    [InlineData(50)]
    public void A_tempo_the_song_cannot_reach_is_not_followed(double tempo)
    {
        Model model = new(120, _ => tempo);
        model.Run(4, () => Assert.Equal(1.0, model.Speed));
        Assert.Equal(ClockFollowState.OutOfRange, model.State);
        Assert.Equal((1, 0), (model.Plays, model.Seeks));   // the device starts it, at its own tempo
    }

    [Fact]
    public void Continue_goes_on_from_the_song_position_and_stop_stops()
    {
        ClockFollower follower = new(Second);
        for (int i = 0; i < 48; i++) follower.Hear(LiveMidiKind.Clock, 0, i * 20_833);
        long now = 47 * 20_833;
        follower.Hear(LiveMidiKind.SongPosition, 32, now);   // sixteenth 32: beat 8
        follower.Hear(LiveMidiKind.Continue, 0, now);
        ClockStep step = follower.Step(now, false, 0, 120);
        Assert.Equal((ClockAct.Play, 8.0), (step.Act, step.Beat));
        Assert.Equal(ClockAct.None, follower.Step(now + 25_000, true, 8, 120).Act);
        follower.Hear(LiveMidiKind.Stop, 0, now + 30_000);
        Assert.Equal(ClockAct.Stop, follower.Step(now + 50_000, true, 8, 120).Act);
    }

    [Fact]
    public void A_song_in_a_loop_is_followed_to_the_nearest_lap()
    {
        Model model = new(120, _ => 126) { Loop = 8 };
        model.Run(60, () =>
        {
            if (model.Seconds > 5) Assert.InRange(Math.Abs(model.Behind), 0, 0.006);
        });
        Assert.Equal(0, model.Seeks);
    }

    [Fact]
    public void The_clock_of_the_Studio_never_comes_back_to_it()
    {
        long now = 0;
        SongSpeed speed = new();
        Transport transport = new();
        IReadOnlyList<string> sends = ["Loop"];
        ClockFollow follow = new(
            new ClockFollowHooks { Transport = transport, HeardBeats = () => 0, ClockOutPorts = () => sends }, speed, () => now, Second);
        follow.Use("Loop", goesOn: false);
        Feed(follow, "Loop", ref now);
        Assert.Equal(ClockFollowState.OwnClock, follow.State);
        Assert.Equal((0, 1.0), (transport.Plays, speed.Speed));
        sends = [];
        Feed(follow, "Loop", ref now);
        Assert.Equal((1, ClockFollowState.Following), (transport.Plays, follow.State));
    }

    [Fact]
    public void Only_the_chosen_port_is_heard_and_the_own_clock_is_the_speed_of_the_song()
    {
        long now = 0;
        SongSpeed speed = new();
        Transport transport = new();
        ClockFollow follow = new(new ClockFollowHooks { Transport = transport, HeardBeats = () => 0 }, speed, () => now, Second);
        Assert.False(follow.Hear(new LiveMidiMessage("Drum box", LiveMidiKind.Start, 0, 0, 0, 0)));
        follow.Use("Drum box", goesOn: false);
        Assert.True(speed.Follows);
        Assert.False(follow.Hear(new LiveMidiMessage("Keys", LiveMidiKind.Start, 0, 0, 0, 0)));
        Assert.False(follow.Hear(new LiveMidiMessage("Drum box", LiveMidiKind.NoteOn, 1, 60, 100, 0)));   // its notes are music
        Feed(follow, "Drum box", ref now);
        transport.IsPlaying = true;
        follow.Step();
        Assert.InRange(speed.Speed, 1.04, 1.06);
        follow.Use(string.Empty, goesOn: false);
        Assert.Equal((1.0, false, "Clock: own"), (speed.Speed, speed.Follows, follow.Text));
    }

    [Fact]
    public void The_clock_is_not_followed_while_Perform_plays()
    {
        long now = 0;
        SongSpeed speed = new();
        Transport transport = new() { IsPlaying = true };
        ClockFollow follow = new(new ClockFollowHooks { Transport = transport, HeardBeats = () => 0, Performs = () => true }, speed, () => now, Second);
        follow.Use("Drum box", goesOn: false);
        Feed(follow, "Drum box", ref now);
        Assert.Equal((ClockFollowState.Perform, 1.0), (follow.State, speed.Speed));
    }

    // a start and two quarter notes at 126, one step after them
    private static void Feed(ClockFollow follow, string port, ref long now)
    {
        follow.Hear(new LiveMidiMessage(port, LiveMidiKind.Start, 0, 0, 0, now));
        for (int i = 0; i < 48; i++)
        {
            now += 19_841;
            follow.Hear(new LiveMidiMessage(port, LiveMidiKind.Clock, 0, 0, 0, now));
        }

        follow.Step();
    }

    // a device that sends start and clocks, and a player that does what the follower says
    private sealed class Model(double songBpm, Func<double, double> tempo)
    {
        private const double Buffer = 512 / 48000.0;
        private readonly Random jitter = new(20261223);
        private readonly List<(double At, double Beat)> beats = [(0, 0)];
        private double nextTick;
        private double nextBeat;
        private double place;
        private double loads = double.NaN;
        private bool started;

        public ClockFollower Follower { get; } = new(Second);

        public double StartsAfter { get; init; }

        public double EndsAt { get; init; } = double.PositiveInfinity;

        public double Loop { get; init; }

        public double Seconds { get; private set; }

        public double Speed { get; private set; } = 1;

        public ClockFollowState State { get; private set; }

        public bool Playing { get; private set; }

        public int Plays { get; private set; }

        public int Seeks { get; private set; }

        // seconds the song is behind the device, without the jitter of its messages
        public double Behind
        {
            get
            {
                (double at, double beat) = beats[^1];
                double off = beat + ((Seconds - at) * tempo(Seconds) / 60) - place;
                if (Loop > 0) off -= Math.Round(off / Loop) * Loop;
                return Playing ? off * 60 / tempo(Seconds) : 0;
            }
        }

        public void Run(double seconds, Action each)
        {
            double end = Seconds + seconds;
            while (Seconds < end - 1e-9)
            {
                Move(0.025);
                each();
            }
        }

        private void Move(double step)
        {
            Seconds += step;
            if (Playing) place += step * Speed * songBpm / 60;
            if (Loop > 0 && place >= Loop) place -= Loop;
            if (!started)
            {
                Follower.Hear(LiveMidiKind.Start, 0, 0);
                started = true;
            }

            while (nextTick <= Seconds && nextTick < EndsAt)
            {
                Follower.Hear(LiveMidiKind.Clock, 0, (long)((nextTick + ((jitter.NextDouble() - 0.5) * 0.004) + 0.002) * Second));
                beats.Add((nextTick + 0.002, nextBeat));   // the messages are 2 ms later on average: that is when the beat is
                nextTick += 60 / (tempo(nextTick) * 24);
                nextBeat += 1 / 24.0;
            }

            if (Seconds >= loads)
            {
                Playing = true;
                loads = double.NaN;
            }

            // the place is told for the middle of the buffer that was made last: what a buffer adds on average belongs to the latency
            double late = (Math.Floor(Seconds / Buffer) * Buffer) + (Buffer / 2) - Seconds;
            ClockStep now = Follower.Step((long)(Seconds * Second), Playing, place + (late * Speed * songBpm / 60), songBpm, Loop > 0 ? (0, Loop) : null);
            (State, Speed) = (now.State, Playing || now.Act == ClockAct.Play ? now.Speed : 1);
            switch (now.Act)
            {
                case ClockAct.Play:
                    Plays++;
                    place = now.Beat;
                    loads = Seconds + StartsAfter;
                    Playing = StartsAfter == 0;
                    break;
                case ClockAct.Stop:
                    Playing = false;
                    break;
                case ClockAct.Seek:
                    Seeks++;
                    place = now.Beat;
                    break;
            }
        }
    }

    private sealed class Transport : IStudioTransport
    {
        public event Action? Changed;

        public bool IsPlaying { get; set; }

        public bool IsRecording => false;

        public double Tempo => 120;

        public double PositionBeats => 0;

        public int Plays { get; private set; }

        public void Play()
        {
            Plays++;
            Changed?.Invoke();
        }

        public void Stop() => IsPlaying = false;

        public void ToggleRecord()
        {
        }

        public void Seek(double beats)
        {
        }
    }
}
