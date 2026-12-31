using Ample.Docs;
using Ample.Language;
using Ample.Serendipity.MidiLive;
using static Ample.Serendipity.Tests.PortsFakes;

namespace Ample.Serendipity.Tests;

/// <summary>LK9: the clock, start, stop and the notes that go out, and the clock that comes in. Time is a number here: 1,000,000 ticks a second, no thread, no device.</summary>
public sealed class MidiOutTests
{
    private const double Second = 1_000_000;
    private readonly List<string> sent = [];

    private static SongPlace At(double beats, long ticks, int jump = 1, double bpm = 120) => new(true, beats, bpm, ticks, jump, Second);

    private static SongPlace Still(double bpm = 120) => new(false, 0, bpm, 0, 0, Second);

    private void Send(ReadOnlySpan<byte> message) => sent.Add(Hex(message));

    [Fact]
    public void A_song_from_its_beginning_sends_start_and_24_clocks_in_a_beat()
    {
        ClockOut clock = new(Send);
        SongPlace place = At(0, 0);
        clock.Run(place, 0);
        Assert.Equal(["FA", "F8"], sent);
        clock.Run(place, 20_833);   // a clock is 500,000 / 24 = 20,833.3 ticks
        Assert.Equal(2, sent.Count);
        clock.Run(place, 20_834);
        Assert.Equal(3, sent.Count);
        for (long t = 21_000; t <= 500_000; t += 1000) clock.Run(place, t);
        Assert.Equal(1 + 25, sent.Count);   // clock 0 to 24: the first of the second beat is there
    }

    [Fact]
    public void A_song_from_the_middle_sends_the_place_and_goes_on_at_that_sixteenth()
    {
        ClockOut clock = new(Send);
        SongPlace place = At(40.1, 0);
        clock.Run(place, 0);
        Assert.Equal(["F2 21 01"], sent);   // the next sixteenth is 161 = 1 * 128 + 33
        clock.Run(place, 74_000);   // beat 40.25 is 0.15 beats = 75,000 ticks away
        Assert.Single(sent);
        clock.Run(place, 75_001);
        Assert.Equal(["F2 21 01", "FB", "F8"], sent);
    }

    [Fact]
    public void A_jump_stops_the_device_and_sends_the_new_place()
    {
        ClockOut clock = new(Send);
        clock.Run(At(0, 0), 0);
        sent.Clear();
        clock.Run(At(8, 100, jump: 2), 100);
        Assert.Equal(["FC", "F2 20 00", "FB", "F8"], sent);
        sent.Clear();
        clock.Run(At(0, 200, jump: 3), 200);
        Assert.Equal(["FC", "FA", "F8"], sent);
    }

    private sealed class Song : IStudioTransport
    {
        public event Action? Changed;

        public bool IsPlaying { get; set; } = true;

        public bool IsRemaking { get; set; }

        public int? Jumps { get; set; } = 0;

        public bool IsRecording => false;

        public double Tempo => 120;

        public double PositionBeats => 0;

        public void Play() => Changed?.Invoke();

        public void Stop() => Changed?.Invoke();

        public void ToggleRecord() => Changed?.Invoke();

        public void Seek(double beats) => Changed?.Invoke();
    }

    // the transport is looked at every 25 ms and the clock runs every millisecond, as in the Studio; beats tells where the song is heard
    private static void Play(MidiSongClock clock, ClockOut line, Song song, long from, long to, Func<long, double> beats)
    {
        for (long t = from; t < to; t += 1000)
        {
            if (t % 25_000 == 0) clock.Observe(song, beats(t), 120, t);
            line.Run(clock.Place, t);
        }
    }

