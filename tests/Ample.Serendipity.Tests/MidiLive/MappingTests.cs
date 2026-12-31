using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Ample.Serendipity.Controls;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity.Tests.MidiLive;

/// <summary>M25 UX, contract part 9: what a mapping says and does, the two scopes, undo, and the panel. A clock of the test, no device, no window.</summary>
[Collection("Studio settings (process-wide AMPLE_STUDIO_SETTINGS)")]   // with the tests of the window: the mappings are process-wide
public sealed class MappingTests
{
    private static readonly LearnTarget Cutoff = new("filter", "cutoff");
    private static readonly LearnTarget Mix = new("verb", "mix");

    // a clean slate with a clock of its own; what was there comes back
    private static void Check(Action<Rig> body) => WpfThread.Run(() =>
    {
        (Func<long> now, Action<string>? save, Action<string>? run) = (KnobLearn.Now, KnobLearn.Save, KnobLearn.RunCommand);
        Func<string, string>? device = KnobLearn.DeviceOf;
        Action? ensure = KnobLearn.EnsureMidiOn;
        SongKnobs? song = KnobLearn.Song;
        (Func<bool>? isOn, Func<bool>? has, Func<string?, string, string?>? names) = (KnobLearn.MidiIsOn, KnobLearn.HasDevice, KnobLearn.NameOf);
        Rig rig = new();
        try
        {
            KnobLearn.DropKnobs();
            (KnobLearn.MidiIsOn, KnobLearn.HasDevice, KnobLearn.NameOf, KnobLearn.EnsureMidiOn) = (null, null, null, null);
            KnobLearn.Song = null;   // a main window of a check before this one leaves its song here
            KnobLearn.Now = () => rig.Ms;
            KnobLearn.DeviceOf = port => port;
            KnobLearn.Save = text => rig.Saved = text;
            KnobLearn.RunCommand = rig.Ran.Add;
            KnobLearn.Use(null);
            KnobLearn.UseGlobal(null, text => rig.SavedGlobal = text);
            KnobLearn.UseDevices([]);
            body(rig);
        }
        finally
        {
            (KnobLearn.Now, KnobLearn.Save, KnobLearn.RunCommand, KnobLearn.DeviceOf) = (now, save, run, device);
            (KnobLearn.MidiIsOn, KnobLearn.HasDevice, KnobLearn.NameOf, KnobLearn.EnsureMidiOn) = (isOn, has, names, ensure);
            KnobLearn.UseGlobal(null, null);
            KnobLearn.UseDevices([]);
            KnobLearn.Use(null);
            KnobLearn.Song = song;
        }
    });

    [Fact]
    public void Learning_writes_once_the_kind_is_known_and_undo_puts_back_everything_the_old_mapping_said() => Check(rig =>
    {
        KnobLearn.Use("""{"1:21":{"block":"verb","name":"mix","takeover":"scale","min":0.25,"max":0.75,"invert":true,"colour":"red"}}""");
        string before = KnobLearn.State.Serialize();
        Knob knob = rig.Knob(Cutoff);
        KnobLearn.Learn(Cutoff);
        Assert.Equal("MIDI Learn", knob.LearnState);
        KnobLearn.Controller(1, 21, 40);
        Assert.Equal((LearnPhase.Conflict, "In use"), (KnobLearn.Flow.Phase, knob.LearnState));
        Assert.Equal(Mix, KnobLearn.State.Lookup(1, 21));   // nothing is lost before a yes
        KnobLearn.Replace();
        Assert.Equal(Cutoff, KnobLearn.State.Lookup(1, 21));
        Assert.True(knob.IsMapped);
        Assert.True(KnobLearn.Undo());
        Assert.Equal(before, KnobLearn.State.Serialize());
        Assert.Equal(before, rig.Saved);
        Assert.False(knob.IsMapped);
        Assert.False(KnobLearn.Undo());
    });

    [Fact]
    public void A_knob_that_was_touched_once_is_mapped_after_600_ms() => Check(rig =>
    {
        KnobLearn.Learn(Cutoff);
        KnobLearn.Controller(1, 21, 40);
        rig.Ms = 599;
        KnobLearn.Tick();
        Assert.Empty(KnobLearn.State.Mappings);
        rig.Ms = 600;
        KnobLearn.Tick();
        Assert.Equal(Cutoff, KnobLearn.State.Lookup(1, 21));
    });

    [Fact]
    public void An_action_is_kept_with_the_person_and_a_project_mapping_of_the_same_control_counts_first() => Check(rig =>
    {
        LearnTarget play = LearnTarget.For("play")!, stop = LearnTarget.For("stop")!;
        KnobLearn.Learn(play);
        KnobLearn.Hear(Note(36, 100));
        Assert.Empty(rig.Ran);   // the press that taught it does not run it
        Assert.Equal("""{"n:1:36":{"command":"play","device":"pads"}}""", rig.SavedGlobal);
        Assert.Empty(KnobLearn.State.Mappings);
        KnobLearn.Hear(Note(36, 0));
        KnobLearn.Hear(Note(36, 100));
        Assert.Equal(["play"], rig.Ran);
        KnobLearn.State.Put("n:1:36", new MidiMapping(stop));
        KnobLearn.Hear(Note(36, 0));
        KnobLearn.Hear(Note(36, 100));
        Assert.Equal(["play", "stop"], rig.Ran);
    });

