using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Threading;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The fader knob of a bus and a mixer in the native mixer (after #2174): it writes <c>fader 42.19 %</c> through the mixer's write, a wheel turn is one write,
/// a reset writes the default, the hover text gives the level from the build's rule, and a curve or a control makes it read-only.
/// </summary>
public sealed class MixerFaderKnobTests
{
    private const string Song = """
        composition "t" { ample 1  tempo 100  master-seed 5 }

        midi-clip c at 1 for 2 {
          notes "1:0:1:60:100"
        }

        synth a {
          from c.notes -> notes
        }

        synth b {
          from c.notes -> notes
        }

        bus drums {
          gain -3 dB
          fader 80 %
          fader-curve nectar
          from a.audio -> audio1
        }

        mixer mix {
          from drums.audio -> audio1
          from b.audio -> audio2
        }

        master master {
          from mix.audio -> audio
        }
        """;

    private static readonly SpecData Spec = SpecRoot.At(StudioSession.FindAmpleRoot()).LoadSpecData();

    private static void OnSta(Action body)
    {
        Exception? failure = null;
        WpfThread.Run(() =>
        {
            try { body(); }
            catch (Exception exception) { failure = exception; }
        });
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
    }

    private static (MixerView Mixer, List<(string Block, string Name, string Value)> Raised) Shown(string song)
    {
        MixerView mixer = new();
        mixer.Show(Parser.Parse(song, Spec));
        List<(string, string, string)> raised = [];
        mixer.ParameterChanged += (block, name, value) => raised.Add((block, name, value));
        return (mixer, raised);
    }

    private static void Pump(int ms)
    {
        DispatcherFrame frame = new();
        DispatcherTimer t = new(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(ms) };
        t.Tick += (_, _) => { t.Stop(); frame.Continue = false; };
        t.Start();
        Dispatcher.PushFrame(frame);
    }

    [Theory]
    [InlineData(4219, "nectar", "Fader 42.19 %: -15.14 dB, nectar")]   // 54 of 128
    [InlineData(4219, "linear", "Fader 42.19 %: -7.50 dB, linear")]
    [InlineData(4219, null, "Fader 42.19 %: -7.50 dB, linear")]       // not written: linear, the template's default
    [InlineData(10000, "nectar", "Fader 100 %: 0.00 dB, nectar")]
    [InlineData(5000, "linear", "Fader 50 %: -6.02 dB, linear")]
    [InlineData(0, "nectar", "Fader 0 %: -inf dB, nectar")]
    public void The_hover_text_gives_the_level_of_the_builds_fader_rule(int knob, string? curve, string tip) =>
        Assert.Equal(tip, MixerFaderKnob.Tip(knob, curve, null));

    [Theory]
    [InlineData("42.19 %", 4219)]
    [InlineData("\"80 %\"", 8000)]
    [InlineData("150 %", 10000)]
    [InlineData(null, 10000)]
    public void The_knob_reads_the_written_percent(string? text, int knob) => Assert.Equal(knob, MixerFaderKnob.Read(text));

    [Fact]
    public void The_bus_and_the_mixer_each_have_a_fader_knob_and_the_lanes_keep_their_order() => OnSta(() =>
    {
        (MixerView mixer, _) = Shown(Song);
        Assert.Equal(["drums fader", "mix fader"], mixer.FaderStates.Select(f => f.Name));
        Assert.Equal(8000, mixer.FaderStates[0].Knob);
        Assert.Equal(10000, mixer.FaderStates[1].Knob);   // not written: 100 %
        Assert.Equal("Fader 80 %: " + MixerFaderKnob.Db(8000, "nectar").ToString("0.00", CultureInfo.InvariantCulture) + " dB, nectar", mixer.FaderStates[0].Tip);
        Assert.Equal(4, mixer.StripStates.Count);   // a · drums 1, the bus, drums · mix 1, b · mix 2: the mixer's own strip has no gain, mute or solo
    });

    [Fact]
    public void The_knob_writes_the_percent_and_the_write_changes_only_the_number() => OnSta(() =>
    {
        (MixerView mixer, List<(string Block, string Name, string Value)> raised) = Shown(Song);
        mixer.SetFaderValue(0, 4219);
        Assert.Equal([("drums", "fader", "42.19 %")], raised);

        // the same write the song does with it (SongDocument.SetParameter): only "80" becomes "42.19", the rest of the text stays
        AmpleDocument doc = Parser.Parse(Song, Spec);
        (string? after, string? error) = BlockGraph.WithParameter(doc, Song, "drums", "fader", raised[0].Value, Spec);
        Assert.Null(error);
        Assert.Contains("  fader 42.19 %\n", after!.Replace("\r\n", "\n", StringComparison.Ordinal), StringComparison.Ordinal);
        (int start, int length, string insert) = ChangedSpan.Of(Song, after);
        Assert.Equal((Song.IndexOf("fader 80", StringComparison.Ordinal) + 6, 2, "42.19"), (start, length, insert));
    });

    [Fact]
    public void A_mixer_without_a_fader_line_gets_one_and_a_reset_writes_the_default() => OnSta(() =>
    {
        (MixerView mixer, List<(string Block, string Name, string Value)> raised) = Shown(Song);
        mixer.SetFaderValue(1, 4219);
        mixer.ResetFader(1);
        mixer.ResetFader(1);   // already at 100 %: nothing
        Assert.Equal([("mix", "fader", "42.19 %"), ("mix", "fader", "100 %")], raised);
        mixer.ResetFader(0);
        Assert.Equal(("drums", "fader", "100 %"), raised[^1]);

        (string? after, _) = BlockGraph.WithParameter(Parser.Parse(Song, Spec), Song, "mix", "fader", "42.19 %", Spec);
        Assert.Single(Parser.Parse(after!, Spec).Blocks.Single(b => b.Name == "mix").Parameters, p => p.Name == "fader" && p.Value.Trim() == "42.19 %");
    });

    [Fact]
    public void The_accessible_copy_has_a_fader_slider_that_writes_through_the_same_path() => OnSta(() =>
    {
        (MixerView mixer, List<(string Block, string Name, string Value)> raised) = Shown(Song);
        MixerAccessibility access = new(mixer);
        System.Windows.Controls.Slider[] knobs = [.. access.Children.OfType<System.Windows.Controls.StackPanel>()
            .SelectMany(g => g.Children.OfType<System.Windows.Controls.Slider>()).Where(s => (string)s.Tag == "fader")];
        Assert.Equal(["drums fader", "mix fader"], knobs.Select(System.Windows.Automation.AutomationProperties.GetName));
        Assert.Equal(80, knobs[0].Value);
        knobs[0].Value = 42.19;
        Assert.Equal([("drums", "fader", "42.19 %")], raised);
    });

    [Fact]
    public void A_turn_of_the_wheel_over_the_knob_is_one_write_after_the_last_notch() => OnSta(() =>
    {
        (MixerView mixer, List<(string Block, string Name, string Value)> raised) = Shown(Song);
        for (int i = 0; i < 3; i++) mixer.TurnFader(0, 120, fine: false);
        mixer.TurnFader(0, -120, fine: true);
        Assert.Empty(raised);
        Assert.Equal(8290, mixer.FaderStates[0].Knob);   // 80 + 3 x 1 - 0.1
        WpfThread.PumpUntil(() => raised.Count > 0, 0);   // 400 ms after the last notch, later on a busy machine
        Pump(500);   // and no second write
        Assert.Equal([("drums", "fader", "82.9 %")], raised);
    });

    [Theory]
    [InlineData("fader auto(1:100, 2:0)", "curve")]
    [InlineData("fader 80 %\n  from sweep.level -> fader", "control")]
    public void A_moving_fader_is_read_only(string line, string moving) => OnSta(() =>
    {
        string song = Song.Replace("  fader 80 %", "  " + line, StringComparison.Ordinal)
            .Replace("master master {", "curve sweep {\n  value auto(1:0, 2:100)\n}\n\nmaster master {", StringComparison.Ordinal);
        (MixerView mixer, List<(string Block, string Name, string Value)> raised) = Shown(song);
        Assert.Equal(moving, mixer.FaderStates[0].Moving);
        Assert.Equal("Fader: " + moving + ", nectar", mixer.FaderStates[0].Tip);
        mixer.SetFaderValue(0, 4219);
        mixer.ResetFader(0);
        mixer.TurnFader(0, 120, fine: false);
        mixer.FlushWheel();
        Assert.Empty(raised);
        Assert.Null(mixer.FaderStates[1].Moving);   // the mixer's knob still turns
    });

    [Fact]
    public void A_bus_gain_curve_is_never_replaced_by_the_dB_fader() => OnSta(() =>
    {
        (MixerView mixer, List<(string Block, string Name, string Value)> raised) = Shown(Song.Replace("gain -3 dB", "gain auto(1:0, 2:-12)", StringComparison.Ordinal));
        int bus = mixer.StripStates.ToList().FindIndex(s => !s.CanPan && s.Name.StartsWith("drums", StringComparison.Ordinal));
        mixer.SetStripValue(bus, "gain", -6);
        Assert.Empty(raised);
    });

    // ---------- Escape during a drag (VM check of #2179) ----------

    // the window's key path as MainWindow.GlobalKeys has it: Escape is the global stop, unless DragEscape gives it to the drag
    private static void Escape(System.Windows.Window win, System.Windows.UIElement target, Func<bool> stop)
    {
        System.Windows.PresentationSource source = System.Windows.PresentationSource.FromVisual(win)!;
        System.Windows.Input.KeyEventArgs preview = new(System.Windows.Input.Keyboard.PrimaryDevice, source, 0, System.Windows.Input.Key.Escape)
        {
            RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent,
        };
        System.Windows.Input.KeyEventHandler global = (_, e) =>
        {
            // Windows gives the mouse capture only to a window of an interactive desktop; the test session of the VM has none and refuses it, while the drag itself goes on
            System.Windows.IInputElement? captured = System.Windows.Input.Mouse.Captured ?? (!Environment.UserInteractive && target is MixerView { Dragging: true } ? target : null);
            if (DragEscape.Route(e.Key, captured, stop)) e.Handled = true;
        };
        win.PreviewKeyDown += global;
        try
        {
            target.RaiseEvent(preview);
            if (!preview.Handled)
            {
                target.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, source, 0, System.Windows.Input.Key.Escape)
                {
                    RoutedEvent = System.Windows.Input.Keyboard.KeyDownEvent,
                });
            }
        }
        finally
        {
            win.PreviewKeyDown -= global;
        }
    }

    [Fact]
    public void Escape_with_a_list_open_closes_the_list_and_is_not_the_global_stop() => OnSta(() =>
    {
        System.Windows.Controls.ComboBox list = new() { Items = { "one", "two" }, SelectedIndex = 0, Width = 120 };
        System.Windows.Window win = new() { Content = list, SizeToContent = System.Windows.SizeToContent.WidthAndHeight, ShowActivated = false };
        win.Show();
        try
        {
            win.UpdateLayout();
            int stops = 0;
            bool Stop() { stops++; return true; }
            list.IsDropDownOpen = true;
            Assert.True(list.IsDropDownOpen);
            Assert.False(DragEscape.Route(System.Windows.Input.Key.Escape, list, Stop));
            Assert.Equal(0, stops);
            Assert.True(DragEscape.Route(System.Windows.Input.Key.F5, list, Stop));   // other keys go on as before
            list.IsDropDownOpen = false;
            Assert.True(DragEscape.Route(System.Windows.Input.Key.Escape, list, Stop));
            Assert.Equal(2, stops);
            Assert.False(DragEscape.Route(System.Windows.Input.Key.Escape, new System.Windows.Controls.Menu(), Stop));
        }
        finally
        {
            win.Close();
        }
    });

    [Theory]
    [InlineData("knob", 88 + 22, 54)]   // the Fader knob of the bus strip (second strip)
    [InlineData("pan", 4 + 22, 54)]     // the pan knob of the first lane
    [InlineData("gain", 4 + 22, 149)]   // the cap of the first lane's dB fader at 0 dB (view 400 px high)
    public void Escape_during_a_drag_takes_it_back_and_is_not_the_global_stop(string what, double x, double y) => OnSta(() =>
    {
        (MixerView mixer, List<(string Block, string Name, string Value)> raised) = Shown(Song);
        mixer.Width = 800;
        mixer.Height = 400;
        System.Windows.Window win = new() { Content = mixer, SizeToContent = System.Windows.SizeToContent.WidthAndHeight, ShowActivated = false };
        win.Show();
        try
        {
            win.UpdateLayout();
            int stops = 0;
            string Value() => what switch
            {
                "knob" => mixer.FaderStates[0].Knob.ToString(CultureInfo.InvariantCulture),
                "pan" => mixer.StripStates[0].Pan.ToString(CultureInfo.InvariantCulture),
                _ => mixer.StripStates[0].Gain.ToString(CultureInfo.InvariantCulture),
            };
            string before = Value();
            Assert.True(mixer.Press(new System.Windows.Point(x, y), 1));
            mixer.DragTo(new System.Windows.Point(x, y - 30), fine: false);
            Assert.True(mixer.Dragging, "no drag began");
            Assert.NotEqual(before, Value());
            // the mixer holds the mouse; only a session without an interactive desktop (a service or ssh session, as on the test VM) may refuse the capture
            if (Environment.UserInteractive) Assert.Same(mixer, System.Windows.Input.Mouse.Captured);
            else Assert.True(System.Windows.Input.Mouse.Captured is null || ReferenceEquals(mixer, System.Windows.Input.Mouse.Captured));

            Escape(win, mixer, () => { stops++; return true; });
            Assert.Equal(0, stops);   // the drag took the key: no global stop
            Assert.False(mixer.Dragging);
            Assert.Equal(before, Value());
            Assert.Empty(raised);   // nothing is written

            Escape(win, mixer, () => { stops++; return true; });   // no drag: Escape is the global stop again
            Assert.Equal(1, stops);
        }
        finally
        {
            win.Close();
        }
    });

    // the VM picture of #2179: the value box of a send knob was cut off (Height 72 under a knob that draws 86 px)
    [Fact]
    public void A_send_knob_under_the_mixer_is_as_high_as_it_draws() => OnSta(() =>
    {
        AmpleDocument doc = Parser.Parse(Song, Spec);
        MixerView mixer = new() { Height = 300, Spec = Spec };
        MixerFxRow fx = new(mixer);
        System.Windows.Controls.DockPanel panel = new() { Width = 640 };
        System.Windows.Controls.DockPanel.SetDock(mixer, System.Windows.Controls.Dock.Top);
        panel.Children.Add(mixer);
        panel.Children.Add(fx);
        System.Windows.Window win = new() { Content = panel, SizeToContent = System.Windows.SizeToContent.WidthAndHeight, ShowActivated = false };
        win.Show();
        try
        {
            mixer.Show(doc);
            fx.Show(() => doc, Spec);
            Pump(300);
            panel.UpdateLayout();
            List<Knob> knobs = [];
            void Walk(System.Windows.DependencyObject o)
            {
                if (o is Knob k) knobs.Add(k);
                for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(o); i++) Walk(System.Windows.Media.VisualTreeHelper.GetChild(o, i));
            }

            Walk(fx);
            Assert.Equal(2, knobs.Count);   // Rev and Dly of lane b
            Assert.All(knobs, k => Assert.True(k.ActualHeight >= Knob.DrawnHeight, $"{k.Label} is {k.ActualHeight} px high, it draws {Knob.DrawnHeight}"));
        }
        finally
        {
            win.Close();
        }
    });

    // ---------- the automation map (gap 2 of #2174) ----------

    [Theory]
    [InlineData("bus", "gain", -60, 48, "dB")]
    [InlineData("bus", "fader", 0, 100, "%")]
    [InlineData("mixer", "fader", 0, 100, "%")]
    public void The_native_automation_map_has_the_bus_gain_and_the_faders_with_the_ranges_of_the_templates(string type, string name, double min, double max, string unit)
    {
        Assert.Equal(new AutoRange(min, max, unit), AutomationModel.RangeOf(type, name));
        TemplateParameterSpec p = Spec.Templates[type].ParameterSpecs[name];
        Assert.Equal((min, max, unit), (p.Min, p.Max, p.Unit));
    }

    /// <summary>The ranges of <c>web/lib/automation-model.mjs</c> AUTOMATABLE, read from its text: type, parameter, min, max, unit, log, decimals.</summary>
    private static Dictionary<(string Type, string Name), AutoRange> WebMap()
    {
        string text = File.ReadAllText(Path.Combine(StudioSession.FindAmpleRoot(), "web", "lib", "automation-model.mjs"));
        int start = text.IndexOf("export const AUTOMATABLE = {", StringComparison.Ordinal);
        int end = text.IndexOf("\n};", start, StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start, "AUTOMATABLE not found in automation-model.mjs");
        Dictionary<(string, string), AutoRange> map = [];
        string type = string.Empty;
        foreach (string line in text[start..end].Split('\n').Skip(1))
        {
            if (Regex.Match(line, @"^  '?([\w-]+)'?: \{") is { Success: true } t) type = t.Groups[1].Value;
            foreach (Match m in Regex.Matches(line, @"'?([\w-]+)'?: \{ min: (-?[\d.]+), max: (-?[\d.]+), unit: '([^']*)'(, log: true)?(?:, decimals: (\d))? \}"))
            {
                map[(type, m.Groups[1].Value)] = new AutoRange(
                    double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture), m.Groups[4].Value, m.Groups[5].Success,
                    m.Groups[6].Success ? int.Parse(m.Groups[6].Value, CultureInfo.InvariantCulture) : 0);
            }
        }

        return map;
    }

    [Fact]
    public void Every_range_of_the_native_map_is_the_web_maps_and_agrees_with_its_template()
    {
        Dictionary<(string Type, string Name), AutoRange> web = WebMap();
        Assert.True(web.Count > 20, "the web map was not read");
        List<string> differ = [];
        foreach ((string type, IReadOnlyDictionary<string, AutoRange> names) in AutomationModel.Automatable)
        {
            foreach ((string name, AutoRange range) in names)
            {
                if (!web.TryGetValue((type, name), out AutoRange? w) || w != range) differ.Add($"{type}.{name}: native {range}, web {w?.ToString() ?? "missing"}");
                if (Spec.Templates.TryGetValue(type, out TemplateSpec? template) && template.ParameterSpecs.TryGetValue(name, out TemplateParameterSpec? p)
                    && ((p.Min is { } min && min != range.Min) || (p.Max is { } max && max != range.Max) || (p.Unit is { Length: > 0 } unit && unit != range.Unit)))
                {
                    differ.Add($"{type}.{name}: native {range}, template {p.Min}..{p.Max} {p.Unit}");
                }
            }
        }

        Assert.Empty(differ);
    }
}
