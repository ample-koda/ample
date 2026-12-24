using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity.Tests.MidiLive;

/// <summary>Routed messages with a clock of 1000 ticks a second: at 120 beats a minute a beat is 500 ticks.</summary>
internal static class Played
{
    /// <summary>The ticks of a second.</summary>
    public const long Second = 1000;

    public static RoutedMidi On(long at, int pitch, int velocity = 100, LiveTarget target = LiveTarget.Melody, int channel = 1, string? block = null) =>
        Of(at, LiveMidiKind.NoteOn, pitch, velocity, target, channel, block);

    public static RoutedMidi Off(long at, int pitch, LiveTarget target = LiveTarget.Melody, int channel = 1) => Of(at, LiveMidiKind.NoteOff, pitch, 0, target, channel);

    public static RoutedMidi Cc(long at, int controller, int value) => Of(at, LiveMidiKind.Control, controller, value);

    public static RoutedMidi Of(
        long at, LiveMidiKind kind, int number, int value, LiveTarget target = LiveTarget.Melody, int channel = 1, string? block = null, string port = "keys") =>
        new(new LiveMidiMessage(port, kind, channel, number, value, at), target, block);

    public static TakeClock Clock(long zero = 0, double tempo = 120) => TakeClock.Fixed(Second, zero, 0, tempo);

    public static Take Take(IEnumerable<RoutedMidi> messages, long end, TakeFrame? frame = null, long zero = 0) =>
        TakeBuilder.Build(messages, Clock(zero), frame ?? new TakeFrame(4, 0, false), end);
}

/// <summary>M25 LK5 and LK6: notes, pressure and controllers of a recording, the loop, the punch and the latency. Beats worked out by hand.</summary>
public sealed class TakeBuilderTests
{
    [Fact]
    public void Notes_get_their_beats_and_a_held_note_ends_with_the_take()
    {
        Take take = Played.Take([Played.On(0, 60, 90), Played.Off(250, 60), Played.On(1000, 64, 80)], 2000);
        TakePart part = Assert.Single(take.Parts);
        Assert.Equal([(0.0, 0.5, 60, 90), (2.0, 2.0, 64, 80)], part.Notes.Select(n => (n.Start, n.Length, n.Pitch, n.Velocity)));
        Assert.Equal(1, take.Bars);
    }

    [Fact]
    public void Messages_of_two_ports_are_put_in_the_order_they_were_played()
    {
        Take take = Played.Take([Played.Off(500, 60), Played.On(0, 60)], 1000);
        Assert.Equal(1.0, Assert.Single(take.Parts[0].Notes).Length);
    }

    [Fact]
    public void The_same_pitch_on_two_channels_is_two_notes()
    {
        Take take = Played.Take([Played.On(0, 60), Played.On(250, 60, channel: 2), Played.Off(500, 60), Played.Off(1000, 60, channel: 2)], 2000);
        Assert.Equal([(0.0, 1.0), (0.5, 1.5)], take.Parts[0].Notes.Select(n => (n.Start, n.Length)));
    }

    [Fact]
    public void Melody_and_drums_are_two_parts_and_a_message_that_was_used_is_none()
    {
        Take take = Played.Take([Played.On(0, 60, block: "bass"), Played.On(0, 36, target: LiveTarget.Drums, channel: 10), Played.On(0, 99, target: LiveTarget.None)], 500);
        Assert.Equal([LiveTarget.Melody, LiveTarget.Drums], take.Parts.Select(p => p.Target));
        Assert.Equal("bass", take.Parts[0].Block);
        Assert.Equal([60, 36], take.Parts.SelectMany(p => p.Notes).Select(n => n.Pitch));
    }

    [Fact]
    public void A_note_just_ahead_of_the_first_beat_counts_and_an_earlier_one_does_not()
    {
        // the start is at 2000: 1900 is 0.2 beats ahead, 1800 is 0.4
        Take take = Played.Take([Played.On(1800, 50), Played.On(1900, 60), Played.Off(2250, 60)], 3000, zero: 2000);
        TakeNote note = Assert.Single(take.Parts[0].Notes);
        Assert.Equal((60, 0.0, 0.5), (note.Pitch, note.Start, note.Length));
    }

