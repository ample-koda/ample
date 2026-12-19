namespace Ample.Serendipity.Tests;

/// <summary>What the display shows for the state of the playback.</summary>
public sealed class LcdStateTests
{
    private static LcdInfo Info(PlayMode mode = PlayMode.Fuse, bool starting = false, bool playing = true, int total = 12, int built = 12, bool rec = false) =>
        new(mode, starting, playing, total, built, rec);

    [Fact]
    public void In_Pulse_the_digits_show_live_when_only_a_normalize_still_measures_and_the_count_stays()
    {
        // Forever Electric, 2026-12-17: 108 of 109 blocks live, the one left a normalize that only measures; the owner: show it as live
        LcdInfo measuring = new(PlayMode.Pulse, Starting: false, Playing: true, Total: 109, Built: 108, Recording: false, OnlyMeasures: true);
        LcdVisual asLive = LcdStateRules.Map(measuring);
        Assert.False(asLive.DigitsAmber);   // only a normalize still measures: as live as it gets
        Assert.Equal("Plays 108/109", asLive.Words);
        Assert.Contains("Live; a normalize still measures its input", LcdStateRules.Hint(measuring, asLive, "0:12.000"), StringComparison.Ordinal);
        Assert.True(LcdStateRules.Map(measuring with { OnlyMeasures = false }).DigitsAmber);
        Assert.True(LcdStateRules.Map(measuring with { Mode = PlayMode.Fuse }).DigitsAmber);
    }

    [Fact]
    public void A_live_branch_behind_turns_the_digits_red_while_it_plays_and_says_why()
    {
        LcdInfo behind = Info(PlayMode.Pulse) with { Behind = true };
        LcdVisual v = LcdStateRules.Map(behind);
        Assert.True(v.DigitsRed);
        Assert.Contains("Behind: the PC is too slow", LcdStateRules.Hint(behind, v, "0:12.000"), StringComparison.Ordinal);
        Assert.False(LcdStateRules.Map(behind with { Playing = false }).DigitsRed);
        Assert.False(LcdStateRules.Map(Info(PlayMode.Pulse)).DigitsRed);
    }

    [Fact]
    public void The_red_comes_with_a_new_miss_and_stays_two_seconds()
    {
        BehindLight light = new();
        Assert.False(light.Update(40, TimeSpan.FromSeconds(10)));   // the misses of earlier playbacks are no miss now
        Assert.False(light.Update(40, TimeSpan.FromSeconds(11)));
        Assert.True(light.Update(41, TimeSpan.FromSeconds(12)));
        Assert.True(light.Update(41, TimeSpan.FromSeconds(13.9)));
        Assert.False(light.Update(41, TimeSpan.FromSeconds(14)));
        Assert.True(light.Update(45, TimeSpan.FromSeconds(15)));
    }

    [Fact]
    public void Red_digits_take_the_red_of_the_bar()
    {
        WpfThread.Run(() =>
        {
            TransportLcd lcd = new();
            System.Windows.Controls.TextBlock digits = (System.Windows.Controls.TextBlock)lcd.DigitsBox;
            lcd.ShowState(LcdStateRules.Map(Info(PlayMode.Pulse) with { Behind = true }), []);
            Assert.Same(lcd.FindResource("BarRecDot"), digits.Foreground);
            lcd.ShowState(LcdStateRules.Map(Info(PlayMode.Pulse)), []);
            Assert.Same(lcd.FindResource("BarDigits"), digits.Foreground);
        });
    }

    [Fact]
    public void Playing_with_every_block_built_shows_nothing_special()
    {
        LcdVisual v = LcdStateRules.Map(Info());
        Assert.Equal(1, v.DigitsOpacity);
        Assert.False(v.DigitsAmber);
        Assert.Null(v.Pie);
        Assert.False(v.Segments);
        Assert.Equal(string.Empty, v.Words);
    }

    [Fact]
    public void Playing_while_some_blocks_are_not_built_has_amber_digits_and_a_segment_per_block()
    {
        LcdVisual v = LcdStateRules.Map(Info(total: 12, built: 3));
        Assert.True(v.DigitsAmber);
        Assert.True(v.Segments);
        Assert.Null(v.Pie);
        Assert.Equal("Plays 3/12", v.Words);
    }

    [Fact]
    public void Starting_before_anything_plays_dims_the_digits_and_says_how_far_the_build_is()
    {
        LcdVisual v = LcdStateRules.Map(Info(starting: true, playing: false, total: 12, built: 3));
        Assert.Equal(LcdStateRules.DimmedOpacity, v.DigitsOpacity);
        Assert.False(v.DigitsAmber);
        Assert.Equal("Builds 3/12", v.Words);
    }

