namespace Ample.Stairway.Tests;

/// <summary>The on-screen keyboard (todo K1, agent OS): the maths of web/lib/virtual-keys.mjs, the take as clip notes, and the panel without a song.</summary>
public sealed class KeyboardTests
{
    [Fact]
    public void The_keys_are_laid_out_and_named_as_on_the_web()
    {
        Assert.Equal("C4", VirtualKeys.PitchName(60));
        Assert.Equal("C-1", VirtualKeys.PitchName(0));
        Assert.Equal("A#3", VirtualKeys.PitchName(58));
        (IReadOnlyList<VirtualKey> keys, int whites) = VirtualKeys.Layout(48, 72);
        Assert.Equal(25, keys.Count);
        Assert.Equal(15, whites);
        Assert.Equal(new VirtualKey(49, true, 0), keys[1]);   // C#3 sits after the first white key
        Assert.Equal((48, 72), VirtualKeys.RangeFor(3, 2));
        Assert.Equal((103, 127), VirtualKeys.RangeFor(9, 2));   // kept inside 0 to 127
    }

    [Theory]
    [InlineData(0.0, false, 30)]
    [InlineData(1.0, false, 127)]
    [InlineData(0.5, false, 79)]
    [InlineData(2.0, false, 127)]
    [InlineData(0.2, true, 100)]
    public void The_touch_height_is_the_velocity(double fraction, bool fixedVelocity, int expected) =>
        Assert.Equal(expected, VirtualKeys.VelocityAt(fraction, fixedVelocity));

    [Fact]
    public void The_range_moves_and_zooms_on_white_keys_within_the_limits()
    {
        Assert.Equal((60, 84), VirtualKeys.MoveRange(48, 72, 12));
        (int a, int b) = VirtualKeys.MoveRange(48, 72, 1);   // a black key is not an edge
        Assert.False(VirtualKeys.IsBlack(a));
        Assert.Equal(VirtualKeys.WhiteKeys(48, 72), VirtualKeys.WhiteKeys(a, b));
        Assert.Equal(127, VirtualKeys.MoveRange(48, 72, 200).Last);
        Assert.Equal((47, 74), VirtualKeys.ZoomRange(48, 72, more: true));
        Assert.Equal((50, 71), VirtualKeys.ZoomRange(48, 72, more: false));
        (int f, int l) = VirtualKeys.ZoomRange(60, 67, more: false);   // never fewer than five white keys
        Assert.True(VirtualKeys.WhiteKeys(f, l) >= 5);
        (int s, int e) = VirtualKeys.SnapRange(0, 127);
        Assert.True(e - s <= 72 + 1);   // at most six octaves
        Assert.Equal(1, VirtualKeys.OctavesFor(100));
        Assert.Equal(2, VirtualKeys.OctavesFor(600));
        Assert.Equal(6, VirtualKeys.OctavesFor(5000));
    }

    [Fact]
    public void The_computer_keys_start_at_the_first_c_shown()
    {
        Assert.Equal(48, VirtualKeys.ComputerKeyPitch('A', 48));
        Assert.Equal(49, VirtualKeys.ComputerKeyPitch('w', 48));
        Assert.Equal(60, VirtualKeys.ComputerKeyPitch('K', 48));
        Assert.Equal(60, VirtualKeys.ComputerKeyPitch('A', 50));   // the first C at or above the first key
        Assert.Null(VirtualKeys.ComputerKeyPitch('Q', 48));
        Assert.Null(VirtualKeys.ComputerKeyPitch('P', 120));   // past 127
    }

    [Fact]
    public void A_take_becomes_notes_in_beats_from_its_first_note()
    {
        // at 120 bpm a beat is half a second; the take starts at the first note on, a held note ends where the take stops
        IReadOnlyList<ToolNote> notes = VirtualKeys.TakeNotes([(1.0, 60, 90), (1.5, 60, 0), (2.0, 64, 80)], 120, 3.0);
        Assert.Equal([new ToolNote(0, 1, 60, 90), new ToolNote(2, 2, 64, 80)], notes);
        Assert.Empty(VirtualKeys.TakeNotes([], 120, 1));
    }

    [Fact]
    public void The_panel_moves_by_octaves_and_plays_and_lets_go_of_a_key_without_a_song()
    {
        RunSta(() =>
        {
            KeyboardWindow window = new(() => null) { OwnSound = (_, _) => Task.CompletedTask };   // no sound device in a test
            Assert.Equal("C3 – C5", window.RangeText);
            window.Octave(1);
            Assert.Equal((60, 84), (window.First, window.Last));
            window.Zoom(true);
            Assert.Equal("B3 – D6", window.RangeText);
            window.NoteOn(62, 100);
            Assert.True(window.IsSounding(62));
            window.NoteOff(62);
            Assert.False(window.IsSounding(62));
            window.Close();
        });
    }

