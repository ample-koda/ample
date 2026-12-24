using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity.Tests.MidiLive;

/// <summary>M25 LK6: the recorder over time, with a clock, a transport and clicks of the test. No device, no wait.</summary>
public sealed class TakeSessionTests
{
    [Fact]
    public void Without_anything_else_the_take_starts_with_the_first_note()
    {
        Rig rig = new();
        rig.Session.Toggle();
        Assert.Equal(TakeState.Waiting, rig.Session.State);
        rig.To(3000);
        rig.Play(3200, 3450, 60);
        rig.To(3500);
        Assert.Equal(TakeState.Recording, rig.Session.State);
        rig.Play(4200, 4700, 62);
        rig.To(5200);
        rig.Session.Toggle();
        Assert.Equal(TakeState.Off, rig.Session.State);
        Assert.Equal([(0.0, 0.5), (2.0, 1.0)], rig.Notes());
    }

    [Fact]
    public void A_take_without_notes_leaves_nothing_and_says_so()
    {
        Rig rig = new();
        int ended = 0;
        rig.Session.Finished += t => ended += t is null ? 1 : 100;
        rig.Session.Start();
        rig.To(1000);
        rig.Session.Stop();
        Assert.Equal(1, ended);
        Assert.Null(rig.Session.Pending);
    }

    [Fact]
    public void A_count_in_counts_its_bars_and_beat_one_is_the_click_that_sounded()
    {
        Rig rig = new();
        rig.Session.Settings.CountInBars = 1;
        rig.Session.Start();
        Assert.Equal((-4.0, 0.0), (rig.Clicks.From, rig.Clicks.Until));   // the metronome is off: it stops at the first beat
        rig.Clicks.ZeroTicks = 2030;   // a bar is 2000; the output began 30 later
        rig.To(2000);
        Assert.Equal(TakeState.CountIn, rig.Session.State);
        rig.To(2030);
        Assert.Equal(TakeState.Recording, rig.Session.State);
        rig.Play(2530, 3030, 60);
        rig.To(4030);
        rig.Session.Stop();
        Assert.Equal([(1.0, 1.0)], rig.Notes());
    }

    [Fact]
    public void The_latency_of_the_output_and_the_offset_of_the_person_are_taken_off_a_take_with_clicks()
    {
        Rig rig = new();
        rig.Session.Settings.Metronome = true;
        rig.Session.Settings.LatencyOffsetMs = -10;
        rig.Session.OutputLatencyMs = () => 60;
        rig.Session.Start();
        Assert.Equal(double.PositiveInfinity, rig.Clicks.Until);
        rig.Play(550, 1050, 60);   // 50 late: beat 1
        rig.To(2050);
        rig.Session.Stop();
        Assert.Equal([(1.0, 1.0)], rig.Notes());
    }

    [Fact]
    public void With_the_song_the_notes_have_their_place_in_it_and_its_stop_ends_the_take()
    {
        Rig rig = new(transport: true);
        rig.Transport!.Begin(8);
        rig.Session.Start();
        Assert.Equal(TakeState.Recording, rig.Session.State);
        rig.Run(1000);
        rig.Play(1000, 1500, 60);
        rig.Run(2000);
        rig.Transport.Halt();
        Assert.Equal(TakeState.Off, rig.Session.State);
        Assert.True(rig.Session.Pending!.InSong);
        Assert.Equal([(10.0, 1.0)], rig.Notes());
        Assert.Equal(2, rig.Session.Pending.FirstBar);
    }