    [Fact]
    public void A_momentary_button_holds_play_while_it_is_down() => Check(rig =>
    {
        KnobLearn.Global.Put("n:1:36", new MidiMapping(LearnTarget.For("play")!) { Press = ButtonPress.Momentary });
        KnobLearn.Hear(Note(36, 100));
        Assert.Equal(["play"], rig.Ran);
        KnobLearn.Hear(Note(36, 0));
        Assert.Equal(["play", "stop"], rig.Ran);
    });

    [Fact]
    public void A_range_and_an_inverted_knob_reach_exactly_their_ends() => Check(rig =>
    {
        // 0 to 200: a quarter is 50, three quarters is 150
        Knob knob = rig.Knob(Cutoff);
        KnobMode jump = new(KnobEncoding.Absolute, KnobTakeover.Direct);
        KnobLearn.State.Put("1:21", new MidiMapping(Cutoff) { Mode = jump, Min = 0.25, Max = 0.75 });
        KnobLearn.Controller(1, 21, 0);
        Assert.Equal(50, knob.Value);
        KnobLearn.Controller(1, 21, 127);
        Assert.Equal(150, knob.Value);
        KnobLearn.State.Put("1:21", new MidiMapping(Cutoff) { Mode = jump, Min = 0.25, Max = 0.75, Invert = true });
        KnobLearn.Controller(1, 21, 0);
        Assert.Equal(150, knob.Value);
        KnobLearn.Controller(1, 21, 127);
        Assert.Equal(50, knob.Value);
    });

    [Fact]
    public void A_pad_on_a_parameter_goes_between_the_ends_of_its_range() => Check(rig =>
    {
        Knob knob = rig.Knob(Cutoff);
        KnobLearn.State.Put("n:1:36", new MidiMapping(Cutoff) { Max = 0.5 });
        foreach (double value in new[] { 100.0, 0, 100 })   // it stands at 0; half of 200 is 100
        {
            KnobLearn.Hear(Note(36, 90));
            KnobLearn.Hear(Note(36, 0));
            Assert.Equal(value, knob.Value);
        }

        KnobLearn.State.Put("n:1:36", new MidiMapping(Cutoff) { Max = 0.5, Press = ButtonPress.Momentary });
        KnobLearn.Hear(Note(36, 90));
        Assert.Equal(100, knob.Value);
        KnobLearn.Hear(Note(36, 0));
        Assert.Equal(0, knob.Value);
    });

    [Fact]
    public void The_release_of_a_pad_that_was_held_is_never_a_yes() => Check(rig =>
    {
        KnobLearn.State.Put("n:1:36", new MidiMapping(Mix));
        KnobLearn.Learn(Cutoff);
        KnobLearn.Hear(Note(36, 0));   // held when learning began
        Assert.Equal(LearnPhase.Waiting, KnobLearn.Flow.Phase);
        KnobLearn.Hear(Note(36, 100));
        rig.Ms = 5000;
        KnobLearn.Hear(Note(36, 0));
        Assert.Equal(LearnPhase.Conflict, KnobLearn.Flow.Phase);
        rig.Ms = 6000;
        KnobLearn.Hear(Note(36, 100));
        Assert.Equal(Cutoff, KnobLearn.State.Find("n:1:36")!.Target);
    });

    [Fact]
    public void Two_controls_turn_one_parameter() => Check(rig =>
    {
        Knob knob = rig.Knob(Cutoff);
        KnobMode jump = new(KnobEncoding.Absolute, KnobTakeover.Direct);
        KnobLearn.State.Put("1:21", new MidiMapping(Cutoff) { Mode = jump });
        KnobLearn.State.Put("1:22", new MidiMapping(Cutoff) { Mode = jump });
        KnobLearn.Controller(1, 21, 127);
        Assert.Equal(200, knob.Value);
        KnobLearn.Controller(1, 22, 0);
        Assert.Equal(0, knob.Value);
    });

    [Fact]
    public void The_driver_gives_only_what_is_mapped_and_the_release_of_a_note_only_with_its_press() => Check(rig =>
    {
        Assert.False(KnobLearn.Wants(Note(40, 100)));   // music: it sounds
        KnobLearn.Learn(Cutoff);
        Assert.False(KnobLearn.Wants(Note(40, 0)));   // held when learning began: its release goes to the sound, or it hangs
        Assert.True(KnobLearn.Wants(Note(41, 100)));
        KnobLearn.Cancel();
        Assert.True(KnobLearn.Wants(Note(41, 0)));
        Assert.False(KnobLearn.Wants(Note(41, 0)));
        KnobLearn.Learn(Cutoff);
        Assert.False(KnobLearn.Wants(new LiveMidiMessage("keys", LiveMidiKind.Control, 1, 64, 127, 0)));   // the sustain pedal is music
        Assert.True(KnobLearn.Wants(new LiveMidiMessage("keys", LiveMidiKind.Control, 1, 21, 127, 0)));
    });

    [Fact]
    public void A_mapping_of_a_device_leaves_another_one_alone_while_its_own_is_there() => Check(rig =>
    {
        KnobLearn.Use("""{"1:21":{"block":"filter","name":"cutoff","device":"A"}}""");
        static LiveMidiMessage Turned(string port) => new(port, LiveMidiKind.Control, 1, 21, 10, 0);
        Assert.True(KnobLearn.Wants(Turned("B")));   // A is not there: any device will do
        KnobLearn.UseDevices(["A", "B"]);
        Assert.False(KnobLearn.Wants(Turned("B")));
        Assert.True(KnobLearn.Wants(Turned("A")));
    });

