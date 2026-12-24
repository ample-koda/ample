using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Ample.Serendipity.Controls;

namespace Ample.Serendipity.Tests;

/// <summary>The shared controls of the MIDI panels (plan/midi/M25-ux-contract.md): what they say, what they refuse and what they raise.</summary>
public sealed class PanelControlsTests
{
    private const string Probe = "Agjpqy ÉÅ Stage Piano";

    [Fact]
    public void Every_status_has_a_word_of_its_own_and_a_colour_that_exists() => WpfThread.Run(() =>
    {
        DeviceStatus[] all = Enum.GetValues<DeviceStatus>();
        Assert.Equal(all.Length, all.Select(s => StatusWords.Of(s)).Distinct().Count());
        StatusMark mark = new(Probe);
        foreach (DeviceStatus status in all)
        {
            Assert.IsAssignableFrom<Brush>(Application.Current.Resources[StatusWords.BrushOf(status)]);
            mark.Status = status;
            Assert.Equal(Probe + ", " + StatusWords.Of(status), AutomationProperties.GetName(mark));
        }

        mark.Status = DeviceStatus.Active;
        Assert.Equal("Receiving", mark.Word);
        mark.Sending = true;
        Assert.Equal("Sending", mark.Word);
        mark.ShowWord = false;
        Assert.Equal("Sending", mark.ToolTip);   // without the word the sign still says it
    });

    [Fact]
    public void Every_status_draws_another_shape() => WpfThread.Run(() =>
    {
        // the colour is taken away: only the pixels that are drawn count
        HashSet<string> shapes = [];
        foreach (DeviceStatus status in Enum.GetValues<DeviceStatus>())
        {
            StatusMark mark = new(Probe) { Status = status, ShowWord = false };
            mark.Measure(new Size(200, 40));
            mark.Arrange(new Rect(0, 0, 24, 24));
            mark.UpdateLayout();
            System.Windows.Media.Imaging.RenderTargetBitmap picture = new(96, 96, 384, 384, PixelFormats.Pbgra32);
            picture.Render(mark);
            byte[] pixels = new byte[96 * 96 * 4];
            picture.CopyPixels(pixels, 96 * 4, 0);
            string shape = string.Concat(Enumerable.Range(0, 96 * 96).Select(i => pixels[(i * 4) + 3] > 127 ? '#' : '.'));
            Assert.Contains('#', shape);
            Assert.True(shapes.Add(shape), status + " looks like another status");
        }
    });

    [Fact]
    public void A_section_opens_its_advanced_choices_in_place() => WpfThread.Run(() =>
    {
        TextBlock hidden = new();
        SectionHead head = new("Display", hidden);
        List<bool> said = [];
        head.OpenChanged += said.Add;
        Assert.Equal(Visibility.Collapsed, hidden.Visibility);
        head.IsOpen = true;
        Assert.Equal(Visibility.Visible, hidden.Visibility);
        head.IsOpen = false;
        Assert.Equal(Visibility.Collapsed, hidden.Visibility);
        Assert.Equal([true, false], said);
        SectionHead plain = new("Notes") { IsOpen = true };
        Assert.False(plain.IsOpen);
    });

    [Fact]
    public void A_row_gives_its_control_the_name_of_its_label_and_keeps_one_it_has() => WpfThread.Run(() =>
    {
        ComboBox bare = new(), named = new();
        AutomationProperties.SetName(named, "Clock source");
        _ = new FieldRow("Channel", bare);
        _ = new FieldRow("Clock", named);
        Assert.Equal("Channel", AutomationProperties.GetName(bare));
        Assert.Equal("Clock source", AutomationProperties.GetName(named));
    });

    [Theory]
    [InlineData("12", 12.0, "12 ms")]
    [InlineData("12 ms", 12.0, "12 ms")]
    [InlineData("200", 200.0, "200 ms")]
    public void A_value_with_or_without_its_unit_is_written(string typed, double value, string shown) => WpfThread.Run(() =>
    {
        UnitField field = new("Delay", new UnitRange(-200, 200, "ms"), 0);
        List<double> written = [];
        field.Changed += written.Add;
        Type(field, typed);
        Assert.Equal([value], written);
        Assert.Equal((value, shown), (field.Value, field.Text));
        Assert.Null(field.Error);
    });

    [Theory]
    [InlineData("201")]
    [InlineData("-201")]
    [InlineData("soon")]
    [InlineData("12 Hz")]
    public void A_wrong_value_is_refused_with_a_reason_and_writes_nothing(string typed) => WpfThread.Run(() =>
    {
        UnitField field = new("Delay", new UnitRange(-200, 200, "ms"), 5);
        field.Changed += _ => Assert.Fail("a wrong value was written");
        Type(field, typed);
        Assert.False(string.IsNullOrEmpty(field.Error));
        Assert.Equal(5, field.Value);
    });