    [Fact]
    public void Record_starts_the_song_after_the_count_in_and_waits_until_it_really_plays()
    {
        Rig rig = new(transport: true);
        rig.Session.Settings.PlaySong = true;
        rig.Session.Settings.CountInBars = 1;
        rig.Session.Start();
        rig.To(1990);
        Assert.Equal(0, rig.Transport!.Plays);
        rig.To(2000);
        Assert.Equal((1, TakeState.Waiting), (rig.Transport.Plays, rig.Session.State));
        rig.To(2300);
        Assert.Equal((1, TakeState.Waiting), (rig.Transport.Plays, rig.Session.State));   // the song is still being made
        rig.Transport.Begin(4);
        Assert.Equal(TakeState.Recording, rig.Session.State);
        rig.Play(2800, 3300, 60);
        rig.Run(3300);
        rig.Session.Stop();
        Assert.Equal([(5.0, 1.0)], rig.Notes());
    }

    [Fact]
    public void The_song_is_loaded_first_and_begins_on_the_beat_after_the_count_in()
    {
        Rig rig = new(transport: true, canHold: true);
        rig.Session.Settings.PlaySong = true;
        rig.Session.Settings.CountInBars = 1;
        rig.Session.Start();
        Assert.Equal((1, TakeState.Waiting), (rig.Transport!.Plays, rig.Session.State));
        rig.Transport.Wait(8);   // loaded, and silent at beat 8
        rig.To(700);
        Assert.Equal(TakeState.Waiting, rig.Session.State);   // not ready yet: nothing is counted
        rig.Clicks.SongWaits = true;
        rig.To(1000);
        Assert.Equal(TakeState.CountIn, rig.Session.State);
        Assert.Equal(["hold", "count 4 to 8"], rig.Clicks.Acts);
        rig.Clicks.ZeroTicks = 3000;
        rig.To(3000);
        rig.Transport.Begin(8);
        rig.Play(2950, 3500, 60);   // a tenth of a beat ahead of the first one
        rig.Play(3500, 4000, 62);
        rig.Run(4000);
        rig.Session.Stop();
        Assert.Equal([(8.0, 1.0), (9.0, 1.0)], rig.Notes());
        Assert.DoesNotContain("let go", rig.Clicks.Acts);
    }

    [Fact]
    public void A_take_that_is_ended_before_the_song_began_lets_the_song_go()
    {
        Rig rig = new(transport: true, canHold: true);
        rig.Session.Settings.PlaySong = true;
        rig.Session.Settings.CountInBars = 1;
        rig.Session.Start();
        rig.Session.Stop();
        Assert.Equal(["hold", "let go"], rig.Clicks.Acts);
        Assert.Null(rig.Session.Pending);
    }

    [Fact]
    public void The_latency_is_taken_off_a_take_with_the_song_once_and_the_click_goes_with_what_is_mixed()
    {
        Rig rig = new(transport: true);
        rig.Session.Settings.Metronome = true;
        rig.Session.Settings.LatencyOffsetMs = 10;
        rig.Session.OutputLatencyMs = () => 50;
        rig.Transport!.Begin(0);
        rig.Session.Start();
        rig.Play(560, 1060, 60);   // beat 1 went into the mix at 500, was heard at 550 and the person set 10 more
        rig.Run(1200);
        Assert.Equal(2.4, rig.Clicks.Followed, 6);
        rig.Session.Stop();
        Assert.Equal([(1.0, 1.0)], rig.Notes());
    }

    [Fact]
    public void A_loop_of_the_song_gives_layers_also_when_it_went_round_before_the_take()
    {
        Rig rig = new(transport: true);
        rig.Session.SongLoop = () => (0, 4);
        rig.Transport!.Loop = 4;
        rig.Transport.Begin(0);
        rig.Run(5000);   // two laps and a half: beat 10 of the clock, beat 2 of the song
        rig.Session.Start();
        rig.Play(5250, 5500, 60);
        rig.Play(6500, 6750, 62);   // beat 13: beat 1 of the next lap
        rig.Run(7000);
        rig.Session.Stop();
        Take take = rig.Session.Pending!;
        Assert.Equal(2, take.Laps);
        Assert.Equal([(60, 2.5, 0), (62, 1.0, 1)], take.Parts[0].Notes.Select(n => (n.Pitch, Math.Round(n.Start, 3), n.Lap)));
    }