    [Theory]
    [InlineData("\"min\":0.8,\"max\":0.2")]
    [InlineData("\"min\":-1")]
    [InlineData("\"max\":7")]
    [InlineData("\"min\":\"a\"")]
    [InlineData("\"press\":\"twice\",\"invert\":\"yes\",\"device\":7")]
    public void A_field_that_cannot_be_is_the_default(string fields)
    {
        KnobLearnState state = new();
        state.Load("{\"1:21\":{\"block\":\"a\",\"name\":\"x\"," + fields + "}}");
        Assert.Equal("""{"1:21":{"block":"a","name":"x"}}""", state.Serialize());
    }

    [Fact]
    public void Every_field_reads_back_also_the_ones_of_a_later_version()
    {
        const string text = """
            {"1:21":{"block":"a","name":"x","device":"Mini","min":0.25,"max":0.5,"invert":true,"press":"momentary","later":"red","much":2.5},
             "n:10:36":{"command":"play"},"1:22":{"block":"a","name":"y","press":"toggle"},"2:7":{"chosen":3},"n:1:200":{"command":"play"},"n:0:3":{"command":"play"},"2:8":{"chosen":9}}
            """;
        KnobLearnState state = new();
        state.Load(text);
        Assert.Equal(["1:21", "n:10:36", "1:22", "2:7"], state.Mappings.Keys);
        JsonObject expected = JsonNode.Parse(text)!.AsObject();
        foreach (string key in new[] { "n:1:200", "n:0:3", "2:8" }) expected.Remove(key);
        Assert.True(JsonNode.DeepEquals(expected, JsonNode.Parse(state.Serialize())));
    }

    [Fact]
    public void A_mapping_goes_to_the_other_scope_only_when_it_is_no_part_of_the_song() => Check(rig =>
    {
        KnobLearn.State.Put("1:21", new MidiMapping(Cutoff));
        KnobLearn.State.Put("1:22", new MidiMapping(LearnTarget.For("play")!));
        Assert.NotNull(KnobLearn.Move(LearnScope.Project, "1:21"));
        Assert.Null(KnobLearn.Move(LearnScope.Project, "1:22"));
        Assert.Equal(["1:21"], KnobLearn.State.Mappings.Keys);
        Assert.Equal(["1:22"], KnobLearn.Global.Mappings.Keys);
        KnobLearn.Undo();
        Assert.Equal(2, KnobLearn.State.Mappings.Count);
        Assert.Empty(KnobLearn.Global.Mappings);
    });

    [Fact]
    public void L_on_a_mapped_knob_opens_its_mapping_and_removes_nothing() => Check(rig =>
    {
        Action<LearnTarget>? was = KnobLearn.OpenMapping;
        try
        {
            List<LearnTarget> opened = [];
            KnobLearn.OpenMapping = opened.Add;
            KnobLearn.State.Put("1:21", new MidiMapping(Cutoff));
            KnobLearn.Ask(Cutoff);
            Assert.Equal([Cutoff], opened);
            Assert.Single(KnobLearn.State.Mappings);
            KnobLearn.Ask(Mix);
            Assert.Equal(LearnPhase.Waiting, KnobLearn.Flow.Phase);
            KnobLearn.Ask(Mix);
            Assert.Equal(LearnPhase.Cancelled, KnobLearn.Flow.Phase);
        }
        finally
        {
            KnobLearn.OpenMapping = was;
        }
    });

    [Fact]
    public void The_menu_of_a_knob_has_learn_and_only_a_mapped_one_has_edit_and_remove() => Check(rig =>
    {
        ContextMenu menu = LearnMenu.For(Cutoff);
        string[] Items() => [.. menu.Items.OfType<MenuItem>().Select(i => (string)i.Header)];
        Assert.Equal(["MIDI Learn"], Items());
        KnobLearn.State.Put("1:21", new MidiMapping(Cutoff));
        KnobLearn.State.Put("1:22", new MidiMapping(Cutoff));
        LearnMenu.Fill(menu, Cutoff);
        Assert.Equal(["MIDI Learn another control", "Edit mapping…", "Remove 2 mappings"], Items());
    });

    // the lines of a control (value, automation, copy) and MIDI Learn behind them, in one menu, whichever was put on first; another target later is learned by the same menu
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_knob_has_one_menu_with_its_own_lines_and_MIDI_Learn_behind_them(bool learnFirst) => Check(rig =>
    {
        foreach (FrameworkElement control in new FrameworkElement[] { new Knob("Cutoff", 0.5, 0, 1, string.Empty, 2), new Slider { Maximum = 1 } })
        {
            void Learn(LearnTarget target)
            {
                if (control is Knob knob) KnobLearn.Attach(knob, target);
                else KnobLearn.Attach(control, target, new LearnValue(() => 0, _ => { }, () => { }));
            }

            if (learnFirst) Learn(Cutoff);
            ControlMenu.Attach(control, () => new ControlFacts("Cutoff", () => "0.5", () => 0.5, _ => { }) { Min = 0, Max = 1, Default = 0 });
            if (!learnFirst) Learn(Cutoff);
            ContextMenu menu = control.ContextMenu!;
            menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
            string[] items = [.. menu.Items.OfType<MenuItem>().Select(i => (string)i.Header)];
            Assert.Equal("Cutoff: 0.5", items[0]);
            Assert.Contains("Copy value", items);
            Assert.Equal("MIDI Learn", items[^1]);
            Assert.Single(items, "MIDI Learn");
            Learn(Mix);
            Assert.Same(menu, control.ContextMenu);
            KnobLearn.State.Put("1:21", new MidiMapping(Mix));
            menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
            Assert.Equal("Remove mapping", menu.Items.OfType<MenuItem>().Last().Header);   // the menu asks for the target of now
            KnobLearn.State.Remove("1:21");
        }
    });