    [Fact]
    public void A_value_from_the_code_is_held_to_the_range_and_raises_nothing() => WpfThread.Run(() =>
    {
        UnitField field = new("Swing", new UnitRange(0, 75, "%"), double.NaN);
        field.Changed += _ => Assert.Fail("only the person changes a value");
        Assert.Equal(0, field.Value);
        field.Value = 900;
        Assert.Equal(75, field.Value);
        field.Value = double.PositiveInfinity;
        Assert.Equal(0, field.Value);
    });

    [Fact]
    public void One_segment_is_on_and_only_the_person_raises_it() => WpfThread.Run(() =>
    {
        SegmentedChoice use = new("Use", [new Segment("Plays notes"), new Segment("Controls only"), new Segment("Off")], 0);
        List<int> chosen = [];
        use.Chosen += chosen.Add;
        use.SelectedIndex = 2;
        Assert.Equal((2, 0), (use.SelectedIndex, chosen.Count));
        ((RadioButton)use.Children[1]).IsChecked = true;
        Assert.Equal([1], chosen);
        Assert.Equal(1, use.SelectedIndex);
        Assert.Equal("Use: Controls only", AutomationProperties.GetName(use.Children[1]));
    });

    [Fact]
    public void A_state_button_says_its_state_in_words() => WpfThread.Run(() =>
    {
        StateButton record = new("Record", StateGlyph.Record) { IsPrimary = true };
        (record.Text, record.Glyph, record.IsLit) = ("Stop 0:07", StateGlyph.Stop, true);
        Assert.Equal("Stop 0:07", AutomationProperties.GetName(record));
        Assert.Equal("on", AutomationProperties.GetItemStatus(record));
        foreach (StateGlyph glyph in Enum.GetValues<StateGlyph>()) record.Glyph = glyph;   // every drawing can be read
    });

    // the button of the message, not its cross
    private static Button ActOf(InlineMessage message) => message.Children.OfType<Button>().Single(b => AutomationProperties.GetName(b) != "Close the message");

    [Fact]
    public void A_message_runs_its_act_once_and_goes_first() => WpfThread.Run(() =>
    {
        InlineMessage message = new();
        Assert.Equal(string.Empty, message.Text);
        int runs = 0;
        string during = "?";
        message.Show(MessageKind.Error, "Stage Piano is in use by another program.", "Try again", () =>
        {
            runs++;
            during = message.Text;
        });
        Assert.StartsWith("Error: ", AutomationProperties.GetName(message), StringComparison.Ordinal);
        Button act = ActOf(message);
        Press(act);
        Press(act);
        Assert.Equal((1, string.Empty), (runs, during));
        message.Show(MessageKind.Info, "No MIDI device.");
        Assert.Equal(Visibility.Collapsed, act.Visibility);
    });

    [Fact]
    public void The_act_of_a_message_can_say_the_next_one() => WpfThread.Run(() =>
    {
        InlineMessage message = new();
        message.Show(MessageKind.Warning, "First.", "Go", () => message.Show(MessageKind.Done, "Second."));
        Press(ActOf(message));
        Assert.Equal("Second.", message.Text);
    });

    [Theory]
    [InlineData(2000)]
    [InlineData(260)]
    public void The_button_of_a_message_stands_right_after_its_words(double width) => WpfThread.Run(() =>
    {
        InlineMessage message = new();
        message.Show(MessageKind.Warning, "This take was played for another song. New song is shown.", "Keep in New song", () => { });
        StackPanel panel = new() { Width = width, Children = { message } };
        panel.Measure(new Size(width, 400));
        panel.Arrange(new Rect(0, 0, width, 400));
        panel.UpdateLayout();
        Button act = ActOf(message);
        TextBlock words = message.Children.OfType<TextBlock>().Last();
        double end = words.TranslatePoint(new Point(words.ActualWidth, 0), panel).X, from = act.TranslatePoint(new Point(0, 0), panel).X;
        Assert.InRange(from - end, 0, 24);
        Assert.True(from + act.ActualWidth <= width + 0.5, $"the button ends at {from + act.ActualWidth}");
    });

    [Fact]
    public void A_table_keeps_widths_that_are_widths() => WpfThread.Run(() =>
    {
        DataTable table = new("Messages");
        table.AddColumn("Time", "Time", 70, number: true);
        table.AddColumn("Device", "Device", 140);
        table.UseWidths([double.NaN, 5, 300]);
        Assert.Equal([70, DataTable.SmallestColumn], table.Widths());
    });

    [Fact]
    public void The_pads_of_the_Launchkey_lie_as_its_guide_draws_them()
    {
        PadLayout mini = PadLayout.LaunchkeyMini37;
        Assert.Equal(16, mini.Notes.Distinct().Count());
        // the lower row 36 to 39 and 44 to 47, the upper row 40 to 43 and 48 to 51
        foreach ((int note, int row, int column) in new[] { (36, 1, 0), (39, 1, 3), (44, 1, 4), (47, 1, 7), (40, 0, 0), (43, 0, 3), (48, 0, 4), (51, 0, 7) })
        {
            Assert.Equal((row, column), mini.Places[mini.PadOf(note)]);
        }

        Assert.Equal(-1, mini.PadOf(60));
        Assert.Throws<ArgumentException>(() => PadLayout.TwoByEight("x", "x", [36, 37]));
    }

