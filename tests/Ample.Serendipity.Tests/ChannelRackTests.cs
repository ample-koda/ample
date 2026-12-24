namespace Ample.Serendipity.Tests;

public sealed class ChannelRackTests
{
    [Theory]
    [InlineData("x...", 0, "....")]
    [InlineData("X...", 0, "....")]
    [InlineData("o...", 0, "....")]
    [InlineData("7...", 0, "....")]
    [InlineData("....", 2, "..x.")]
    public void A_click_turns_a_step_on_or_off(string steps, int index, string expected) =>
        Assert.Equal(expected, ChannelRack.Toggle(steps, index, 4));

    [Theory]
    [InlineData(32)]
    [InlineData(16)]   // a grid of one bar keeps the steps behind it
    public void A_step_in_one_bar_leaves_the_other_bars_of_the_pattern(int width)
    {
        const string text = "kick:x...x...x...x...x.......x..x.... snare:....x.......x...";
        Assert.Equal(32, StepPatterns.GridWidth(text, 16));
        Assert.Equal(16, StepPatterns.GridWidth("beat-A", 16));
        (IReadOnlyList<DrumVoice> voices, _, _) = StepPatterns.ParseDrums(text, width);
        Assert.Equal(text, StepPatterns.FormatDrums(voices));
        DrumVoice kick = voices[0] with { Steps = StepPatterns.CycleCell(voices[0].Steps, 1, StepPatterns.DrumCycle, width) };
        Assert.Equal(text.Replace("kick:x...", "kick:xx..", StringComparison.Ordinal), StepPatterns.FormatDrums([kick, voices[1]]));
    }

    [Fact]
    public void A_short_row_is_widened_to_the_bar_before_it_is_set() =>
        Assert.Equal("..x.", ChannelRack.Set("..", 2, 'x', 4));

    [Theory]
    [InlineData('x', true, '8')]
    [InlineData('x', false, '6')]
    [InlineData('X', true, '9')]
    [InlineData('o', false, '2')]
    [InlineData('1', false, '1')]
    public void The_wheel_moves_the_velocity_of_a_hit_one_step(char value, bool up, char expected) =>
        Assert.Equal(expected, ChannelRack.Nudge(value + "...", 0, up, 4)[0]);

    [Fact]
    public void The_wheel_leaves_a_rest_alone() => Assert.Equal("....", ChannelRack.Nudge("....", 1, true, 4));

    [Theory]
    [InlineData('.', 0)]
    [InlineData('o', 3)]
    [InlineData('x', 7)]
    [InlineData('X', 9)]
    [InlineData('5', 5)]
    public void A_step_is_drawn_by_its_velocity(char value, int expected) => Assert.Equal(expected, ChannelRack.Level(value));

    [Theory]
    [InlineData(0, 40, -24, 12, 10)]
    [InlineData(0, -400, -24, 12, -24)]
    [InlineData(10, 400, -24, 12, 12)]
    [InlineData(0, -9, -32, 32, -2)]
    public void A_knob_drag_moves_four_pixels_a_unit_inside_the_limits(int start, double up, int min, int max, int expected) =>
        Assert.Equal(expected, ChannelRack.Drag(start, up, min, max));

    [Theory]
    [InlineData("12%", 12)]
    [InlineData(" 30 % ", 30)]
    [InlineData("90%", 60)]
    [InlineData("", 0)]
    [InlineData("loose", 0)]
    public void The_swing_of_the_block_is_read_without_its_unit(string written, int expected) => Assert.Equal(expected, ChannelRack.SwingOf(written));

    [Fact]
    public void A_painted_row_is_written_through_the_rack_as_one_change()
    {
        WpfThread.Run(() =>
        {
            List<IReadOnlyList<DrumVoice>> written = [];
            ChannelRackView rack = new() { Write = v => written.Add(v) };
            rack.Show([new DrumVoice("kick", "x...", 4), new DrumVoice("hat", "....", 4)], 4, 1);
            System.Reflection.MethodInfo start = typeof(ChannelRackView).GetMethod("StartPaint", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            System.Reflection.MethodInfo end = typeof(ChannelRackView).GetMethod("EndDrag", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            start.Invoke(rack, [1, ChannelRack.Toggle("....", 0, 4), 0]);
            end.Invoke(rack, null);
            IReadOnlyList<DrumVoice> change = Assert.Single(written);
            Assert.Equal("x...", change[1].Steps);
            Assert.Equal("x...", change[0].Steps);
        });
    }

    [Fact]
    public void An_edit_of_a_named_pattern_writes_only_the_patterns_and_leaves_the_main_pattern_alone()
    {
        Dictionary<string, string> values = new() { ["pattern"] = "kick:x... hat:x.x.", ["patterns"] = "fill=kick:x.x. hat:...." };
        List<IReadOnlyList<(string Name, string Value)>> commits = [];
        WpfThread.Run(() =>
        {
            StepEditors.Choose("rack-named", "fill");
            List<DrumVoice> voices = PaintFirstHat(values, commits, "rack-named");
            Assert.Equal("x...", voices[1].Steps);
        });
        (string name, string value) = Assert.Single(Assert.Single(commits));
        Assert.Equal("patterns", name);
        Assert.Contains("fill=", value, StringComparison.Ordinal);
        Assert.Contains("hat:x...", value, StringComparison.Ordinal);
        Assert.DoesNotContain(commits[0], c => c.Name == "pattern");
    }

    [Fact]
    public void An_edit_of_the_main_pattern_writes_the_pattern_and_not_the_named_ones()
    {
        Dictionary<string, string> values = new() { ["pattern"] = "kick:x... hat:....", ["patterns"] = "fill=kick:x.x. hat:...." };
        List<IReadOnlyList<(string Name, string Value)>> commits = [];
        WpfThread.Run(() =>
        {
            StepEditors.Choose("rack-main", DrumPatternSet.Main);
            PaintFirstHat(values, commits, "rack-main");
        });
        (string name, string value) = Assert.Single(Assert.Single(commits));
        Assert.Equal("pattern", name);
        Assert.Contains("hat:x...", value, StringComparison.Ordinal);
    }

    // builds the rack of a drums block, finds its channel rack and paints the first step of the hat row as the mouse does
    private static List<DrumVoice> PaintFirstHat(Dictionary<string, string> values, List<IReadOnlyList<(string Name, string Value)>> commits, string key)
    {
        StepEditorContext context = new(key, n => values.GetValueOrDefault(n, string.Empty), 4, 4, commits.Add);
        System.Windows.FrameworkElement built = StepEditors.Rack(context, () => { }, arrange: false, toggleArrange: () => { });
        ChannelRackView rack = Find<ChannelRackView>(built) ?? throw new InvalidOperationException("no channel rack in the editor");
        List<DrumVoice> voices = [.. rack.Voices];
        int hat = voices.FindIndex(v => v.Name == "hat");
        voices[hat] = voices[hat] with { Steps = ChannelRack.Toggle(voices[hat].Steps, 0, 4) };
        rack.Write!(voices);
        return voices;
    }

    private static T? Find<T>(System.Windows.DependencyObject root) where T : class
    {
        if (root is T found) return found;
        foreach (object child in System.Windows.LogicalTreeHelper.GetChildren(root))
        {
            if (child is System.Windows.DependencyObject d && Find<T>(d) is { } inner) return inner;
        }

        return null;
    }
}