    [Fact]
    public void The_scale_lock_moves_a_key_to_the_nearest_note_of_the_scale_and_a_tie_goes_down()
    {
        bool[] cMajor = VirtualKeys.ScaleSet(0, "major")!;
        Assert.Equal([true, false, true, false, true, true, false, true, false, true, false, true], cMajor);
        Assert.Null(VirtualKeys.ScaleSet(0, "off"));
        Assert.Equal(60, VirtualKeys.SnapToScale(61, cMajor));   // C# lies between C and D: down
        Assert.Equal(64, VirtualKeys.SnapToScale(64, cMajor));
        bool[] aMinorPenta = VirtualKeys.ScaleSet(9, "minor pentatonic")!;   // A C D E G
        Assert.Equal(67, VirtualKeys.SnapToScale(66, aMinorPenta));   // F# is one above F (not in it) and one below G: G
        Assert.Equal(61, VirtualKeys.SnapToScale(61, null));
    }

    [Fact]
    public void A_take_is_put_on_the_grid_and_a_bar_range_of_it_is_kept_from_its_start()
    {
        IReadOnlyList<ToolNote> played = [new(0.1, 0.4, 60, 90), new(4.9, 2.2, 62, 80), new(9.0, 1, 64, 70)];
        IReadOnlyList<ToolNote> snapped = VirtualKeys.Quantize(played, 0.25);
        Assert.Equal([0, 5, 9], snapped.Select(n => n.Start));
        Assert.Equal([0.5, 2.25, 1], snapped.Select(n => n.Length));
        Assert.Same(played, VirtualKeys.Quantize(played, 0));   // Off
        Assert.Equal(3, VirtualKeys.TakeBars(snapped, 4));
        (IReadOnlyList<ToolNote> second, int bars) = VirtualKeys.SelectBars(snapped, 1, 2, 4);
        Assert.Equal(1, bars);
        Assert.Equal([new ToolNote(1, 2.25, 62, 80)], second);   // from bar 2 on, moved to the start of the kept part
        Assert.Equal(2, VirtualKeys.BarAt(99, 100, 3));
        Assert.Equal(0, VirtualKeys.BarAt(-5, 100, 3));
    }

    [Fact]
    public void A_pitch_wheel_message_is_semitones_and_a_bend_moves_smoothly_without_allocating()
    {
        Assert.Equal(0, Ample.Stairway.Playback.LiveBends.FromWheel(8192));
        Assert.Equal(-2, Ample.Stairway.Playback.LiveBends.FromWheel(0));
        Assert.Equal(12, Ample.Stairway.Playback.LiveBends.FromWheel(16384, 12), 2);
        Ample.Audio.Streaming.LiveBend bend = new();
        bend.Begin(256, 48000);
        Assert.False(bend.Active);   // nothing bends: the live notes step as before
        bend.Set(12);
        bend.Begin(256, 48000);
        Assert.True(bend.Active);
        double first = bend.Ratio(255);
        Assert.InRange(first, 1.01, 1.99);   // on its way, not a jump
        for (int i = 0; i < 40; i++) bend.Begin(256, 48000);
        Assert.Equal(2, bend.Ratio(255), 3);   // an octave up
        Ample.Audio.Streaming.BentStepper stepper = default;
        int calls = 0;
        Func<int, int> step = _ => ++calls * 10;
        Ample.Audio.Streaming.BentStepper warm = default;
        warm.Next(2, step, 0);   // the first call is compiled: that may allocate
        calls = 0;
        long before = GC.GetAllocatedBytesForCurrentThread();
        int last = 0;
        for (int i = 0; i < 100; i++) last = stepper.Next(2, step, 0);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(200, calls);   // twice as fast: an octave up
        Assert.Equal(1990, last);
    }

    [Fact]
    public void The_keys_sound_transposed_and_on_the_scale_of_the_bigger_keyboard()
    {
        RunSta(() =>
        {
            List<int> heard = [];
            KeyboardWindow window = new(() => null) { OwnSound = (p, _) => { heard.Add(p); return Task.CompletedTask; } };
            window.TransposeBy(2);
            window.NoteOn(60, 100);
            Assert.Equal([62], heard);
            Assert.True(window.IsSounding(60));   // the key that was pressed is lit
            window.NoteOff(60);
            window.TransposeBy(30);
            Assert.Equal(24, window.Transpose);
            window.Big(true);
            Assert.True(window.IsBig);
            window.Close();
        });
    }
    private static void RunSta(Action body)
    {
        Exception? failure = null;
        Thread thread = new(() =>
        {
            try { body(); }
            catch (Exception exception) { failure = exception; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
    }
}