    [Fact]
    public void The_arrow_keys_go_to_the_pad_that_lies_there() => WpfThread.Run(() =>
    {
        PadGrid grid = new(PadLayout.Generic);
        Assert.Equal(1, grid.Beside(0, Key.Right));
        Assert.Equal(8, grid.Beside(0, Key.Up));   // pad 9 lies above pad 1
        Assert.Equal(0, grid.Beside(8, Key.Down));
        Assert.Equal(0, grid.Beside(0, Key.Left));
        Assert.Equal(7, grid.Beside(7, Key.Right));
        Assert.Equal(7, grid.Beside(2, Key.End));
    });

    [Fact]
    public void A_pad_says_its_place_what_it_plays_and_its_state() => WpfThread.Run(() =>
    {
        PadGrid grid = new(PadLayout.Generic);
        grid.SetFace(2, new PadFace("snare", PadFaceState.Silent, 0xFF0000, Own: true));
        grid.SetFace(99, new PadFace("nothing"));   // no such pad
        Button pad = grid.Children.OfType<Button>().ElementAt(2);
        Assert.Equal("Pad 3, snare, no sound", AutomationProperties.GetName(pad));
        PadFaceState[] stated = [PadFaceState.Silent, PadFaceState.Waiting, PadFaceState.Playing, PadFaceState.Recording];
        Assert.Equal(stated.Length, stated.Select(s => new PadFace("x", s).Sign()).Where(s => s.Length > 0).Distinct().Count());
        List<int> picked = [];
        grid.Picked += picked.Add;
        grid.Selected = 5;
        Press(pad);
        Assert.Equal([2], picked);
        Assert.Equal(2, grid.Selected);
        grid.Hit(2, 900);
        Assert.Equal(127, grid.LitOf(2));
        grid.Press(2, 0);
        Assert.Equal(1, grid.LitOf(2));   // a pad that is held stays lit
        grid.Release(2);
        Assert.Equal(0, grid.LitOf(2));
    });

    [Fact]
    public void Learning_says_what_to_do_in_each_phase_and_what_a_control_holds() => WpfThread.Run(() =>
    {
        LearnPrompt prompt = new();
        List<string> raised = [];
        prompt.Cancel += () => raised.Add("cancel");
        prompt.Replace += () => raised.Add("replace");
        prompt.Undo += () => raised.Add("undo");
        Button act = ActOf((InlineMessage)prompt.Content);
        prompt.Show(LearnPhase.Waiting, "cutoff");
        Assert.Equal("Turn a knob or press a button for cutoff. Esc cancels.", prompt.Text);
        Press(act);
        prompt.Show(LearnPhase.Conflict, "cutoff", "Knob 1", "resonance");
        Assert.Contains("resonance", prompt.Text, StringComparison.Ordinal);
        Press(act);
        prompt.Show(LearnPhase.Assigned, "cutoff", "Knob 1");
        Press(act);
        Assert.Equal(["cancel", "replace", "undo"], raised);
        prompt.Show(LearnPhase.Idle, string.Empty);
        Assert.Equal(string.Empty, prompt.Text);
    });

    [Fact]
    public void No_text_of_a_control_is_cut_off_at_the_size_it_asks_for() => WpfThread.Run(() =>
    {
        InlineMessage message = new();
        message.Show(MessageKind.Warning, Probe, Probe, () => { });
        PadGrid pads = new(PadLayout.Generic);
        foreach (UIElement control in new UIElement[]
        {
            new StatusMark(Probe) { Status = DeviceStatus.Busy }, new SectionHead(Probe, new TextBlock { Text = Probe }), new FieldRow(Probe, new CheckBox()),
            new SegmentedChoice("Use", [new Segment(Probe), new Segment("Off")], 0), new StateButton(Probe, StateGlyph.Capture), message, pads,
        })
        {
            control.Measure(new Size(900, double.PositiveInfinity));
            control.Arrange(new Rect(control.DesiredSize));
            control.UpdateLayout();
            // without a window nothing is "visible": what was laid out has a width
            List<TextBlock> texts = [.. TextsIn(control).Where(t => t.Text.Length > 0 && t.ActualWidth > 0)];
            Assert.NotEmpty(texts);
            foreach (TextBlock text in texts)
            {
                TextBlock free = new() { Text = text.Text, FontSize = text.FontSize, FontFamily = text.FontFamily, FontWeight = text.FontWeight };
                free.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Assert.True(text.ActualHeight >= free.DesiredSize.Height - 0.5, $"{control.GetType().Name}: '{text.Text}' is lower than its letters");
            }
        }
    });

    private static IEnumerable<TextBlock> TextsIn(DependencyObject from)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(from); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(from, i);
            if (child is TextBlock text) yield return text;
            foreach (TextBlock deeper in TextsIn(child)) yield return deeper;
        }
    }

    private static void Type(UnitField field, string text) =>
        ((IValueProvider)UIElementAutomationPeer.CreatePeerForElement(field).GetPattern(PatternInterface.Value)).SetValue(text);

    private static void Press(Button button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
}