    [Theory]
    [InlineData(0.0)]   // the sound comes back on its place
    [InlineData(-0.4)]   // it stood still for 0.2 s
    [InlineData(0.4)]
    public void A_rebuild_is_no_stop_for_a_device_and_the_place_is_right_after_it(double off)
    {
        MidiSongClock clock = new(Second);
        ClockOut line = new(Send);
        Song song = new();
        Play(clock, line, song, 0, 2_000_000, t => t / 500_000.0);
        (song.IsPlaying, song.IsRemaking) = (false, true);
        Play(clock, line, song, 2_000_000, 2_400_000, _ => 0);   // nothing plays and no place is known
        (song.IsPlaying, song.IsRemaking) = (true, false);
        Play(clock, line, song, 2_400_000, 6_000_000, t => (t / 500_000.0) + off);
        Assert.Equal(["FA"], sent.Where(m => m != "F8"));   // one start, no stop, no place, no continue
        Assert.InRange(sent.Count(m => m == "F8") - (((6.0 / 0.5) + off) * 24), -1, 2);   // as many clocks as the song has gone: the device is where the song is
    }

    [Fact]
    public void A_jump_of_the_person_during_a_rebuild_is_a_jump_and_a_song_that_does_not_come_back_is_a_stop()
    {
        MidiSongClock clock = new(Second);
        ClockOut line = new(Send);
        Song song = new();
        Play(clock, line, song, 0, 1_000_000, t => t / 500_000.0);
        (song.IsPlaying, song.IsRemaking, song.Jumps) = (false, true, 1);
        Play(clock, line, song, 1_000_000, 1_200_000, _ => 0);
        (song.IsPlaying, song.IsRemaking) = (true, false);
        Play(clock, line, song, 1_200_000, 1_500_000, t => 3 + ((t - 1_200_000) / 500_000.0));   // near, but it was asked for
        Assert.Equal(["FA", "FC", "F2 0C 00", "FB"], sent.Where(m => m != "F8"));
        sent.Clear();
        (song.IsPlaying, song.IsRemaking) = (false, true);
        Play(clock, line, song, 1_500_000, 1_700_000, _ => 0);
        song.IsRemaking = false;   // it failed
        Play(clock, line, song, 1_700_000, 1_800_000, _ => 0);
        Assert.Equal(["FC"], sent.Where(m => m != "F8"));
    }

    [Fact]
    public void A_song_that_comes_back_far_away_is_placed_again()
    {
        MidiSongClock clock = new(Second);
        ClockOut line = new(Send);
        Song song = new();
        Play(clock, line, song, 0, 1_000_000, t => t / 500_000.0);
        (song.IsPlaying, song.IsRemaking) = (false, true);
        Play(clock, line, song, 1_000_000, 1_100_000, _ => 0);
        (song.IsPlaying, song.IsRemaking) = (true, false);
        Play(clock, line, song, 1_100_000, 1_500_000, t => 16 + ((t - 1_100_000) / 500_000.0));
        Assert.Equal(["FA", "FC", "F2 40 00", "FB"], sent.Where(m => m != "F8"));
    }

    [Fact]
    public void A_song_that_is_not_heard_yet_sends_nothing_until_it_is()
    {
        MidiSongClock song = new(Second);
        ClockOut clock = new(Send);
        song.Observe(true, -0.08, 120, 0);   // 40 ms before the first sound
        clock.Run(song.Place, 39_999);
        Assert.Empty(sent);
        clock.Run(song.Place, 40_001);
        Assert.Equal(["FA", "F8"], sent);
    }

    [Fact]
    public void Stop_is_sent_once_and_the_clock_keeps_its_tempo_while_the_song_stands_still()
    {
        ClockOut clock = new(Send);
        clock.Run(At(0, 0), 0);
        sent.Clear();
        for (long t = 0; t <= 500_000; t += 1000) clock.Run(Still(), t);
        Assert.Equal("FC", sent[0]);
        Assert.Equal(25, sent.Skip(1).Count(m => m == "F8"));
        Assert.Equal(26, sent.Count);
    }

