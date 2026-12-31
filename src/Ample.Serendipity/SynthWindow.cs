using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Ample.Language;
using Ample.Serendipity.Controls;

namespace Ample.Serendipity;

/// <summary>
/// The synth 2.0 editor of the native Studio, a window of its own like the drum voice editor: patch presets, add and remove sections, the curves of the envelopes,
/// LFOs and filters, the modulation matrix as a table and every option of every section as a box. Text stays the source: every control writes through
/// <see cref="SongDocument"/> (one undo step), and the window draws again when the model of the song is made again.
/// </summary>
public sealed partial class SynthWindow : Window
{
    private readonly SongDocument song;
    private readonly string block;
    private readonly string type;
    private readonly StackPanel body = new();
    private readonly FmDiagram fmDiagram = new();
    private readonly ComboBox algorithms = new() { MinWidth = 70 };
    private bool fillingAlgorithms;
    private readonly Dictionary<string, HashSet<string>> added = [];
    private readonly HashSet<string> rawCards = [];
    private bool globalRaw;
    private bool listView;
    private string? shownSection;
    private string? selectedLink;
    private readonly Dictionary<string, Border> cards = [];
    private bool diagramWired;
    private readonly HeldRefresh held;
    private readonly ComboBox presets = new() { MinWidth = 150, Margin = new Thickness(0) };