    [Fact]
    public void A_small_build_is_a_pie_and_a_real_one_is_segments_at_the_threshold()
    {
        LcdVisual small = LcdStateRules.Map(Info(total: LcdStateRules.SmallBuildMaxBlocks, built: 1));
        Assert.Equal(1.0 / LcdStateRules.SmallBuildMaxBlocks, small.Pie);
        Assert.False(small.Segments);
        LcdVisual real = LcdStateRules.Map(Info(total: LcdStateRules.SmallBuildMaxBlocks + 1, built: 1));
        Assert.Null(real.Pie);
        Assert.True(real.Segments);
    }

    [Fact]
    public void Pulse_playing_has_the_live_dot_and_a_recording_has_the_red_dot()
    {
        Assert.True(LcdStateRules.Map(Info(PlayMode.Pulse)).LiveDot);
        Assert.False(LcdStateRules.Map(Info(PlayMode.Fuse)).LiveDot);
        Assert.False(LcdStateRules.Map(Info(PlayMode.Pulse, playing: false)).LiveDot);
        Assert.True(LcdStateRules.Map(Info(rec: true)).RecordDot);
        Assert.False(LcdStateRules.Map(Info()).RecordDot);
    }

    [Fact]
    public void The_hint_names_the_build_the_recording_the_mode_the_time_and_the_mouse()
    {
        LcdInfo info = Info(total: 12, built: 3, rec: true);
        string hint = LcdStateRules.Hint(info, LcdStateRules.Map(info), "0:48.392");
        Assert.Equal("Builds 3 of 12 blocks; plays what is ready · MIDI recording · Fuse · 0:48.392 · drag to seek, click switches the view", hint);
    }
}

/// <summary>The label of a seek drag never covers the digits, the pie or the sub line, also at the longest time.</summary>
public sealed class LcdSeekLabelLayoutTests
{
    [Fact]
    public void The_seek_label_overlaps_neither_the_digits_nor_the_pie_at_9_59_59_999()
    {
        WpfThread.Run(() =>
        {
            TransportLcd lcd = new();
            lcd.ShowPosition((9 * 3600) + (59 * 60) + 59.999);
            lcd.ShowState(LcdStateRules.Map(new LcdInfo(PlayMode.Fuse, false, true, 2, 1, false)), []);   // a small build: the pie shows
            lcd.ShowSeekTarget((9 * 3600) + (59 * 60) + 59.999);
            lcd.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
            lcd.Arrange(new System.Windows.Rect(lcd.DesiredSize));
            lcd.UpdateLayout();
            Assert.Equal("9:59:59.999", lcd.PositionText);
            System.Windows.Rect Box(System.Windows.FrameworkElement e) =>
                e.TransformToAncestor(lcd).TransformBounds(new System.Windows.Rect(0, 0, e.ActualWidth, e.ActualHeight));
            System.Windows.Rect label = Box(lcd.SeekLabelBox), digits = Box(lcd.DigitsBox), pie = Box(lcd.PieBox), sub = Box(lcd.SubBox);
            Assert.True(label.Width > 0);
            Assert.False(label.IntersectsWith(Shrunk(digits)), $"label {label} digits {digits}");
            Assert.False(label.IntersectsWith(pie), $"label {label} pie {pie}");
            Assert.Equal(System.Windows.Visibility.Hidden, lcd.SubBox.Visibility);   // the label stands where the sub line is
            Assert.True(label.Width <= sub.Width + 1);
        });
    }

    // the text box of the digits has line-height slack below the glyphs: compare with the glyph rows only
    private static System.Windows.Rect Shrunk(System.Windows.Rect r) => new(r.X, r.Y, r.Width, Math.Max(0, r.Height - 3));
}

/// <summary>The hint of a disabled control comes from a wrapper, which gets the mouse events the control does not.</summary>
public sealed class DisabledHintTests
{
    [Fact]
    public void A_wrapper_around_a_disabled_button_carries_the_hint_of_the_panel()
    {
        WpfThread.Run(() =>
        {
            System.Windows.Controls.Primitives.ToggleButton rec = new() { IsEnabled = false };
            System.Windows.Controls.Border host = new() { Child = rec };
            Hint.SetText(host, TransportRules.RecordHint(false));
            Assert.Equal("Rec: needs Fuse playback", Hint.Find(rec));   // from the button up to the wrapper
            HintPanel panel = new();
            panel.ShowFor(host);
            Assert.Equal("Rec: needs Fuse playback", panel.ShownText);
            Hint.SetText(host, TransportRules.RecordHint(true));
            Assert.Equal("Rec: records live notes into a new clip", Hint.Find(host));
        });
    }
}