    [Fact]
    public void A_knob_of_a_device_on_a_parameter_takes_two_clicks() => Check(rig =>
    {
        // the walk of the audit: right click the knob (one), MIDI Learn (two), turn the control
        Knob knob = rig.Knob(Cutoff);
        LearnMenu.Fill(knob.ContextMenu, Cutoff);
        ((MenuItem)knob.ContextMenu.Items[0]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        for (int value = 10; value <= 13; value++) KnobLearn.Controller(1, 21, value);
        Assert.Equal(LearnPhase.Assigned, KnobLearn.Flow.Phase);
        Assert.Equal("CC 21 turns cutoff of filter.", KnobLearn.Flow.Text);
        Assert.Equal(0, knob.Value);   // it is picked up: no jump
        for (int value = 13; value >= 0; value--) KnobLearn.Controller(1, 21, value);
        KnobLearn.Controller(1, 21, 127);
        Assert.Equal(200, knob.Value);
    });

    [Fact]
    public void The_panel_lists_both_scopes_removes_with_a_way_back_and_asks_before_all_of_them_go() => Check(rig =>
    {
        KnobLearn.Use("""{"1:21":{"block":"filter","name":"cutoff","device":"Mini","min":0.5}}""");
        KnobLearn.Global.Put("n:1:36", new MidiMapping(LearnTarget.For("play")!));
        MappingsPanel panel = new(new MappingsHost());
        panel.Opened();
        try
        {
            Assert.Equal(
                [("CC 21", "Mini (Not connected)", "cutoff of filter", "50 to 100 %", "Project"), ("note C2", "Any", "Play", "Toggle", "Global")],
                panel.Rows.Select(r => (r.Control, r.Device, r.Does, r.Range, r.Kept)));
            panel.Choose(Cutoff);
            panel.RemoveChosen();
            Assert.Equal("Mapping of CC 21 removed.", panel.MessageText);
            Assert.Single(panel.Rows);
            KnobLearn.Undo();
            Assert.Equal(2, panel.Rows.Count);
            panel.AskRemoveAll(LearnScope.Project);
            Assert.Equal("Remove 1 mapping of this project?", panel.Question);
            Assert.Equal(2, panel.Rows.Count);
        }
        finally
        {
            panel.Closed();
        }
    });

    // Pins: the question stood there with the old number after a mapping was removed, and beside MIDI Learn
    [Theory]
    [InlineData("a row is removed")]
    [InlineData("a global row is removed")]
    [InlineData("MIDI Learn starts")]
    [InlineData("a knob is picked")]
    [InlineData("undo")]
    [InlineData("another project")]
    [InlineData("a range")]
    public void The_question_before_all_mappings_go_closes_when_the_list_changes(string what) => Check(rig =>
    {
        const string two = """{"1:21":{"block":"filter","name":"cutoff"},"1:22":{"block":"filter","name":"resonance"}}""";
        KnobLearn.Use(two);
        KnobLearn.Global.Put("n:1:36", new MidiMapping(LearnTarget.For("play")!));
        MappingsPanel panel = new(new MappingsHost());
        panel.Opened();
        try
        {
            if (what == "undo") KnobLearn.Remove([(LearnScope.Project, "1:22")]);
            panel.AskRemoveAll(LearnScope.Project);
            Assert.Equal(what == "undo" ? "Remove 1 mapping of this project?" : "Remove 2 mappings of this project?", panel.Question);
            KnobLearn.UseDevices(["Mini"]);   // no change of the list: the question stays
            Assert.NotEmpty(panel.Question);
            if (what == "a row is removed") KnobLearn.Remove([(LearnScope.Project, "1:22")]);
            else if (what == "a global row is removed") KnobLearn.Remove([(LearnScope.Global, "n:1:36")]);
            else if (what == "MIDI Learn starts") KnobLearn.Learn(Mix);
            else if (what == "a knob is picked") KnobLearn.Pick(true);
            else if (what == "undo") Assert.True(KnobLearn.Undo());
            else if (what == "another project") KnobLearn.Use("""{"1:21":{"block":"filter","name":"cutoff"}}""");
            else KnobLearn.Change(LearnScope.Project, "1:21", KnobLearn.State.Find("1:21")! with { Min = 0.5 });
            Assert.Empty(panel.Question);
        }
        finally
        {
            panel.Closed();
        }
    });

    [Fact]
    public void Remove_all_takes_no_more_than_the_number_it_named() => Check(rig =>
    {
        KnobLearn.Use("""{"1:21":{"block":"filter","name":"cutoff"},"1:22":{"block":"filter","name":"resonance"}}""");
        MappingsPanel panel = new(new MappingsHost());
        panel.AskRemoveAll(LearnScope.Project);
        Assert.Equal("Remove 2 mappings of this project?", panel.Question);
        KnobLearn.State.Put("1:23", new MidiMapping(Mix));   // it came without a word
        KnobLearn.State.Put("1:22", new MidiMapping(Mix));
        Button yes = Below<Button>(panel).Single(b => System.Windows.Automation.AutomationProperties.GetName(b) == "Remove");
        yes.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Assert.Equal(["1:22", "1:23"], KnobLearn.State.Mappings.Keys.Order());
    });

    // Pins: Presets stood higher than Map an action
    [Theory]
    [InlineData(360)]
    [InlineData(480)]
    [InlineData(900)]
    public void The_buttons_above_the_list_are_level(double width) => Check(rig =>
    {
        MappingsPanel panel = Placed(width);
        double Middle(string name)
        {
            Button button = Below<Button>(panel).Single(b => System.Windows.Automation.AutomationProperties.GetName(b) == name);
            return button.TranslatePoint(new Point(0, button.ActualHeight / 2), panel).Y;
        }

        Assert.Equal(Middle("Map an action"), Middle("Presets"), 1.0);
        Assert.Equal(Middle("Map an action"), Middle("More"), 1.0);
    });

    // Pins: Knob type and Takeover began left of Works as in a narrow panel
    [Theory]
    [InlineData(360)]
    [InlineData(480)]
    [InlineData(900)]
    public void The_fields_of_a_mapping_have_one_left_edge(double width) => Check(rig =>
    {
        MappingsPanel panel = Placed(width);
        List<(double Row, double Edge)> starts = [.. Below<FieldRow>(panel).Where(f => f.TranslatePoint(default, panel).X < 9)
            .Select(f => (f.TranslatePoint(default, panel).Y, f.Children[^1].TranslatePoint(default, panel).X))];
        Assert.True(starts.Count >= 3, $"{starts.Count} lines of fields");
        Assert.All(starts, s => Assert.Equal(starts[0].Edge, s.Edge, 1.0));
        int laid = 0;
        panel.LayoutUpdated += (_, _) => laid++;
        for (int i = 0; i < 20; i++) System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
        Assert.InRange(laid, 0, 5);   // the layout comes to rest: it once went on without end
    });

    private static MappingsPanel Placed(double width)
    {
        KnobLearn.Use("""{"1:21":{"block":"filter","name":"cutoff"}}""");
        MappingsPanel panel = new(new MappingsHost());
        panel.Choose(Cutoff);
        for (int i = 0; i < 2; i++)   // the height of the buttons follows the first line once that is placed
        {
            panel.Measure(new Size(width, 520));
            panel.Arrange(new Rect(0, 0, width, 520));
            panel.UpdateLayout();
        }

        return panel;
    }

    private static IEnumerable<T> Below<T>(DependencyObject of) =>
        LogicalTreeHelper.GetChildren(of).OfType<DependencyObject>().SelectMany(c => Below<T>(c).Concat(c is T found ? [found] : []));

    [Fact]
    public void A_switch_of_any_control_is_switched_by_every_press_and_written_at_once() => Check(rig =>
    {
        double place = 0;
        int written = 0;
        Button mute = new() { ToolTip = "Mute", ContextMenu = new ContextMenu() };
        mute.ContextMenu.Items.Add(new MenuItem { Header = "Rename" });
        LearnTarget target = new("mixer", "kick.mute");
        KnobLearn.Attach(mute, target, new LearnValue(() => place, p => place = p, () => written++) { IsSwitch = true });
        Assert.Equal(["Rename", "MIDI Learn"], mute.ContextMenu.Items.OfType<MenuItem>().Select(i => (string)i.Header));   // its own menu stays
        KnobLearn.Learn(target);
        KnobLearn.Controller(1, 50, 127);
        Assert.Equal(ButtonPress.Toggle, KnobLearn.State.Find("1:50")!.Press);
        Assert.Equal("CC 50 switches kick.mute of mixer.", KnobLearn.Says);
        Assert.Equal((0.0, 0), (place, written));   // the press that taught it does nothing
        foreach (double after in new[] { 1.0, 0 })
        {
            KnobLearn.Controller(1, 50, 0);
            KnobLearn.Controller(1, 50, 127);
            Assert.Equal(after, place);
        }

        Assert.Equal(2, written);
        Assert.Equal("Mute; CC 50", (string)mute.ToolTip);
    });

    [Fact]
    public void A_fader_moves_at_once_is_written_once_and_a_refusal_is_said_once() => Check(rig =>
    {
        double place = 0;
        int written = 0;
        string? why = null;
        List<string> said = [];
        Border fader = new();
        LearnTarget target = new("mixer", "kick.gain");
        KnobLearn.Attach(fader, target, new LearnValue(() => place, p => place = p, () => written++) { Refused = () => why, Range = new ParameterRange(-60, 0, "dB", 1, false) });
        KnobLearn.State.Put("1:7", new MidiMapping(target) { Mode = new KnobMode(KnobEncoding.Absolute, KnobTakeover.Direct), Max = 0.5 });
        KnobLearn.Controller(1, 7, 64);
        KnobLearn.Controller(1, 7, 127);
        Assert.Equal((0.5, 0), (place, written));
        Assert.Equal("-30 dB", KnobLearn.ValueOf(target));
        ((ControlSpot)LearnSpot.Of(fader)!).Land();
        ((ControlSpot)LearnSpot.Of(fader)!).Land();
        Assert.Equal(1, written);
        KnobLearn.Said += said.Add;
        try
        {
            why = "The song is read only.";
            for (int value = 0; value < 5; value++) Assert.Equal(0, KnobLearn.Controller(1, 7, value));
        }
        finally
        {
            KnobLearn.Said -= said.Add;
        }

        Assert.Equal(["The song is read only."], said);
        Assert.Equal(0.5, place);
    });

    [Fact]
    public void The_L_key_belongs_to_a_control_that_can_be_learned_and_to_nothing_else() => Check(rig =>
    {
        Knob knob = rig.Knob(Cutoff);
        Assert.True(KnobLearn.OwnsKey(knob, Key.L, ModifierKeys.None));
        Assert.False(KnobLearn.OwnsKey(knob, Key.L, ModifierKeys.Control));
        Assert.False(KnobLearn.OwnsKey(knob, Key.K, ModifierKeys.None));
        Assert.False(KnobLearn.OwnsKey(new Button(), Key.L, ModifierKeys.None));
        Assert.False(KnobLearn.OwnsKey(null, Key.L, ModifierKeys.None));
    });

    [Fact]
    public void Without_a_device_learning_says_so_and_goes_on_when_one_comes() => Check(rig =>
    {
        bool on = false, there = false;
        (KnobLearn.MidiIsOn, KnobLearn.HasDevice) = (() => on, () => there);
        LearnLine line = new();
        KnobLearn.Learn(Cutoff);
        line.Refresh();
        Assert.Equal("MIDI in is off.", line.Text);
        on = true;
        line.Refresh();
        Assert.Equal("No MIDI device is connected.", line.Text);
        there = true;
        line.Refresh();
        Assert.Equal("Turn a knob or press a button for cutoff of filter. Esc cancels.", line.Text);
        KnobLearn.Cancel();
        there = false;
        line.Refresh();
        Assert.Equal("Cancelled.", line.Text);   // nothing waits, so no device is needed
    });

    [Fact]
    public void A_note_of_one_device_does_not_let_go_of_the_note_of_another() => Check(rig =>
    {
        LiveMidiMessage Of(string port, LiveMidiKind kind) => new(port, kind, 1, 36, kind == LiveMidiKind.NoteOn ? 100 : 0, 0);
        KnobLearn.State.Put("n:1:36", new MidiMapping(Cutoff));
        KnobLearn.Use(KnobLearn.State.Serialize());   // the thread of a driver knows it from here on
        Assert.True(KnobLearn.Wants(Of("pads", LiveMidiKind.NoteOn)));
        Assert.False(KnobLearn.Wants(Of("keys", LiveMidiKind.NoteOff)));   // the keyboard struck it before the mapping was there
        Assert.True(KnobLearn.Wants(Of("pads", LiveMidiKind.NoteOff)));
    });

    [Fact]
    public void The_list_names_a_control_as_its_device_does_and_its_fields_follow_what_it_works_as() => Check(rig =>
    {
        KnobLearn.NameOf = (device, key) => device == "Mini" && key == "1:21" ? "Knob 1" : null;
        KnobLearn.Use("""{"1:21":{"block":"filter","name":"cutoff","device":"Mini"}}""");
        MappingsPanel panel = new(new MappingsHost());
        panel.Opened();
        try
        {
            Assert.Equal("Knob 1 (CC 21)", Assert.Single(panel.Rows).Control);
            panel.Choose(Cutoff);
            Assert.NotNull(panel.Field("Knob type"));
            Choose(panel, 1);
            Assert.Null(panel.Field("Knob type"));
            Assert.Null(panel.Field("Invert"));
            Assert.Equal("Changed.", panel.MessageText);
            Choose(panel, 2);
            Assert.NotNull(panel.Field("Invert"));
            KnobLearn.Undo();
            Assert.Equal(ButtonPress.Toggle, KnobLearn.State.Find("1:21")!.Press);
        }
        finally
        {
            panel.Closed();
        }

        static void Choose(MappingsPanel panel, int at) =>
            ((SegmentedChoice)panel.Field("Works as")!).Children.OfType<System.Windows.Controls.Primitives.ToggleButton>().ElementAt(at).IsChecked = true;
    });

    [Fact]
    public void A_jog_wheel_has_no_absolute_and_a_removed_mapping_of_Perform_names_the_place_of_its_undo() => Check(rig =>
    {
        List<OtherMapping> others = [];
        others.Add(new OtherMapping("Perform", "CC 60", "Deck", "Jog A", others.Clear) { Encoding = KnobEncoding.Relative64, SetEncoding = _ => { }, StepsOnly = true });
        MappingsPanel panel = new(new MappingsHost { Others = () => [.. others] });
        DataTable table = Parts(panel).OfType<DataTable>().Single();
        table.SelectedItem = panel.Rows[0];
        Assert.Equal(["Relative (64)", "Relative (two's complement)", "Relative (sign bit)"], ((ComboBox)panel.Field("Knob type")!).Items.Cast<string>());
        panel.RemoveChosen();
        Assert.Equal("Mapping of CC 60 removed. Undo is in Perform.", panel.MessageText);
        Assert.Empty(panel.Rows);

        static IEnumerable<DependencyObject> Parts(DependencyObject of) =>
            LogicalTreeHelper.GetChildren(of).OfType<DependencyObject>().SelectMany(c => Parts(c).Prepend(c));
    });

    [Fact]
    public void A_preset_holds_a_knob_of_the_chosen_block_and_a_controller_that_toggles() => Check(rig =>
    {
        Dictionary<string, MidiMapping> made = new()
        {
            ["1:21"] = new(LearnTarget.OfChosen(3)!) { Max = 0.5 },
            ["1:22"] = new(Cutoff) { Press = ButtonPress.Toggle },
            ["n:1:36"] = new(LearnTarget.For("pluginKeys")!),
        };
        MappingsPanel panel = new(new MappingsHost());
        panel.UsePreset(MidiPresets.Write(new MappingPreset("p", string.Empty, [.. made.Select(m => MappingsPanel.PresetOf(m.Key, m.Value))])));
        Assert.Equal("Loaded 3 mappings.", panel.MessageText);
        Assert.Equal((3, 0.5), (KnobLearn.Global.Find("1:21")!.Target.Chosen, KnobLearn.Global.Find("1:21")!.Max));
        Assert.Equal(ButtonPress.Toggle, KnobLearn.State.Find("1:22")!.Press);
        Assert.Equal("Plugins on the keys", KnobLearn.Global.Find("n:1:36")!.Target.Label);
        KnobLearn.Hear(Note(36, 100));
        Assert.Equal(["pluginKeys"], rig.Ran);
    });

    [Fact]
    public void A_preset_that_does_not_fit_says_that_the_list_is_full() => Check(rig =>
    {
        for (int i = 0; i < KnobLearnState.MaxBindings - 1; i++) KnobLearn.State.Put(ControlKeys.Cc(1 + (i / 128), i % 128), new MidiMapping(Mix));
        Assert.Equal(511, KnobLearn.State.Mappings.Count);
        MappingsPanel panel = new(new MappingsHost());
        panel.UsePreset("""
            {"format":"ample-midi-mappings","version":1,"name":"p","device":"","mappings":[
              {"control":"16:1","block":"filter","name":"cutoff"},{"control":"16:2","block":"filter","name":"cutoff"},{"control":"16:3","block":"filter","name":"cutoff"}]}
            """);
        Assert.Equal("Loaded 1 of 3 mappings; the list is full.", panel.MessageText);
    });

    [Fact]
    public void A_preset_says_what_it_left_out_and_for_which_device_it_was_made() => Check(rig =>
    {
        MappingsPanel panel = new(new MappingsHost());
        panel.UsePreset("""
            {"format":"ample-midi-mappings","version":1,"name":"p","device":"Mini","mappings":[
              {"control":"1:21","block":"filter","name":"cutoff"},{"control":"1:22","block":"verb","name":"mix"},{"control":"99:1","block":"a","name":"b"}]}
            """);
        Assert.Equal("Loaded 2 of 3 mappings; 1 was not valid. Made for Mini.", panel.MessageText);
        Assert.Equal(2, KnobLearn.State.Mappings.Count);
        KnobLearn.Undo();
        Assert.Empty(KnobLearn.State.Mappings);
        panel.UsePreset(new string(' ', (64 * 1024) + 1));
        Assert.Equal("The preset is larger than 64 KB.", panel.MessageText);
    });

    [Fact]
    public async Task The_range_in_the_list_has_the_unit_of_the_block_of_the_song()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-range-" + Guid.NewGuid().ToString("N")[..8]);
        const string text = "composition \"k\" { ample 3  tempo 120  master-seed 1 }\n\nclick a at 1 for 1 {\n}\n\nfilter tone {\n  cutoff 900 Hz\n  from a.audio -> in\n}\n";
        using (StudioSession session = await StudioSession.OpenAsync(folder, StudioSession.FindAmpleRoot()))
        {
            Check(rig =>
            {
                SongKnobs? was = KnobLearn.Song;
                SongDocument doc = new(session, Path.Combine(folder, "range.amplet"), text);
                try
                {
                    WpfThread.PumpUntil(() => doc.Parsed is not null, 0, 60_000);
                    KnobLearn.Song = new SongKnobs(() => doc);
                    MappingRow Row(MidiMapping mapping) => MappingRow.Of(LearnScope.Project, "1:21", mapping);
                    Assert.Equal(("20 to 20000 Hz", "900 Hz"), (Row(new MidiMapping(new LearnTarget("tone", "cutoff"))).Range, Row(new MidiMapping(new LearnTarget("tone", "cutoff"))).Value));
                    Assert.Equal("0 to 100 %", Row(new MidiMapping(new LearnTarget("gone", "cutoff"))).Range);   // a block that is not there: its values are not known
                }
                finally
                {
                    KnobLearn.Song = was;
                    doc.Close();
                }
            });
        }

        TestFolders.DeleteWhenFree(folder);
    }