    [Fact]
    public void A_jump_of_the_song_ends_the_take()
    {
        Rig rig = new(transport: true);
        rig.Transport!.Begin(0);
        rig.Session.Start();
        rig.Play(500, 750, 60);
        rig.Run(1000);
        rig.Transport.Begin(64);
        Assert.Equal(TakeState.Off, rig.Session.State);
        Assert.Equal([(1.0, 0.5)], rig.Notes());
    }

    [Fact]
    public void What_was_played_in_the_last_two_minutes_can_be_kept_without_recording()
    {
        Rig rig = new();
        Assert.False(rig.Session.KeepPlayed());
        rig.Play(1000, 1500, 60);
        rig.To(2000);
        rig.Play(100_000, 100_500, 62);
        rig.Play(101_000, 101_500, 64);
        rig.To(121_501);   // the first note, also its end, is more than 120 seconds ago
        Assert.True(rig.Session.KeepPlayed());
        Assert.Equal([(0.0, 1.0), (2.0, 1.0)], rig.Notes());
        rig.Session.Discard();
        rig.To(300_000);
        Assert.False(rig.Session.KeepPlayed());
    }

    [Fact]
    public void What_was_played_with_the_song_is_kept_at_its_place()
    {
        Rig rig = new(transport: true);
        rig.Transport!.Begin(16);
        rig.Run(1000);
        rig.Play(1000, 1500, 60);
        rig.Run(2000);
        Assert.True(rig.Session.KeepPlayed());
        Assert.True(rig.Session.Pending!.InSong);
        Assert.Equal([(18.0, 1.0)], rig.Notes());
    }

    [Fact]
    public void A_take_that_was_kept_can_be_opened_again_as_it_was_played()
    {
        Rig rig = new();
        rig.Session.Start();
        rig.Play(100, 350, 60);
        rig.To(1100);
        rig.Session.Stop();
        Take take = rig.Session.Pending!;
        rig.Session.Keep(take, [new WrittenClip(LiveTarget.Melody, "played-notes", [])], this);
        Assert.Null(rig.Session.Pending);
        Assert.Same(take, rig.Session.Reopen()!.Take);
        Assert.Same(take, rig.Session.Pending);
    }

    [Fact]
    public void Settings_from_disk_are_held_to_their_ranges()
    {
        TakeSettings s = new()
        {
            CountInBars = 99,
            LoopBars = -1,
            PunchInBar = 9,
            PunchOutBar = 5,
            LatencyOffsetMs = double.NaN,
            Grid = 0.3,
            StrengthPercent = 500,
            SwingPercent = 90,
        };
        s.Normalize();
        Assert.Equal((4, 0, 9, 0), (s.CountInBars, s.LoopBars, s.PunchInBar, s.PunchOutBar));
        Assert.Equal((0.0, 0.25, 100, 60), (s.LatencyOffsetMs, s.Grid, s.StrengthPercent, s.SwingPercent));
    }

    [Fact]
    public void The_click_sounds_on_every_beat_and_stops_where_it_is_told()
    {
        // 1000 frames a second at 120 a minute: a beat is 500 frames; from beat -1 to beat 1
        long now = 7000;
        ClickVoice voice = new(1000, 1, 120, 4, -1, 1, () => now, 1000);
        float[] heard = new float[1500];
        bool on = voice.Render(heard, 1500);
        Assert.False(on);
        Assert.Equal(7500, voice.ZeroTicks);
        Assert.True(Loud(heard, 0));
        Assert.True(Loud(heard, 500));
        Assert.False(Loud(heard, 100));   // 30 ms long
        Assert.False(Loud(heard, 1000));   // beat 1 is where it stops
    }