    [Fact]
    public void A_clock_that_is_more_than_a_beat_late_sends_the_place_again_and_no_flood()
    {
        ClockOut clock = new(Send);
        clock.Run(At(0, 0), 0);
        sent.Clear();
        clock.Run(At(0, 0), 2_000_000);   // four beats on: the PC stood still
        Assert.Equal(["FC", "F2 10 00", "FB", "F8"], sent);
    }

    [Fact]
    public void A_place_past_the_last_position_a_message_can_hold_sends_the_last_one_and_no_flood()
    {
        ClockOut clock = new(Send);
        clock.Run(At(5000, 0), 0);
        Assert.Equal(["F2 7F 7F", "FB", "F8"], sent);
    }

    [Fact]
    public void The_clock_stays_within_5_ms_for_ten_minutes_with_a_player_that_tells_its_place_in_steps()
    {
        const long tenMinutes = 600_000_000, buffer = 10_000;
        MidiSongClock song = new(Second);
        long now = 0, count = 0;
        double worst = 0;
        ClockOut clock = new(message =>
        {
            if (message[0] != 0xF8) return;
            worst = Math.Max(worst, Math.Abs(now - (count * 500_000 / 24.0)));
            count++;
        });
        for (; now <= tenMinutes; now += 1000)
        {
            if (now % 25_000 == 0) song.Observe(true, now / buffer * buffer / 500_000.0, 120, now);
            clock.Run(song.Place, now);
        }

        Assert.InRange(count, 28_799, 28_802);   // 1200 beats
        Assert.InRange(worst, 0, 5000);
    }

    [Fact]
    public void The_song_clock_goes_a_tenth_of_a_small_difference_and_jumps_over_a_big_one()
    {
        MidiSongClock song = new(Second);
        song.Observe(true, 0, 120, 0);
        Assert.Equal(1, song.Place.Jump);
        song.Observe(true, 0.21, 120, 100_000);   // 0.2 was expected; 0.01 beats is 5 ms
        Assert.Equal(0.201, song.Place.Beats, 9);
        Assert.Equal(1, song.Place.Jump);
        song.Observe(true, 4, 120, 200_000);
        Assert.Equal((4.0, 2), (song.Place.Beats, song.Place.Jump));
        song.Observe(false, 4, 120, 300_000);
        Assert.Equal(4, song.Place.At(900_000));   // it stands still
        song.Observe(true, 4, 120, 1_000_000);
        Assert.Equal(3, song.Place.Jump);
        Assert.Equal(6, song.Place.At(2_000_000), 9);
    }

    [Fact]
    public void Notes_go_out_when_they_are_due_and_end_before_the_next_one()
    {
        NotesOut notes = new([new SungNote(0, 1, 60, 100), new SungNote(1, 2, 62, 90)], 3, Send);
        SongPlace place = At(0, 0);
        notes.Run(place, 0);
        notes.Run(place, 499_000);
        Assert.Equal(["92 3C 64"], sent);
        notes.Run(place, 500_000);
        Assert.Equal(["92 3C 64", "82 3C 00", "92 3E 5A"], sent);
        notes.Run(Still(), 600_000);
        Assert.Equal("82 3E 00", sent[^1]);
        notes.End();
        Assert.Equal(4, sent.Count);
    }

    [Fact]
    public void A_jump_lets_go_of_the_notes_and_does_not_strike_the_ones_before_it()
    {
        NotesOut notes = new([new SungNote(0, 8, 60, 100), new SungNote(4, 5, 62, 90), new SungNote(6, 7, 64, 90)], 1, Send);
        notes.Run(At(0, 0), 0);
        notes.Run(At(6, 0, jump: 2), 0);
        Assert.Equal(["90 3C 64", "80 3C 00", "90 40 5A"], sent);
    }