    // encoder 2 of a Launchkey, learned for the cutoff of a filter whose panel is closed: it turns that, and the display hears what it became
    [Fact]
    public async Task An_encoder_that_was_learned_turns_its_parameter_and_says_where_it_is()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-encoder-" + Guid.NewGuid().ToString("N")[..8]);
        const string text = "composition \"k\" { ample 3  tempo 120  master-seed 1 }\n\nclick a at 1 for 1 {\n}\n\nfilter tone {\n  cutoff 900 Hz\n  from a.audio -> in\n}\n";
        using (StudioSession session = await StudioSession.OpenAsync(folder, StudioSession.FindAmpleRoot()))
        {
            Check(rig =>
            {
                SongKnobs? was = KnobLearn.Song;
                SongDocument doc = new(session, Path.Combine(folder, "encoder.amplet"), text);
                List<(string Key, int Value)> turned = [];
                void Heard(string key, int value) => turned.Add((key, value));
                KnobLearn.Turned += Heard;
                try
                {
                    WpfThread.PumpUntil(() => doc.Parsed is not null, 0, 60_000);
                    KnobLearn.Song = new SongKnobs(() => doc);
                    Assert.Null(KnobLearn.KnobOf("16:22"));
                    KnobLearn.State.Put("16:22", new MidiMapping(new LearnTarget("tone", "cutoff")));
                    LaunchkeyKnob knob = KnobLearn.KnobOf("16:22")!;
                    Assert.Equal(("tone", "cutoff", "900 Hz"), (knob.Title, knob.Name, knob.Text));
                    Assert.Equal(0.551, knob.Norm, 3);   // 20 to 20000 Hz: log(45) / log(1000)
                    KnobLearn.Controller(16, 22, 70);   // where the device was put: 0.551 of 127
                    KnobLearn.Controller(16, 22, 80);
                    Assert.Equal(("16:22", 80), turned[^1]);
                    Assert.Equal(80 / 127.0, KnobLearn.KnobOf("16:22")!.Norm, 2);
                    Assert.NotEqual("900 Hz", KnobLearn.KnobOf("16:22")!.Text);
                }
                finally
                {
                    KnobLearn.Turned -= Heard;
                    KnobLearn.Song = was;
                    doc.Close();
                }
            });
        }