    [Fact]
    public void The_click_goes_with_the_song_after_a_jump_and_leans_to_it_for_a_small_difference()
    {
        long now = 0;
        ClickVoice voice = new(1000, 1, 120, 4, 0, double.PositiveInfinity, () => now, 1000);
        voice.Render(new float[100], 100);   // at beat 0.2
        voice.Follow(10.9, 0, 120);
        float[] heard = new float[100];
        voice.Render(heard, 100);
        Assert.True(Loud(heard, 50));   // beat 11 is 0.1 beats on
        voice.Follow(11.2, 0, 120);   // it is at 11.1: a tenth of the difference is made up, no click comes twice
        float[] after = new float[300];
        voice.Render(after, 300);
        Assert.False(Loud(after, 0, 300));
    }

    private static bool Loud(float[] heard, int from, int length = 30) => heard.AsSpan(from, length).ToArray().Any(v => Math.Abs(v) > 0.05f);

    private sealed class Rig
    {
        private long now;

        public Rig(bool transport = false, bool canHold = false)
        {
            Clicks = new FakeClicks { CanHold = canHold };
            Session = new TakeSession(() => now, Played.Second) { Clicks = Clicks, Meter = () => (120, 4) };
            if (transport) Session.Transport = Transport = new FakeTransport(() => now);
        }

        public TakeSession Session { get; }

        public FakeClicks Clicks { get; }

        public FakeTransport? Transport { get; }

        public void To(long at)
        {
            now = at;
            Session.Pump();
        }

        // time passes in tenths of a second, as the timer of the Studio reads
        public void Run(long to)
        {
            while (now < to) To(Math.Min(to, now + 100));
        }

        public void Play(long on, long off, int pitch)
        {
            Session.Hear(Played.On(on, pitch));
            Session.Hear(Played.Off(off, pitch));
        }

        public IEnumerable<(double Start, double Length)> Notes() =>
            Session.Pending!.Parts.SelectMany(p => p.Notes).Select(n => (Math.Round(n.Start, 3), Math.Round(n.Length, 3)));
    }

    private sealed class FakeClicks : ITakeClicks
    {
        public long ZeroTicks { get; set; }

        public double From { get; private set; }

        public double Until { get; private set; }

        public bool CanHold { get; init; }

        public bool SongWaits { get; set; }

        public List<string> Acts { get; } = [];

        public double Followed { get; private set; }

        public bool HoldSong()
        {
            Acts.Add("hold");
            return CanHold;
        }

        public void CountIn(double tempo, double beatsPerBar, double beats, double firstBeat, bool goesOn) => Acts.Add($"count {beats} to {firstBeat}");

        public void LetSongGo() => Acts.Add("let go");

        public void Start(double tempo, double beatsPerBar, double fromBeat, double untilBeat) => (From, Until) = (fromBeat, untilBeat);

        public void Follow(double beat, long ticks, double tempo) => Followed = beat;

        public void Stop()
        {
        }
    }

    private sealed class FakeTransport(Func<long> clock) : IStudioTransport
    {
        private long since;
        private double from;
        private bool held;

        public event Action? Changed;

        public double Loop { get; set; }

        public int Plays { get; private set; }

        public bool IsPlaying { get; private set; }

        public bool IsRecording => false;

        public double Tempo => 120;

        public double PositionBeats => held ? from : from + ((clock() - since) / 500.0) is var at && Loop > 0 ? at % Loop : at;

        public void Play() => Plays++;   // the song is made first: it plays when the test says so

        // it counts as playing and stands still
        public void Wait(double beat)
        {
            (since, from, IsPlaying, held) = (0, beat, true, true);
            Changed?.Invoke();
        }

        public void Begin(double beat)
        {
            (since, from, IsPlaying, held) = (clock(), beat, true, false);
            Changed?.Invoke();
        }

        public void Halt()
        {
            IsPlaying = false;
            Changed?.Invoke();
        }

        public void Stop() => Halt();

        public void ToggleRecord()
        {
        }

        public void Seek(double beats) => Begin(beats);
    }
}