    [Fact]
    public void The_same_pitch_again_ends_the_first_one()
    {
        NotesOut notes = new([new SungNote(0, 4, 60, 100), new SungNote(1, 2, 60, 90)], 1, Send);
        notes.Run(At(0, 0), 0);
        notes.Run(At(0, 0), 500_000);
        Assert.Equal(["90 3C 64", "80 3C 00", "90 3C 5A"], sent);
    }

    [Fact]
    public void The_notes_of_a_clip_stand_where_it_is_placed_and_end_with_it()
    {
        (IReadOnlyList<SungNote> notes, string? why) = ClipOutNotes.Of(Song("midi-clip lead at 5 for 2 {\n  notes \"1:0:1:60:100 2:3:4:62:90\"\n}\n"), "lead");
        Assert.Null(why);
        Assert.Equal([new SungNote(16, 17, 60, 100), new SungNote(23, 24, 62, 90)], notes);   // bar 5 is beat 16, bar 7 is beat 24
    }

    // up to ample 3 the bars between two clips play as well, as in the build
    [Theory]
    [InlineData(3, "", "0-1:60 7-8:61 16-17:62")]
    [InlineData(4, "", "0-1:60 16-17:62")]
    [InlineData(3, "  loop on\n", "0-1:60 7-8:61 16-17:62")]
    [InlineData(4, "  loop on\n", "0-1:60 16-17:62")]
    [InlineData(4, "  gap-notes ample-legacy-v0.3.2\n", "0-1:60 7-8:61 16-17:62")]
    [InlineData(3, "  gap-notes silent\n", "0-1:60 16-17:62")]
    [InlineData(4, "  placements restart\n", "0-1:60 16-17:60")]
    [InlineData(3, "  offset -1bars\n", "3-4:61 12-13:62")]
    [InlineData(4, "  offset -1bars\n", "3-4:61")]
    [InlineData(4, "  offset -1bars\n  placements restart\n  loop on\n", "3-4:61 19-20:61")]
    public void The_second_clip_goes_on_in_the_notes_or_begins_again_as_the_word_says(int version, string words, string sent)
    {
        string song = $"composition \"t\" {{ ample {version} tempo 120 master-seed 1 }}\n\nmidi-clip lead at 1 for 1, 5 for 1 {{\n{words}"
            + "  notes \"1:0:1:60:100 2:3:1:61:100 5:0:1:62:100\"\n}\n";
        SpecData spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
        ParseOptions options = new() { RequireProjectLine = false };
        IReadOnlyDictionary<string, string> made = ClipOutNotes.Evaluate(song, spec, options).Notes;
        string got = string.Join(' ', ClipOutNotes.Of(Parser.Parse(song, spec, options), "lead", made).Notes.Select(n => $"{n.From:0}-{n.To:0}:{n.Pitch}"));
        Assert.Equal(sent, got);
    }

    [Fact]
    public void The_notes_of_a_clip_stand_in_the_bars_of_a_later_meter()
    {
        string text = SongMapStudioTests.Song.Replace("1:0:1:60:100", "1:0:1:60:100 2:1:1:62:90", StringComparison.Ordinal);
        AmpleDocument song = Parser.Parse(text, SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData());
        // bar 9 is beat 32 and starts bars of three: bar 13 is beat 44, bar 14 is beat 47
        Assert.Equal([new SungNote(44, 45, 60, 100), new SungNote(48, 49, 62, 90)], ClipOutNotes.Of(song, "line").Notes);
    }

    [Fact]
    public void A_clip_without_notes_of_its_own_says_why()
    {
        Assert.Equal("The clip is not in the song.", ClipOutNotes.Of(Song("bass low {\n}\n"), "low").Why);
        Assert.Equal("The clip is not in the song.", ClipOutNotes.Of(null, "lead").Why);
        Assert.Equal("The clip has no notes.", ClipOutNotes.Of(Song("midi-clip lead at 1 for 1 {\n}\n"), "lead").Why);
        Assert.Equal("The notes of the clip have an error.", ClipOutNotes.Of(Song("midi-clip b at 1 for 1 {\n  notes gone.notes |> transpose(+12)\n}\n"), "b").Why);
    }