        TestFolders.DeleteWhenFree(folder);
    }

    [Fact]
    public void What_belongs_together_stands_on_one_line_of_the_details() => Check(rig =>
    {
        KnobLearn.Global.Put("1:21", new MidiMapping(LearnTarget.OfChosen(3)!));
        MappingsPanel panel = new(new MappingsHost());
        panel.Choose(LearnTarget.OfChosen(3)!);
        string[] Line(string field) => [.. ((WrapPanel)((FieldRow)((FrameworkElement)panel.Field(field)!).Parent).Parent).Children.OfType<FieldRow>().Select(f => ((TextBlock)f.Children[0]).Text)];
        Assert.Equal(["Works as", "Knob type", "Takeover"], Line("Works as"));
        Assert.Equal(["Range", "Invert"], Line("Range"));
        Assert.Equal(["Device", "Scope", "MIDI message"], Line("Device"));
    });

    [Fact]
    public async Task A_mapped_parameter_turns_with_its_panel_closed_and_is_one_step_of_undo()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-mapping-" + Guid.NewGuid().ToString("N")[..8]);
        const string text = "composition \"k\" { ample 3  tempo 120  master-seed 1 }\n\nclick a at 1 for 1 {\n}\n\nreverb room {\n  mix 0\n  from a.audio -> in\n}\n";
        using (StudioSession session = await StudioSession.OpenAsync(folder, StudioSession.FindAmpleRoot()))
        {
            WpfThread.Run(() =>
            {
                SongDocument doc = new(session, Path.Combine(folder, "map.amplet"), text);
                WpfThread.PumpUntil(() => doc.Parsed is not null, 0, 60_000);
                SongKnobs knobs = new(() => doc);
                LearnTarget mix = new("room", "mix");
                Assert.Equal((0.0, 100.0), (knobs.Range(mix)!.Min, knobs.Range(mix)!.Max));
                Assert.True(knobs.Turn(mix, 0.3));
                Assert.True(knobs.Turn(mix, 0.5));
                Assert.Equal(text, doc.Text);   // nothing is written while it turns
                Assert.Equal(0.5, knobs.Place(mix));
                knobs.Land();
                Assert.Contains("mix 50", doc.Text, StringComparison.Ordinal);
                doc.Undo();
                Assert.Equal(text, doc.Text);
                Assert.False(knobs.Turn(new LearnTarget("gone", "mix"), 0.5));
                doc.Close();
            });
        }

        TestFolders.DeleteWhenFree(folder);
    }

    private static LiveMidiMessage Note(int pitch, int velocity) => new("pads", velocity > 0 ? LiveMidiKind.NoteOn : LiveMidiKind.NoteOff, 1, pitch, velocity, 0);

    private sealed class Rig
    {
        private readonly List<Knob> alive = [];   // the learning knows its knobs only as long as somebody holds them

        public long Ms { get; set; }

        public string Saved { get; set; } = string.Empty;

        public string SavedGlobal { get; set; } = string.Empty;

        public List<string> Ran { get; } = [];

        public Knob Knob(LearnTarget target)
        {
            Knob knob = new("Cutoff", 0, 0, 200, string.Empty, 0);
            KnobLearn.Attach(knob, target);
            alive.Add(knob);
            return knob;
        }
    }
}