    /// <summary>Initializes a new instance of the <see cref="SynthWindow"/> class.</summary>
    /// <param name="song">The song.</param>
    /// <param name="block">The synth block.</param>
    public SynthWindow(SongDocument song, string block, string type = "synth")
    {
        this.type = type;
        this.song = song ?? throw new ArgumentNullException(nameof(song));
        this.block = block;
        held = new HeldRefresh(song, body, Refresh);
        Title = (type == "sampler" ? "Sampler: " : "Synth: ") + block;
        Width = 1180;
        Height = 820;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Chrome");
        // the buttons in the look of the project (settings.look): hardware keys, or brushed metal
        string look = Ample.Engine.Modules.ModuleService.ProjectLookAt(song.ProjectRoot);
        EditorButtons.Apply(this, look);
        SetResourceReference(ForegroundProperty, "Text");
        AutomationProperties.SetName(this, (type == "sampler" ? "Sampler " : "Synth ") + block);
        presets.ItemsSource = SynthEditing.Presets.Keys.ToList();
        AutomationProperties.SetName(presets, "Patch preset");
        Button apply = Act("Use preset", "Replace sections with the preset", () => { if (presets.SelectedItem is string p) song.ApplySynthPreset(block, p); });
        FrameworkElement display = PresetDisplay();
        Button add = AddMenu(type == "sampler" ? SynthEditing.NewSamplerSections.Keys : SynthEditing.NewSections.Keys);
        add.Style = EditorButtons.Primary(look);
        WrapPanel bar = new() { Margin = new Thickness(12, 10, 12, 4) };
        System.Windows.Controls.Primitives.ToggleButton advanced = new() { Content = "Text input", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 6, 6) };
        advanced.ToolTip = "Every option as a text box";
        AutomationProperties.SetName(advanced, "Advanced");
        advanced.Click += (_, _) => { globalRaw = advanced.IsChecked == true; Refresh(); };
        System.Windows.Controls.Primitives.ToggleButton list = new() { Content = "List", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 6, 6) };
        list.ToolTip = "One section at a time, with a list of all sections";
        AutomationProperties.SetName(list, "List view");
        // Checked and Unchecked, not Click: the toggle pattern of UI Automation (and a screen reader) sets IsChecked without a click
        list.Checked += (_, _) => { listView = true; Refresh(); };
        list.Unchecked += (_, _) => { listView = false; Refresh(); };
        Button undo = Act("Undo", "Undo" + KeyMap.Hint("undo"), song.Undo), redo = Act("Redo", "Redo" + KeyMap.Hint("redo"), song.Redo);
        Button play = HearButton();
        foreach (UIElement e in type == "sampler" ? new UIElement[] { play, add, undo, redo, list, advanced } : [play, display, apply, add, undo, redo, list, advanced]) bar.Children.Add(e);
        sectionPresets.AddRange([display, apply]);
        DockPanel root = new();
        // the bar as a panel strip: a gradient with a dark edge under it, like the head of a rack
        strip.Child = bar;
        strip.Background = new LinearGradientBrush(Color.FromRgb(0x2B, 0x23, 0x33), Color.FromRgb(0x1D, 0x17, 0x24), 90);
        strip.BorderBrush = Brushes.Black;
        strip.BorderThickness = new Thickness(0, 0, 0, 1);
        strip.Margin = new Thickness(0, 0, 0, 10);
        DockPanel.SetDock(strip, Dock.Top);
        root.Children.Add(strip);
        MakeKeys();   // SynthWindow.Compact.cs
        DockPanel.SetDock(keysRow, Dock.Bottom);
        root.Children.Add(keysRow);
        if (type == "sampler") AddSamplerHeader(root);
        root.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(12, 0, 12, 12) });
        body.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Text");   // labels and group titles in the theme text colour
        Content = root;
        Action<IReadOnlyList<Ample.Language.Diagnostic>> again = _ => Dispatcher.BeginInvoke(new Action(Refresh));
        song.Checked += again;
        Activated += (_, _) => Refresh();
        Closed += (_, _) => song.Checked -= again;
        Refresh();
    }

    // the preset box as a display: cyan text on black, with arrows that step to the previous or next preset and use it at once (one Undo takes it back)
    private Border PresetDisplay()
    {
        presets.FontFamily = new FontFamily("Cascadia Mono, Consolas");
        presets.Foreground = new SolidColorBrush(Color.FromRgb(0x9D, 0xF5, 0xFF));
        presets.Background = Brushes.Transparent;
        presets.BorderThickness = new Thickness(0);
        Button Step(string glyph, string name, int by)
        {
            Button b = new() { Content = glyph, Width = 26, Padding = new Thickness(0), Margin = new Thickness(2, 0, 2, 0), ToolTip = name };
            AutomationProperties.SetName(b, name);
            b.Click += (_, _) =>
            {
                int count = presets.Items.Count;
                if (count == 0) return;
                int at = presets.SelectedIndex < 0 ? (by > 0 ? 0 : count - 1) : (presets.SelectedIndex + by + count) % count;
                presets.SelectedIndex = at;
                if (presets.SelectedItem is string p) song.ApplySynthPreset(block, p);
            };
            return b;
        }

        StackPanel row = new() { Orientation = Orientation.Horizontal };
        row.Children.Add(Step("‹", "Previous preset", -1));
        row.Children.Add(presets);
        row.Children.Add(Step("›", "Next preset", 1));
        return new Border
        {
            Child = row,
            Background = new SolidColorBrush(Color.FromRgb(0x0B, 0x08, 0x10)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x3A, 0x30, 0x45)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(2),
            Margin = new Thickness(0, 0, 8, 6),
        };
    }

    // one button for adding a section: a menu of the kinds the block can take
    private Button AddMenu(IEnumerable<string> kindNames)
    {
        Button add = new() { Content = "+ Section", ToolTip = "Add a section", Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(10, 3, 10, 3) };
        AutomationProperties.SetName(add, "Add section");
        List<string> names = [.. kindNames];
        add.Click += (_, _) =>
        {
            ContextMenu menu = new() { PlacementTarget = add, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            foreach (string k in names)
            {
                MenuItem item = new() { Header = k };
                AutomationProperties.SetName(item, "Add section " + k);
                item.Click += (_, _) => song.AddSynthSection(block, k);
                menu.Items.Add(item);
            }

            menu.IsOpen = true;
        };
        return add;
    }

    private static Button Act(string text, string tip, Action run)
    {
        Button b = new() { Content = text, ToolTip = tip, Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(10, 3, 10, 3) };
        AutomationProperties.SetName(b, text);
        b.Click += (_, _) => run();
        return b;
    }

    // the block live on its own, as in Properties
    private Button HearButton()
    {
        HearSwitch made = new(words: true);
        made.Button.Margin = new Thickness(0, 0, 6, 6);
        made.Button.Padding = new Thickness(10, 3, 10, 3);
        made.Button.MinWidth = 72;   // the same width with either word
        made.Show(song, block);
        return made.Button;
    }

    private BlockNode? Node => song.Parsed?.Blocks.FirstOrDefault(b => b.Name == block && b.Type == type);

    private static string Value(SectionNode s, string name) => s.Parameters.LastOrDefault(p => p.Name == name)?.Value ?? string.Empty;

    /// <summary>Gets what waits with drawing again while a control is held.</summary>
    internal HeldRefresh Held => held;

    /// <summary>Draws the window again from the song text; while a control of it is held it waits until that is let go.</summary>
    public void Refresh()
    {
        if (held.Waits()) return;
        body.Children.Clear();
        cards.Clear();
        if (type == "sampler") RefreshSamplerHeader();
        bool plain = Node is { Sections.Count: 0 };
        foreach (UIElement tool in sectionPresets) tool.Visibility = plain ? Visibility.Collapsed : Visibility.Visible;   // those would replace a plain sound by sections
        if (Node is not null) UseSize(plain && type == "synth");
        if (plain && AddPlainPanel(Node!)) return;
        if (Node is not { Sections.Count: > 0 } node)
        {
            body.Children.Add(new TextBlock { Text = $"{block} is not {Grammar.A(type)} block with sections.", TextWrapping = TextWrapping.Wrap });
            return;
        }

        IReadOnlyList<SectionSpec> specs = song.Spec.Templates.TryGetValue(type, out TemplateSpec? t) ? t.Sections : [];
        if (type == "synth" && FmGraph.Of(node, specs) is { Any: true } fm) body.Children.Add(FmHeader(fm));
        List<SectionNode> mods = [.. node.Sections.Where(s => s.Kind == "mod")];
        SectionSpec? modSpec = specs.FirstOrDefault(x => x.Kind == "mod");
        if (listView)
        {
            body.Children.Add(ListAndDetail(node, specs, mods, modSpec));
            return;
        }

        // the rack: one module per section, side by side, wrapping to the next row
        WrapPanel rack = new();
        body.Children.Add(rack);
        foreach (SectionNode s in node.Sections.Where(s => s.Kind != "mod"))
        {
            Border module = SectionGroup(s, specs.FirstOrDefault(x => x.Kind == s.Kind));
            module.Width = ModuleWidth;
            module.Margin = new Thickness(0, 0, 12, 12);
            rack.Children.Add(module);
        }

        if (mods.Count == 0) return;
        body.Children.Add(Routes(mods, modSpec));
    }

    private const string ModulationEntry = "modulation";

    // view C: a list of the sections on the left (name, a short summary), the chosen one at full size on the right
    private DockPanel ListAndDetail(BlockNode node, IReadOnlyList<SectionSpec> specs, List<SectionNode> mods, SectionSpec? modSpec)
    {
        List<SectionNode> sections = [.. node.Sections.Where(s => s.Kind != "mod")];
        bool known = sections.Any(s => s.Path == shownSection) || (shownSection == ModulationEntry && mods.Count > 0);
        if (!known) shownSection = sections.FirstOrDefault()?.Path ?? (mods.Count > 0 ? ModulationEntry : null);
        StackPanel entries = new() { Width = 220, Margin = new Thickness(0, 0, 12, 0) };
        foreach (SectionNode s in sections)
        {
            string summary = string.Join(" · ", new[] { "wave", "type", "shape", "cutoff", "rate" }.Select(n => Value(s, n)).Where(v => v.Length > 0).Take(2));
            entries.Children.Add(Entry(s.Path, s.Kind, summary));
        }

        if (mods.Count > 0) entries.Children.Add(Entry(ModulationEntry, "mod", mods.Count == 1 ? "1 route" : mods.Count + " routes"));
        DockPanel view = new();
        DockPanel.SetDock(entries, Dock.Left);
        view.Children.Add(entries);
        if (shownSection == ModulationEntry) view.Children.Add(Routes(mods, modSpec));
        else if (sections.FirstOrDefault(s => s.Path == shownSection) is { } shown)
        {
            view.Children.Add(SectionGroup(shown, specs.FirstOrDefault(x => x.Kind == shown.Kind)));
        }

        return view;
    }

    private Button Entry(string path, string kind, string summary)
    {
        Color accent = Skin.Accent(kind, Skin.ThemeAccent(this));
        bool chosen = path == shownSection;
        StackPanel text = new();
        text.Children.Add(new TextBlock { Text = path.ToUpperInvariant(), FontWeight = FontWeights.SemiBold });
        TextBlock sub = new() { Text = summary, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis };
        sub.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        text.Children.Add(sub);
        Ellipse led = new()
        {
            Width = 8,
            Height = 8,
            Fill = new SolidColorBrush(accent),
            Margin = new Thickness(0, 0, 10, 0),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { ShadowDepth = 0, BlurRadius = 8, Color = accent, Opacity = 0.9 },
        };
        StackPanel content = new() { Orientation = Orientation.Horizontal, Width = 176 };   // a set width: the button template centres its content
        content.Children.Add(led);
        content.Children.Add(text);
        Button b = new()
        {
            Content = content,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(10, 6, 10, 6),
            Margin = new Thickness(0, 0, 0, 4),
            BorderBrush = new SolidColorBrush(chosen ? accent : Colors.Transparent),
        };
        if (chosen) b.Background = new SolidColorBrush(Color.FromArgb(0x40, accent.R, accent.G, accent.B));
        AutomationProperties.SetName(b, "Show " + path);
        b.Click += (_, _) => { shownSection = path; Refresh(); };
        return b;
    }

    private const double ModuleWidth = 360;

    // the first route that ends in this option: its depth (the amount as a part of the range, -1 to 1) and the colour of its source
    private (double Depth, Color Color)? ModOn(string path)
    {
        if (Node is not { } node) return null;
        foreach (SectionNode m in node.Sections.Where(x => x.Kind == "mod"))
        {
            if (Value(m, "to") != path) continue;
            string from = Value(m, "from");
            double depth = Math.Clamp(SynthEditing.Number(Value(m, "amount"), 0) / 100, -1, 1);
            Color hue = Skin.Accent(new string([.. from.TakeWhile(char.IsLetter)]), Skin.ThemeAccent(this));
            return (depth, Color.FromRgb((byte)((hue.R + 255) / 2), (byte)((hue.G + 255) / 2), (byte)((hue.B + 255) / 2)));
        }

        return null;
    }

    private static KnobControl? FindKnob(DependencyObject root)
    {
        if (root is KnobControl k) return k;
        foreach (object child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is DependencyObject d && FindKnob(d) is { } found) return found;
        }

        return null;
    }

    // a fader for one stage of an envelope: the times on a log scale from 1 ms to 10 s, the sustain from 0 to 100 %
    private StackPanel EnvFader(string section, string name, double value, Color accent)
    {
        bool level = name == "sustain";
        double Pos(double v) => level ? Math.Clamp(v / 100, 0, 1) : Math.Clamp(Math.Log10(Math.Max(v, 1)) / 4, 0, 1);
        double Val(double pos) => level ? Math.Round(pos * 100) : Math.Round(Math.Pow(10, pos * 4));
        string unit = level ? "%" : "ms";
        FaderControl fader = new() { Position = Pos(value), Accent = accent, HorizontalAlignment = HorizontalAlignment.Center };
        AutomationProperties.SetName(fader, name + " fader of " + section);
        fader.Differs = level ? value is < 0 or > 100 : value is < 1 or > 10000;   // shown at an end: a move there is a change
        TextBlock label = new() { Text = name, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 2) };
        label.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        TextBlock shown = new()
        {
            Text = SectionRows.Written(value, unit),
            FontFamily = new FontFamily("Cascadia Mono, Consolas"),
            FontSize = 11,
            Foreground = new SolidColorBrush(accent),
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        // the fader has no automation peer yet: the value under it carries the name
        AutomationProperties.SetName(shown, name + " fader of " + section);
        Action<string, string> hear = OptionCard.Hear(block, FuseChainHost.Preview);
        fader.Moving += pos =>
        {
            shown.Text = SectionRows.Written(Val(pos), unit);
            hear(section + "." + name, shown.Text);   // heard while it moves, as the knobs of the card (written on release)
        };
        fader.Returned += () =>
        {
            shown.Text = SectionRows.Written(value, unit);
            KnobTape.Back(block, section + "." + name);
        };
        fader.Committed += pos => song.SetParameter(block, section + "." + name, SectionRows.Written(Val(pos), unit));
        SongLearn.For(song, block)?.Invoke(fader, section + "." + name, (_, text) => (fader.Position, shown.Text) = (Pos(SectionRows.NumberIn(text, unit) ?? value), text));
        StackPanel cell = new() { Width = 64, Margin = new Thickness(0, 0, 6, 8), VerticalAlignment = VerticalAlignment.Bottom };
        cell.Children.Add(fader);
        cell.Children.Add(label);
        cell.Children.Add(shown);
        // on the fader, where MIDI Learn is: one menu; the label and the value under it open the same one
        ControlMenu.Attach(fader, () => new ControlFacts(section + " " + name, () => shown.Text, () => Val(fader.Position), v =>
        {
            fader.Position = Pos(v);
            shown.Text = SectionRows.Written(v, unit);
            song.SetParameter(block, section + "." + name, shown.Text);
        })
        { Unit = unit, Min = level ? 0 : 1, Max = level ? 100 : 10000, Song = song, Block = block, Parameter = section + "." + name });
        cell.ContextMenu = fader.ContextMenu;
        return cell;
    }

    // the drawn controls (#2815) for an option with choices: a wave picker for a wave or a shape, a toggle for on and off, a rotary switch for up to 8 choices;
    // null for the rest, which keeps the option card's control
    private FrameworkElement? DrawnChoice(SectionRow r, Color accent)
    {
        if (globalRaw || r.Choices is not { Count: > 1 } choices) return null;
        string current = r.Value.Length > 0 ? r.Value : r.Default ?? string.Empty;
        int index = Math.Max(0, choices.ToList().IndexOf(current));
        string path = r.Path;
        void Write(string text)
        {
            if (text != current) song.SetParameter(block, path, text);
        }

        FrameworkElement control;
        if (OptionCardLogic.KindOf(r) == OptionControlKind.Toggle)
        {
            ToggleControl toggle = new() { IsOn = current == "on", Accent = accent };
            toggle.Toggled += on => Write(on ? "on" : "off");
            control = toggle;
            SongLearn.For(song, block)?.Invoke(toggle, path, (_, text) => toggle.IsOn = text == "on");
        }
        else if (r.Name is "wave" or "shape" && Shapes(choices) is { } shapes)
        {
            WaveSelectControl wave = new() { Shapes = shapes, Index = index, Accent = accent };
            wave.Changed += i => Write(choices[i]);
            control = wave;
            SongLearn.For(song, block)?.Invoke(wave, path, (_, text) => wave.Index = Math.Max(0, choices.ToList().IndexOf(text)));
        }
        else if (choices.Count <= 8)
        {
            RotarySwitchControl rotary = new() { Labels = choices, Index = index, Accent = accent };
            rotary.Changed += i => Write(choices[i]);
            control = rotary;
            SongLearn.For(song, block)?.Invoke(rotary, path, (_, text) => rotary.Index = Math.Max(0, choices.ToList().IndexOf(text)));
        }
        else
        {
            return null;
        }

        string section = path[..path.LastIndexOf('.')];
        AutomationProperties.SetName(control, r.Name + " of " + section);
        control.HorizontalAlignment = HorizontalAlignment.Center;
        TextBlock label = new() { Text = r.Name, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) };
        label.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        // more room under it than a knob has: the label must not read as the title of the control below
        StackPanel cell = new() { Margin = new Thickness(0, 0, 12, 18), VerticalAlignment = VerticalAlignment.Bottom };
        cell.Children.Add(control);
        cell.Children.Add(label);
        return cell;
    }

    // the wave shapes of the choices, in their order, or null when one of them has no picture
    private static List<WaveShape>? Shapes(IReadOnlyList<string> choices)
    {
        List<WaveShape> shapes = [];
        foreach (string c in choices)
        {
            if (!Enum.TryParse(c, ignoreCase: true, out WaveShape shape) || WaveSelectControl.NameOf(shape) != c) return null;
            shapes.Add(shape);
        }

        return shapes;
    }

    // the routes that end in this section, as chips at the top of the module: the source, the option it moves and how much
    private WrapPanel? ModulatedBy(SectionNode s)
    {
        if (Node is not { } node) return null;
        WrapPanel chips = new() { Margin = new Thickness(0, 0, 0, 6) };
        foreach (SectionNode m in node.Sections.Where(x => x.Kind == "mod"))
        {
            string to = Value(m, "to"), from = Value(m, "from");
            if (from.Length == 0 || !to.StartsWith(s.Path + ".", StringComparison.Ordinal)) continue;
            string kind = new([.. from.TakeWhile(char.IsLetter)]);
            Color hue = Skin.Accent(kind, Skin.ThemeAccent(this));
            // lifted towards white: a deep accent (the blue of an LFO) is too dark as small text on the dark module
            Color source = Color.FromRgb((byte)((hue.R + 255) / 2), (byte)((hue.G + 255) / 2), (byte)((hue.B + 255) / 2));
            string amount = Value(m, "amount");
            TextBlock text = new() { Text = from.ToUpperInvariant() + " → " + to[(s.Path.Length + 1)..] + (amount.Length > 0 ? "  " + amount : string.Empty), FontSize = 11 };
            text.Foreground = new SolidColorBrush(source);
            Border chip = new()
            {
                Child = text,
                BorderBrush = new SolidColorBrush(source),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(8, 1, 8, 2),
                Margin = new Thickness(0, 0, 6, 0),
            };
            AutomationProperties.SetName(text, m.Path + " moves " + to);   // on the text: a Border is not an element of UI Automation
            chips.Children.Add(chip);
        }

        return chips.Children.Count > 0 ? chips : null;
    }

    // a small icon button with a bin, for removing a section or a route
    private static Button Bin(string name, string tip, Action run)
    {
        System.Windows.Shapes.Path icon = new()
        {
            Data = Geometry.Parse("M1,3 H11 M4.5,3 V1 H7.5 V3 M2.5,3 L3.3,12 H8.7 L9.5,3"),
            StrokeThickness = 1.3,
            Stretch = Stretch.None,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        // the colour of the button's text, so the bin reads on a dark key and on metal
        System.Windows.Data.RelativeSource text = new(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(ContentPresenter), 1);
        icon.SetBinding(Shape.StrokeProperty, new System.Windows.Data.Binding { Path = new PropertyPath(System.Windows.Documents.TextElement.ForegroundProperty), RelativeSource = text });
        Button b = new() { Content = icon, ToolTip = tip, Width = 28, Height = 24, Padding = new Thickness(0), Margin = new Thickness(6, 0, 0, 0) };
        AutomationProperties.SetName(b, name);
        b.Click += (_, _) => run();
        return b;
    }

    private Border FmHeader(FmGraph fm)
    {
        (fmDiagram.Parent as Panel)?.Children.Remove(fmDiagram);
        (algorithms.Parent as Panel)?.Children.Remove(algorithms);
        fmDiagram.SetGraph(fm);
        fillingAlgorithms = true;
        if (algorithms.Items.Count == 0)
        {
            algorithms.Items.Add("links");
            for (int i = 1; i <= 32; i++) algorithms.Items.Add(i.ToString(System.Globalization.CultureInfo.InvariantCulture));
            algorithms.SelectionChanged += (_, _) =>
            {
                if (fillingAlgorithms || algorithms.SelectedItem is not string n || n == "links") return;
                if (Node?.Sections.Any(x => x.Kind == "algorithm") == true) song.SetParameter(block, "algorithm.number", n);
                else song.AddSection(block, "algorithm", "algorithm { number " + n + "  index 1 }");
            };
            AutomationProperties.SetName(algorithms, "Algorithm");
        }

        algorithms.SelectedItem = fm.Algorithm > 0 ? fm.Algorithm.ToString(System.Globalization.CultureInfo.InvariantCulture) : "links";
        fillingAlgorithms = false;
        Color accent = Skin.Accent("link", Skin.ThemeAccent(this));
        fmDiagram.Accent = accent;
        if (!diagramWired)
        {
            diagramWired = true;
            fmDiagram.LinkRequested += (from, to) =>
            {
                if (Node?.Sections.Any(x => x.Kind == "algorithm") == true) return;
                song.AddSection(block, "link", "link {n} { from " + from + "  to " + to + "  type phase  index 1 }");
            };
            fmDiagram.LinkSelected += path =>
            {
                selectedLink = path;
                Refresh();
                if (cards.TryGetValue(path, out Border? card)) card.BringIntoView();
            };
        }

        StackPanel actions = new();
        actions.Children.Add(algorithms);
        algorithms.Height = 30;
        return Skin.Card("link", "Algorithm", actions, fmDiagram, accent);
    }

    private static readonly string[] MatrixColumns = ["from", "to", "amount", "via"];

    private Border SectionGroup(SectionNode s, SectionSpec? spec)
    {
        StackPanel inner = new();
        Color accent = Skin.Accent(s.Kind, Skin.ThemeAccent(this));
        StackPanel headActions = new();
        Border group = Skin.Card(s.Kind, s.Path, headActions, inner, accent);
        AutomationProperties.SetName(group, "Section " + s.Path);
        cards[s.Path] = group;
        if (s.Path == selectedLink)
        {
            group.BorderBrush = new SolidColorBrush(accent);
            group.BorderThickness = new Thickness(2);
        }
        bool envCard = !(globalRaw || rawCards.Contains(s.Path)) && OptionCardLogic.HasEnvelopeOptions(spec);
        if (!(envCard && s.Kind is "env" or "amp") && Curve(s, accent) is { } curve) inner.Children.Add(curve);
        if (ModulatedBy(s) is { } chips) inner.Children.Add(chips);
        Grid displays = new() { Margin = new Thickness(0, 0, 0, 8) };
        displays.ColumnDefinitions.Add(new ColumnDefinition());
        displays.ColumnDefinitions.Add(new ColumnDefinition());
        inner.Children.Add(displays);
        void Display(FrameworkElement e)
        {
            int col = displays.Children.Count;
            e.Margin = new Thickness(col == 0 ? 0 : 6, 0, col == 0 ? 6 : 0, 0);
            Grid.SetColumn(e, col);
            displays.Children.Add(e);
            if (col == 1) return;
            e.SetValue(Grid.ColumnSpanProperty, 2);
        }

        bool drawn = s.Kind == "op" && Value(s, "wave").Trim() == "drawn" && !(globalRaw || rawCards.Contains(s.Path));
        if (drawn)
        {
            WaveEditor wave = new() { Accent = accent };
            IReadOnlyList<double> pts = WavePoints.Parse(Value(s, "points"));
            wave.SetValues(pts.Count >= 2 ? pts : [0, 100, 0, -100]);
            string path = s.Path + ".points";
            wave.Commit += text => song.SetParameter(block, path, text);
            Display(wave);
        }

        if (!added.TryGetValue(s.Path, out HashSet<string>? extra)) added[s.Path] = extra = [];
        bool raw = globalRaw || rawCards.Contains(s.Path);
        WrapPanel options = new();
        if (raw)
        {
            // Advanced: every option the template knows as a text box (an empty box: type a value to add it).
            foreach (string name in SynthEditing.OptionNames(s, spec)) options.Children.Add(OptionBox(s.Path, name, Value(s, name), OptionCardLogic.ChoicesOf(spec, name)));
        }
        else
        {
            IReadOnlyList<SectionRow> all = Node is { } n && song.Spec.Templates.TryGetValue(type, out TemplateSpec? tpl)
                ? SectionRows.Of(n, tpl).FirstOrDefault(g => g.Path == s.Path)?.Rows ?? [] : [];
            void Act2(string id, string path)
            {
                string name = path[(path.LastIndexOf('.') + 1)..];
                if (id == "remove") song.RemoveParameter(block, path);
                else if (id == "reset") song.RemoveParameter(block, path);
                else if (id == "raw") { rawCards.Add(s.Path); Refresh(); }
                _ = name;
            }

            IReadOnlyList<SectionRow> shown = OptionCardLogic.Shown(s.Kind, all, extra, false);
            List<FrameworkElement> envFaders = [];
            if (envCard)
            {
                double Num(string name, double fallback) => SynthEditing.Number(all.FirstOrDefault(r => r.Name == name) is { } row && row.Value.Length > 0 ? row.Value : row0(name), fallback);
                string row0(string name) => all.FirstOrDefault(r => r.Name == name)?.Default ?? string.Empty;
                EnvEditor env = new() { Accent = accent };
                env.SetValues(Num("attack", 5), Num("decay", 300), Num("sustain", 80), Num("release", 200));
                string p = s.Path;
                (string Name, string Value)[] Texts((double A, double D, double S, double R) v) =>
                [
                    (p + ".attack", SectionRows.Written(v.A, "ms")), (p + ".decay", SectionRows.Written(v.D, "ms")),
                    (p + ".sustain", SectionRows.Written(v.S, "%")), (p + ".release", SectionRows.Written(v.R, "ms")),
                ];
                EnvelopeHand hand = new(Texts);
                hand.Start((Num("attack", 5), Num("decay", 300), Num("sustain", 80), Num("release", 200)));
                Action<string, string> hear = OptionCard.Hear(block, FuseChainHost.Preview);
                env.Moving += v =>
                {
                    foreach ((string path, string text) in hand.Moved(v)) hear(path, text);   // a handle moves one or two of them
                };
                env.Commit += v =>
                {
                    (string Name, string Value)[] changes = hand.Written(v);
                    if (changes.Length > 0)
                    {
                        song.SetParameters(block, changes);
                        return;
                    }

                    foreach (string path in hand.Paths) KnobTape.Back(block, path);   // moved by less than a written step: what was heard is taken back
                };
                env.Returned += () =>
                {
                    foreach (string path in hand.Paths) KnobTape.Back(block, path);
                };
                if (displays.Children.Count == 1) displays.Children[0].SetValue(Grid.ColumnSpanProperty, 1);
                Display(env);
                foreach (string name in new[] { "attack", "decay", "sustain", "release" }) envFaders.Add(EnvFader(p, name, Num(name, name == "sustain" ? 80 : 100), accent));
                shown = [.. shown.Where(r => !OptionCardLogic.EnvelopeOptions.Contains(r.Name))];
            }

            if (drawn) shown = [.. shown.Where(r => r.Name != "points")];
            WrapPanel knobs = new();
            foreach (FrameworkElement fader in envFaders) knobs.Children.Add(fader);
            foreach (SectionRow r in shown)
            {
                if (DrawnChoice(r, accent) is { } drawnChoice)
                {
                    knobs.Children.Add(drawnChoice);
                    continue;
                }

                WrapPanel target = OptionCardLogic.KindOf(r) == OptionControlKind.Slider ? knobs : options;
                FrameworkElement cell = OptionCard.Cell(
                    r, (path, text) => song.SetParameter(block, path, text), Act2, false, accent, OptionCard.Hear(block, FuseChainHost.Preview),
                    SongLearn.For(song, block), song, block);
                if (ModOn(r.Path) is { } mod && FindKnob(cell) is { } knob)
                {
                    knob.ModDepth = mod.Depth;
                    knob.ModColor = mod.Color;
                }

                target.Children.Add(cell);
            }
            List<SectionRow> rest = [.. all.Where(r => shown.All(x => x.Name != r.Name))];
            headActions.Children.Add(OptionCard.Picker(rest, name => { extra.Add(name); Refresh(); }));
            options.Children.Add(new Border { Width = 0 });
            inner.Children.Add(options);
            inner.Children.Add(knobs);
            options = new WrapPanel();
        }

        if (raw) inner.Children.Add(Act("Controls", "Controls", () => { rawCards.Remove(s.Path); Refresh(); }));
        inner.Children.Add(options);
        foreach (string nested in (spec?.Sections ?? []).Select(x => x.Kind).Where(k => s.Sections.All(c => c.Kind != k)))
        {
            string kind = nested;
            inner.Children.Add(Act("+ " + kind, "Add " + kind, () => song.AddNestedSection(block, s.Path, kind)));
        }

        headActions.Children.Add(Bin("Remove " + s.Path, "Remove " + s.Path, () => song.RemoveSynthSection(block, s.Path)));
        foreach (SectionNode child in s.Sections) inner.Children.Add(SectionGroup(child, spec?.Sections.FirstOrDefault(x => x.Kind == child.Kind)));
        return group;
    }

    private StackPanel OptionBox(string path, string name, string value, IReadOnlyList<string>? choices = null)
    {
        TextBlock label = new() { Text = name, Margin = new Thickness(0, 0, 0, 2) };
        if (choices is { Count: > 0 }) return ChoiceBox(path, name, value, choices, label);
        TextBox box = new() { Text = value, Width = 110 };
        AutomationProperties.SetName(box, $"{name} of {path}");
        string sent = value;
        void Commit()
        {
            string text = box.Text.Trim();
            if (text == sent || text.Length == 0) return;
            sent = text;
            song.SetParameter(block, path + "." + name, text);
        }

        box.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) Commit(); };
        box.LostKeyboardFocus += (_, _) => Commit();
        StackPanel cell = new() { Margin = new Thickness(0, 0, 10, 6) };
        cell.Children.Add(label);
        cell.Children.Add(box);
        return cell;
    }

    private StackPanel ChoiceBox(string path, string name, string value, IReadOnlyList<string> choices, TextBlock label)
    {
        ComboBox box = new() { ItemsSource = choices, SelectedItem = choices.Contains(value) ? value : null, Width = 110, MinHeight = 24 };
        AutomationProperties.SetName(box, $"{name} of {path}");
        box.SelectionChanged += (_, _) => { if (box.SelectedItem is string chosen && chosen != value) song.SetParameter(block, path + "." + name, chosen); };
        StackPanel cell = new() { Margin = new Thickness(0, 0, 10, 6) };
        cell.Children.Add(label);
        cell.Children.Add(box);
        return cell;
    }

    // the modulation as routes: one row per mod slot, source → destination, amount and via, then the options the row has no field for
    private Border Routes(List<SectionNode> mods, SectionSpec? modSpec)
    {
        StackPanel rows = new();
        Color accent = Skin.Accent("mod", Skin.ThemeAccent(this));
        foreach (SectionNode m in mods)
        {
            WrapPanel cells = new();
            TextBlock slot = new() { Text = m.Path.ToUpperInvariant(), FontWeight = FontWeights.SemiBold, Width = 52 };
            slot.VerticalAlignment = VerticalAlignment.Bottom;
            slot.Margin = new Thickness(0, 0, 6, 8);
            cells.Children.Add(slot);
            cells.Children.Add(Labelled("from", Cell(m.Path, "from", Value(m, "from"))));
            TextBlock arrow = new() { Text = "→", FontSize = 16, Foreground = new SolidColorBrush(accent) };
            arrow.VerticalAlignment = VerticalAlignment.Bottom;
            arrow.Margin = new Thickness(0, 0, 8, 8);
            cells.Children.Add(arrow);
            cells.Children.Add(Labelled("to", DestinationCell(m)));
            cells.Children.Add(Labelled("amount", Cell(m.Path, "amount", Value(m, "amount"))));
            cells.Children.Add(Labelled("via", Cell(m.Path, "via", Value(m, "via"))));
            // the options the row has no field for (curve, smoothing and the rest), written or not
            foreach (string name in SynthEditing.OptionNames(m, modSpec).Except(MatrixColumns, StringComparer.Ordinal))
            {
                cells.Children.Add(OptionBox(m.Path, name, Value(m, name)));
            }
            DockPanel row = new();
            Button remove = Bin("Remove slot", "Remove " + m.Path, () => song.RemoveSynthSection(block, m.Path));
            remove.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(remove, Dock.Right);
            row.Children.Add(remove);
            row.Children.Add(cells);
            rows.Children.Add(new Border
            {
                Child = row,
                Background = new SolidColorBrush(Color.FromArgb(0x80, 0x0B, 0x08, 0x10)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x60, 0x5A, 0x46, 0x70)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 6, 8, 0),
                Margin = new Thickness(0, 0, 0, 6),
            });
        }

        StackPanel actions = new();
        actions.Children.Add(Act("+ Route", "Add a modulation route", () => song.AddSynthSection(block, "mod")));
        Border card = Skin.Card("mod", "Modulation", actions, rows, accent);
        card.Margin = new Thickness(0, 0, 12, 12);
        AutomationProperties.SetName(card, "Modulation matrix");
        return card;
    }

    private static StackPanel Labelled(string name, FrameworkElement field)
    {
        StackPanel cell = new() { Margin = new Thickness(0, 0, 4, 6) };
        cell.Children.Add(new TextBlock { Text = name, FontSize = 11, Margin = new Thickness(0, 0, 0, 2) });
        cell.Children.Add(field);
        return cell;
    }

    // an editable box with the destinations the block can name (one list: SynthEditing.ModDestinationList)
    private ComboBox DestinationCell(SectionNode m)
    {
        string value = Value(m, "to");
        BlockNode? node = song.Parsed?.Blocks.FirstOrDefault(b => b.Name == block);
        IReadOnlyList<string> destinations = node is null ? [] : SynthEditing.ModDestinationList(node, type);
        ComboBox box = new() { ItemsSource = destinations, IsEditable = true, Text = value, Margin = new Thickness(0, 0, 6, 4), MinWidth = 90, MinHeight = 24 };
        AutomationProperties.SetName(box, $"to of {m.Path}");
        string sent = value;
        void Commit()
        {
            string text = box.Text.Trim();
            if (text == sent) return;
            sent = text;
            if (text.Length == 0) song.RemoveParameter(block, m.Path + ".to");
            else song.SetParameter(block, m.Path + ".to", text);
        }

        box.DropDownClosed += (_, _) => Commit();
        box.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) Commit(); };
        box.LostKeyboardFocus += (_, _) => Commit();
        return box;
    }

    private TextBox Cell(string path, string name, string value)
    {
        TextBox box = new() { Text = value, Margin = new Thickness(0, 0, 6, 4), MinWidth = 90 };
        AutomationProperties.SetName(box, $"{name} of {path}");
        string sent = value;
        void Commit()
        {
            string text = box.Text.Trim();
            if (text == sent) return;
            sent = text;
            if (text.Length == 0) song.RemoveParameter(block, path + "." + name);
            else song.SetParameter(block, path + "." + name, text);
        }

        box.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) Commit(); };
        box.LostKeyboardFocus += (_, _) => Commit();
        return box;
    }

    // the drawing of an envelope, an LFO or a filter from the written values (a picture of the options, not of the output of the engine)
    private static Border? Curve(SectionNode s, Color accent)
    {
        const double w = 300, h = 70;
        List<Point> points = [];
        switch (s.Kind)
        {
            case "env" or "amp":
                foreach ((double x, double y) in SynthEditing.Envelope(
                    SynthEditing.Number(Value(s, "attack"), 5),
                    SynthEditing.Number(Value(s, "decay"), 300),
                    SynthEditing.Number(Value(s, "sustain"), 80) / 100,
                    SynthEditing.Number(Value(s, "release"), 200)))
                {
                    points.Add(new Point(x * w, h - (y * h)));
                }

                break;
            case "osc" when (Value(s, "wave").Length > 0 ? Value(s, "wave") : "saw") is "saw" or "square" or "sine" or "triangle":
                string wave = Value(s, "wave").Length > 0 ? Value(s, "wave") : "saw";
                // three periods of the written wave (a picture of the choice, not of the output)
                for (int i = 0; i <= 240; i++) points.Add(new Point(i * w / 240, h - (SynthEditing.Lfo(wave, (3.0 * i / 240) + 0.0001) * h)));
                break;
            case "lfo":
                string shape = Value(s, "shape").Length > 0 ? Value(s, "shape") : "sine";
                for (int i = 0; i <= 120; i++) points.Add(new Point(i * w / 120, h - (SynthEditing.Lfo(shape, 2.0 * i / 120) * h)));
                break;
            case "filter":
                string type = Value(s, "type").Length > 0 ? Value(s, "type") : "lowpass";
                double cutoff = SynthEditing.Number(Value(s, "cutoff"), 2000), res = SynthEditing.Number(Value(s, "resonance"), 10) / 100;
                for (int i = 0; i <= 120; i++)
                {
                    double hz = 20 * Math.Pow(1000, i / 120.0);
                    double db = Math.Clamp(SynthEditing.FilterDb(type, cutoff, res, hz), -48, 18);
                    points.Add(new Point(i * w / 120, h - ((db + 48) / 66 * h)));
                }

                break;
            default:
                return null;
        }

        Polyline line = new()
        {
            Points = new PointCollection(points),
            StrokeThickness = 2,
            Stroke = new SolidColorBrush(accent),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { ShadowDepth = 0, BlurRadius = 6, Color = accent, Opacity = 0.8 },
        };
        Canvas plot = new() { Width = w, Height = h };
        plot.Children.Add(line);
        // a scope screen: near black, a faint grid, the curve in the colour of the section, stretched to the width of the module
        Grid screen = new() { Background = ScopeGrid() };
        screen.Children.Add(new Viewbox { Child = plot, Stretch = Stretch.Fill, Margin = new Thickness(4) });
        Border frame = new()
        {
            Height = 84,
            Background = new SolidColorBrush(Color.FromRgb(0x07, 0x05, 0x0A)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x2C, 0x24, 0x36)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Margin = new Thickness(0, 0, 0, 8),
            Child = screen,
        };
        AutomationProperties.SetName(frame, "Curve of " + s.Path);
        return frame;
    }

    private static DrawingBrush ScopeGrid()
    {
        GeometryGroup lines = new();
        lines.Children.Add(new LineGeometry(new Point(0, 0), new Point(32, 0)));
        lines.Children.Add(new LineGeometry(new Point(0, 0), new Point(0, 21)));
        DrawingBrush brush = new(new GeometryDrawing(null, new Pen(new SolidColorBrush(Color.FromArgb(0x16, 255, 255, 255)), 1), lines))
        {
            TileMode = TileMode.Tile,
            Viewport = new Rect(0, 0, 32, 21),
            ViewportUnits = BrushMappingMode.Absolute,
            Viewbox = new Rect(0, 0, 32, 21),
            ViewboxUnits = BrushMappingMode.Absolute,
        };
        brush.Freeze();
        return brush;
    }
}