    [Fact]
    public void The_latency_is_taken_off()
    {
        // heard 40 ticks late, played along at 1040: beat 2
        Take take = Played.Take([Played.On(1040, 60), Played.Off(1540, 60)], 2040, new TakeFrame(4, 0, false) { LatencyTicks = 40 });
        TakeNote note = Assert.Single(take.Parts[0].Notes);
        Assert.Equal((2.0, 1.0), (note.Start, note.Length));
    }

    [Fact]
    public void Punch_keeps_what_begins_between_in_and_out_and_cuts_at_the_out()
    {
        TakeFrame frame = new(4, 0, true) { PunchIn = 2, PunchOut = 4 };
        Take take = Played.Take([Played.On(900, 50), Played.Off(950, 50), Played.On(1000, 60), Played.On(2000, 70)], 4000, frame);
        TakeNote note = Assert.Single(take.Parts[0].Notes);
        Assert.Equal((60, 2.0, 2.0), (note.Pitch, note.Start, note.Length));
    }

    [Fact]
    public void A_loop_gives_a_layer_per_lap_and_a_note_over_the_end_is_in_both()
    {
        // a loop of 4 beats is 2000 ticks; the last note runs from beat 7.5 to beat 8.5: half a beat in lap 2 and half in lap 3
        TakeFrame frame = new(4, 0, false) { LoopTo = 4 };
        Take take = Played.Take([Played.On(500, 60), Played.Off(1000, 60), Played.On(2500, 62), Played.Off(3000, 62), Played.On(3750, 64), Played.Off(4250, 64)], 5000, frame);
        Assert.Equal(3, take.Laps);
        Assert.Equal(1, take.Bars);
        Assert.Equal([(60, 1.0, 1.0, 0), (62, 1.0, 1.0, 1), (64, 3.5, 0.5, 1), (64, 0.0, 0.5, 2)], take.Parts[0].Notes.Select(n => (n.Pitch, n.Start, n.Length, n.Lap)));
        Assert.Equal(4, TakeEdit.Keep(take, new TakeChoice())[0].Notes.Count);
        Assert.Equal([1.0, 3.5], TakeEdit.Keep(take, new TakeChoice { Lap = 1 })[0].Notes.Select(n => n.Start));
    }

    [Fact]
    public void The_pressure_of_a_key_stays_with_its_own_note()
    {
        RoutedMidi[] played =
        [
            Played.On(0, 36), Played.On(0, 38), Played.Of(250, LiveMidiKind.PolyPressure, 36, 127), Played.Of(500, LiveMidiKind.PolyPressure, 36, 0),
            Played.Off(1000, 36), Played.Off(1000, 38),
        ];
        Take take = Played.Take(played, 1000);
        Assert.Equal([new TakePress(0.5, 127), new TakePress(1, 0)], take.Parts[0].Notes[0].Press);
        Assert.Empty(take.Parts[0].Notes[1].Press);
        // struck without pressure: the curve begins at 0
        Assert.Equal([";pressurecurve=auto(0:0,0.5:100,1:0)", string.Empty], TakeEdit.Keep(take, new TakeChoice())[0].Notes.Select(n => n.Marks));
    }

    [Fact]
    public void The_pressure_of_the_channel_counts_before_that_of_the_key_and_a_steady_one_is_a_number()
    {
        RoutedMidi[] played = [Played.Of(0, LiveMidiKind.ChannelPressure, 0, 64), Played.On(10, 60), Played.Of(250, LiveMidiKind.PolyPressure, 60, 127), Played.Off(500, 60)];
        Take take = Played.Take(played, 500);
        Assert.Equal(";pressure=50", TakeEdit.Keep(take, new TakeChoice())[0].Notes[0].Marks);
    }