    [Fact]
    public void A_pipeline_sends_the_notes_it_makes()
    {
        const string blocks =
            "midi-clip a at 1 for 2 {\n  notes \"1:0:1:60:100 2:3:1:64:90\"\n}\n\nmidi-clip b at 3 for 2 {\n  notes a.notes |> transpose(+12)\n}\n";
        MadeNotes evaluated = Pipelines(blocks);
        IReadOnlyDictionary<string, string> made = evaluated.Notes;
        Assert.Equal(["b"], made.Keys);
        Assert.Empty(evaluated.Errors);
        // an octave up, from bar 3 (beat 8): the first at once, the second 4 + 3 beats further
        Assert.Equal([new SungNote(8, 9, 72, 100), new SungNote(15, 16, 76, 90)], ClipOutNotes.Of(Song(blocks), "b", made).Notes);
        Dictionary<string, MidiOutSetting> clips = new() { ["b"] = new() { Port = "Synth" } };
        Assert.Equal([72, 76], MidiOutPlan.Lines(new MidiSettings(), clips, Song(blocks), p => p, made).Single().Clips.Single().Notes.Select(n => n.Pitch));
    }

    [Fact]
    public void A_note_cut_at_a_bar_line_is_one_note_and_ticks_are_read_in_their_scale()
    {
        // 1440 ticks of 480 are 3 beats; 480 and 960 ticks are 1 and 2 beats of the same note
        string tied = "midi-clip lead at 1 for 2 {\n  ppq 480\n  notes \"1:1440:480:60:100:0:0:0:1 2:0:960:60:100:0:0:0:1\"\n}\n";
        Assert.Equal([new SungNote(3, 6, 60, 100)], ClipOutNotes.Of(Song(tied), "lead").Notes);
    }

    [Fact]
    public async Task Of_two_answers_the_one_that_was_asked_last_counts()
    {
        LatestOnly latest = new();
        TaskCompletionSource<int> slow = new(), late = new();
        List<int> used = [];
        Task first = latest.RunAsync(() => slow.Task, used.Add);
        await latest.RunAsync(() => Task.FromResult(2), used.Add);
        slow.SetResult(1);
        await first;
        Assert.Equal([2], used);
        Task dropped = latest.RunAsync(() => late.Task, used.Add);
        latest.Drop();
        late.SetResult(3);
        await dropped;
        Assert.Equal([2], used);
    }

    [Fact]
    public void The_engine_sends_each_port_its_own_lines_with_its_delay()
    {
        Backend machine = new();
        machine.Out.AddRange(["Synth", "Drums"]);
        using MidiPorts ports = new(machine, watched: false);
        ports.Refresh();
        long now = 0;
        using MidiOutEngine engine = new(ports, () => now, Second, threaded: false);
        engine.Use([new MidiOutLine("Synth", 10, true, []), new MidiOutLine("Drums", 0, false, [([new SungNote(0, 1, 36, 100)], 10)])]);
        engine.Song.Observe(true, 0, 120, 0);
        engine.Tick();
        Assert.Equal(["Drums: 99 24 64"], machine.Sent);
        now = 10_000;   // 10 ms later
        engine.Tick();
        Assert.Equal(["Drums: 99 24 64", "Synth: FA 00 00", "Synth: F8 00 00"], machine.Sent);
        engine.Use([]);
        Assert.Equal(["Synth: FC 00 00", "Drums: 89 24 00"], machine.Sent[^2..]);
        Assert.False(engine.Active);
    }