    [Fact]
    public void A_wild_pressure_keeps_to_the_limits_of_the_language()
    {
        List<TakePress> press = [.. Enumerable.Range(0, 400).Select(i => new TakePress(i * 0.01, i % 2 == 0 ? 127 : i % 90))];
        string mark = TakeEdit.Pressure(press).Marks;
        Assert.StartsWith(";pressurecurve=", mark, StringComparison.Ordinal);
        Assert.True(Ample.Language.NoteCurves.TryParse(mark[";pressurecurve=".Length..], 0, 100, out List<(long Micro, int Value)> points));
        Assert.InRange(points.Count, 2, 16);
        Assert.True(Ample.Language.StructuredMidiNotes.TryParse("1:0:4:60:100" + mark, out _));
    }

    [Fact]
    public void A_trembling_pressure_that_is_thinned_away_says_how_far_it_is_off()
    {
        // 5 times a second between 40 and 60 percent for two seconds: more corners than a note can hold
        List<TakePress> press = [.. Enumerable.Range(0, 21).Select(i => new TakePress(i * 0.2, i % 2 == 0 ? 51 : 76))];
        (string marks, double error) = TakeEdit.Pressure(press);
        Assert.NotEmpty(marks);
        Assert.InRange(error, 9, 20);
        Assert.Equal(0, TakeEdit.Pressure([new TakePress(0, 51), new TakePress(1, 76)]).Error);
    }

    [Fact]
    public void A_roll_on_one_pad_is_a_note_per_strike()
    {
        IEnumerable<RoutedMidi> roll = Enumerable.Range(0, 4).Select(i => Played.On(i * 125, 38, 60 + i, LiveTarget.Drums, 10));
        Take take = Played.Take([.. roll, Played.Off(500, 38, LiveTarget.Drums, 10)], 1000);
        Assert.Equal([(0.0, 0.25, 60), (0.25, 0.25, 61), (0.5, 0.25, 62), (0.75, 0.25, 63)], take.Parts[0].Notes.Select(n => (n.Start, n.Length, n.Velocity)));
    }

    [Fact]
    public void A_controller_starts_where_it_stood_and_settings_of_the_device_are_no_movement()
    {
        RoutedMidi[] played = [Played.Cc(100, 1, 30), Played.On(1000, 60), Played.Cc(1500, 1, 90), Played.Cc(1500, 0, 5), Played.Cc(1500, 123, 0), Played.Off(2000, 60)];
        Take take = Played.Take(played, 2000, zero: 1000);
        TakeLane lane = Assert.Single(take.Parts[0].Lanes);
        Assert.Equal((1, 30), (lane.Number, lane.Initial));
        Assert.Equal([new TakePoint(1, 90, 0)], lane.Points);
    }

    [Fact]
    public void A_free_take_begins_at_the_first_chosen_bar_and_a_take_in_the_song_stays_in_its_place()
    {
        RoutedMidi[] played = [Played.On(0, 60), Played.Off(500, 60), Played.On(2500, 62), Played.Off(3000, 62)];
        TakeChoice second = new() { FromBar = 1, ToBar = 2 };
        Assert.Equal(1.0, Assert.Single(TakeEdit.Keep(Played.Take(played, 4000), second)[0].Notes).Start);
        Assert.Equal(5.0, Assert.Single(TakeEdit.Keep(Played.Take(played, 4000, new TakeFrame(4, 0, true)), second)[0].Notes).Start);
    }

    [Theory]
    [InlineData(1.0, 0, 0.25, 0.5)]   // on the grid
    [InlineData(0.5, 0, 0.275, 0.45)]   // half way: 0.3 to 0.25, and 0.4 to 0.5
    [InlineData(0.0, 0, 0.3, 0.4)]   // as played
    [InlineData(1.0, 40, 0.35, 0.5)]   // the second step comes 40 % of 0.25 later
    public void Quantize_goes_as_far_as_its_strength_on_the_swung_grid(double strength, int swing, double start, double length)
    {
        (double s, double l) = TakeEdit.Quantized(0.3, 0.4, new TakeChoice { Grid = 0.25, Strength = strength, Swing = swing });
        Assert.Equal(start, s, 6);
        Assert.Equal(length, l, 6);
    }