    [Fact]
    public void The_same_lines_again_do_not_interrupt_what_is_sent()
    {
        Backend machine = new();
        machine.Out.Add("Synth");
        using MidiPorts ports = new(machine, watched: false);
        ports.Refresh();
        using MidiOutEngine engine = new(ports, () => 0, Second, threaded: false);
        engine.Use([new MidiOutLine("Synth", 0, false, [([new SungNote(0, 1, 36, 100)], 1)])]);
        engine.Song.Observe(true, 0, 120, 0);
        engine.Tick();
        engine.Use([new MidiOutLine("Synth", 0, false, [([new SungNote(0, 1, 36, 100)], 1)])]);
        engine.Tick();
        Assert.Equal(["Synth: 90 24 64"], machine.Sent);
    }

    [Fact]
    public void What_comes_in_never_goes_out()
    {
        Backend machine = new();
        machine.In.Add("Loop");
        machine.Out.Add("Loop");
        using MidiPorts ports = new(machine, watched: false);
        InputRouter router = new();
        ports.Received += m => router.Hear(m);
        using IDisposable open = ports.Open();
        long now = 0;
        using MidiOutEngine engine = new(ports, () => now, Second, threaded: false);
        engine.Use([new MidiOutLine("Loop", 0, false, [([new SungNote(8, 9, 60, 100)], 1)])]);
        engine.Song.Observe(true, 0, 120, 0);
        foreach (int status in new[] { 0x90, 0xB0, 0xE0, 0xF8, 0xFA })
        {
            machine.Live("Loop").Send(status, 10, 100);
            engine.Tick();
        }

        Assert.Empty(machine.Sent);
    }

    [Fact]
    public void The_plan_gives_a_line_per_output_and_no_clock_to_the_device_that_leads()
    {
        MidiSettings settings = new() { ClockInPort = "Launchkey in" };
        settings.PortOf("Launchkey out").ClockOut = true;
        settings.PortOf("Synth").ClockOut = true;
        settings.PortOf("Synth").DelayMs = -5;
        Dictionary<string, MidiOutSetting> clips = new() { ["lead"] = new() { Port = "Launchkey out", Channel = 2 }, ["gone"] = new() { Port = "Synth" } };
        static string? OutputOf(string port) => port == "Launchkey in" ? "Launchkey out" : port;
        IReadOnlyList<MidiOutLine> lines = MidiOutPlan.Lines(settings, clips, Song("midi-clip lead at 1 for 1 {\n  notes \"1:0:1:60:100\"\n}\n"), OutputOf);
        Assert.Equal(["Launchkey out", "Synth"], lines.Select(l => l.Port));
        Assert.Equal([false, true], lines.Select(l => l.Clock));
        Assert.Equal([0, -5], lines.Select(l => l.DelayMs));
        Assert.Equal((2, 60), (lines[0].Clips.Single().Channel, lines[0].Clips.Single().Notes.Single().Pitch));
        Assert.Empty(lines[1].Clips);
        settings.ClockInPort = string.Empty;
        Assert.All(MidiOutPlan.Lines(settings, null, null, OutputOf), l => Assert.True(l.Clock));
    }

    [Fact]
    public void The_tempo_of_a_clock_that_comes_in_is_steady_when_the_clock_is_not()
    {
        ClockIn clock = new(Second);
        for (int i = 0; i < 24; i++) clock.Tick(i * 20_833L);
        Assert.Null(clock.Bpm);   // not a whole beat yet
        clock.Tick(24 * 20_833L);
        Assert.Equal(120.002, clock.Bpm!.Value, 3);   // 60,000,000 / (24 * 20,833)
        for (int i = 25; i < 200; i++)
        {
            clock.Tick((i * 20_833L) + (i % 2 == 0 ? 1000 : -1000));
            Assert.InRange(clock.Bpm!.Value, 119.4, 120.6);   // 2 ms on half a second is 0.4 %
        }

        long last = (199 * 20_833L) - 1000;
        Assert.True(clock.Runs(last + 500_000));
        Assert.False(clock.Runs(last + 500_001));
        clock.Tick(last + 700_000);   // it stood still: the old times say nothing about the new tempo
        Assert.Null(clock.Bpm);
    }
}