    [Fact]
    public void Full_quantize_is_the_quantize_of_the_keyboard_and_the_take_keeps_its_own_timing()
    {
        RoutedMidi[] played = [Played.On(50, 60), Played.Off(230, 60), Played.On(1180, 62), Played.Off(1700, 62)];
        Take take = Played.Take(played, 2000);
        IReadOnlyList<ToolNote> raw = [.. TakeEdit.Keep(take, new TakeChoice())[0].Notes.Select(n => n.Drawn)];
        IReadOnlyList<ToolNote> kept = [.. TakeEdit.Keep(take, new TakeChoice { Grid = 0.25 })[0].Notes.Select(n => n.Drawn)];
        Assert.Equal(VirtualKeys.Quantize(raw, 0.25), kept);
        Assert.Equal([0.1, 2.36], TakeEdit.Keep(take, new TakeChoice())[0].Notes.Select(n => n.Start));   // asked again: as played
    }

    [Fact]
    public void A_note_just_ahead_of_the_next_lap_goes_to_the_start_of_the_loop()
    {
        TakeFrame frame = new(4, 0, false) { LoopTo = 4 };
        Take take = Played.Take([Played.On(1960, 60), Played.Off(2400, 60)], 3000, frame);   // beat 3.92
        KeptNote note = TakeEdit.Keep(take, new TakeChoice { Grid = 0.25, Lap = 0 })[0].Notes[0];
        Assert.Equal(0, note.Start);
    }

    [Fact]
    public void The_clock_evens_out_the_steps_of_the_transport_and_grows_over_the_laps()
    {
        TakeClock clock = new(Played.Second);
        // the song is at 2 beats a second in a loop of 4 beats; the reports are up to 0.04 beats off
        double[] off = [0.04, -0.04, 0.02, -0.02];
        for (int i = 0; i <= 40; i++) clock.Sample(i * 100, ((i * 0.2) % 4) + off[i % 4] + 0.04, 120, (0, 4));
        Assert.Equal(6.04, clock.BeatAt(3000), 1.5e-2);
        Assert.Equal(4, clock.LapsAt(3000), 9);
        Assert.True(clock.Covers(0, 4000));
        clock.Sample(4100, 100, 120, (0, 4));   // a jump
        Assert.False(clock.Covers(0, 4100));
        Assert.Equal(4000, clock.EndOf(0));
    }

    [Fact]
    public void The_ring_gives_everything_back_in_order_and_counts_what_was_overwritten()
    {
        LiveEventRing ring = new();
        List<RoutedMidi> read = [];
        for (int i = 0; i < 10; i++) ring.Add(Played.On(i, 60));
        ring.Drain(read);
        Assert.Equal(Enumerable.Range(0, 10).Select(i => (long)i), read.Select(m => m.Message.Ticks));
        read.Clear();
        for (int i = 0; i < LiveEventRing.Size + 5; i++) ring.Add(Played.On(i, 60));
        ring.Drain(read);
        Assert.Equal(5, ring.Lost);
        Assert.Equal(LiveEventRing.Size, read.Count);
        Assert.Equal(5, read[0].Message.Ticks);
    }

    [Fact]
    public void Two_ports_at_once_lose_nothing_and_a_message_allocates_nothing()
    {
        LiveEventRing ring = new();
        const int each = 6000;
        using Barrier together = new(2);
        Thread[] ports = [.. Enumerable.Range(0, 2).Select(p => new Thread(() =>
        {
            together.SignalAndWait();
            for (int i = 0; i < each; i++) ring.Add(Played.Of(i, LiveMidiKind.NoteOn, 60, 1, port: p == 0 ? "a" : "b"));
        }))];
        foreach (Thread t in ports) t.Start();
        foreach (Thread t in ports) t.Join();
        List<RoutedMidi> read = [];
        ring.Drain(read);
        Assert.Equal(2 * each, read.Count);
        foreach (string port in new[] { "a", "b" }) Assert.Equal(Enumerable.Range(0, each).Select(i => (long)i), read.Where(m => m.Message.Port == port).Select(m => m.Message.Ticks));
        RoutedMidi message = Played.On(1, 60);
        ring.Add(message);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) ring.Add(message);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
