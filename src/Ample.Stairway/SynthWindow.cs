using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Ample.Language;

namespace Ample.Stairway;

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
    private string? selectedLink;
    private readonly Dictionary<string, Border> cards = [];
    private bool diagramWired;
    private readonly ComboBox presets = new() { MinWidth = 130, Margin = new Thickness(0, 0, 8, 6) };
    private readonly ComboBox kinds = new() { MinWidth = 90, Margin = new Thickness(0, 0, 4, 6) };

    /// <summary>Initializes a new instance of the <see cref="SynthWindow"/> class.</summary>
    /// <param name="song">The song.</param>
    /// <param name="block">The synth block.</param>
    public SynthWindow(SongDocument song, string block, string type = "synth")
    {
        this.type = type;
        this.song = song ?? throw new ArgumentNullException(nameof(song));
        this.block = block;
        Title = (type == "sampler" ? "Sampler: " : "Synth: ") + block;
        Width = 820;
        Height = 760;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        AutomationProperties.SetName(this, (type == "sampler" ? "Sampler " : "Synth ") + block);
        presets.ItemsSource = SynthEditing.Presets.Keys.ToList();
        AutomationProperties.SetName(presets, "Patch preset");
        Button apply = Act("Use preset", "Replace sections with the preset", () => { if (presets.SelectedItem is string p) song.ApplySynthPreset(block, p); });
        kinds.ItemsSource = (type == "sampler" ? SynthEditing.NewSamplerSections : SynthEditing.NewSections).Keys.ToList();
        kinds.SelectedIndex = 0;
        AutomationProperties.SetName(kinds, "Kind of section");
        Button add = Act("Add section", "Add a section", () => { if (kinds.SelectedItem is string k) song.AddSynthSection(block, k); });
        WrapPanel bar = new() { Margin = new Thickness(12, 10, 12, 4) };
        System.Windows.Controls.Primitives.ToggleButton advanced = new() { Content = "Advanced", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 6, 6) };
        advanced.ToolTip = "Raw text input";
        AutomationProperties.SetName(advanced, "Advanced");
        advanced.Click += (_, _) => { globalRaw = advanced.IsChecked == true; Refresh(); };
        foreach (UIElement e in type == "sampler" ? new UIElement[] { kinds, add, advanced } : [presets, apply, kinds, add, advanced]) bar.Children.Add(e);
        DockPanel root = new();
        DockPanel.SetDock(bar, Dock.Top);
        root.Children.Add(bar);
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

    private static Button Act(string text, string tip, Action run)
    {
        Button b = new() { Content = text, ToolTip = tip, Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(10, 3, 10, 3) };
        AutomationProperties.SetName(b, text);
        b.Click += (_, _) => run();
        return b;
    }

    private BlockNode? Node => song.Parsed?.Blocks.FirstOrDefault(b => b.Name == block && b.Type == type);

    private static string Value(SectionNode s, string name) => s.Parameters.LastOrDefault(p => p.Name == name)?.Value ?? string.Empty;

    /// <summary>Draws the window again from the song text.</summary>
    public void Refresh()
    {
        body.Children.Clear();
        cards.Clear();
        if (type == "sampler") RefreshSamplerHeader();
        if (Node is not { Sections.Count: > 0 } node)
        {
            body.Children.Add(new TextBlock { Text = $"{block} is not a {type} block with sections.", TextWrapping = TextWrapping.Wrap });
            return;
        }

        IReadOnlyList<SectionSpec> specs = song.Spec.Templates.TryGetValue(type, out TemplateSpec? t) ? t.Sections : [];
        if (type == "synth" && FmGraph.Of(node, specs) is { Any: true } fm) body.Children.Add(FmHeader(fm));
        foreach (SectionNode s in node.Sections.Where(s => s.Kind != "mod")) body.Children.Add(SectionGroup(s, specs.FirstOrDefault(x => x.Kind == s.Kind)));
        List<SectionNode> mods = [.. node.Sections.Where(s => s.Kind == "mod")];
        if (mods.Count == 0) return;
        body.Children.Add(MatrixTable(mods));
        SectionSpec? modSpec = specs.FirstOrDefault(x => x.Kind == "mod");
        foreach (SectionNode m in mods)
        {
            // The options the table has no column for (curve, smoothing and the rest), written or not.
            WrapPanel more = new() { Margin = new Thickness(0, 0, 0, 6) };
            foreach (string name in SynthEditing.OptionNames(m, modSpec).Except(MatrixColumns, StringComparer.Ordinal)) more.Children.Add(OptionBox(m.Path, name, Value(m, name)));
            if (more.Children.Count > 0) body.Children.Add(Themed(new GroupBox { Header = m.Path + " more options", Content = more, Padding = new Thickness(8) }));
        }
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
        bool envCard = !(globalRaw || rawCards.Contains(s.Path)) && OptionCardLogic.EnvelopeOptions.All(n => spec?.Options.Any(o => o.Name == n) == true);
        if (!(envCard && s.Kind is "env" or "amp") && Curve(s) is { } curve) inner.Children.Add(curve);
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
            foreach (string name in SynthEditing.OptionNames(s, spec)) options.Children.Add(OptionBox(s.Path, name, Value(s, name), spec?.Options.FirstOrDefault(o => o.Name == name)?.Choices));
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
            if (envCard)
            {
                double Num(string name, double fallback) => SynthEditing.Number(all.FirstOrDefault(r => r.Name == name) is { } row && row.Value.Length > 0 ? row.Value : row0(name), fallback);
                string row0(string name) => all.FirstOrDefault(r => r.Name == name)?.Default ?? string.Empty;
                EnvEditor env = new() { Accent = accent };
                env.SetValues(Num("attack", 5), Num("decay", 300), Num("sustain", 80), Num("release", 200));
                string p = s.Path;
                env.Commit += v => song.SetParameters(block,
                [(p + ".attack", SectionRows.Written(v.A, "ms")), (p + ".decay", SectionRows.Written(v.D, "ms")),
                 (p + ".sustain", SectionRows.Written(v.S, "%")), (p + ".release", SectionRows.Written(v.R, "ms"))]);
                if (displays.Children.Count == 1) displays.Children[0].SetValue(Grid.ColumnSpanProperty, 1);
                Display(env);
                shown = [.. shown.Where(r => !OptionCardLogic.EnvelopeOptions.Contains(r.Name))];
            }

            if (drawn) shown = [.. shown.Where(r => r.Name != "points")];
            WrapPanel knobs = new();
            foreach (SectionRow r in shown)
            {
                WrapPanel target = OptionCardLogic.KindOf(r) == OptionControlKind.Slider ? knobs : options;
                target.Children.Add(OptionCard.Cell(r, (path, text) => song.SetParameter(block, path, text), Act2, false, accent));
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

        inner.Children.Add(Act("Remove " + s.Path, "Remove section", () => song.RemoveSynthSection(block, s.Path)));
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

    private static GroupBox Themed(GroupBox box)
    {
        box.SetResourceReference(Control.ForegroundProperty, "Text");   // the default group box colour is dark on the dark window
        return box;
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

    private GroupBox MatrixTable(List<SectionNode> mods)
    {
        Grid grid = new();
        string[] heads = ["slot", "from", "to", "amount", "via", string.Empty];
        for (int c = 0; c < heads.Length; c++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = c == 5 ? GridLength.Auto : new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (int c = 0; c < heads.Length; c++)
        {
            TextBlock h = new() { Text = heads[c], FontWeight = FontWeights.SemiBold, Margin = new Thickness(2, 0, 6, 4) };
            Grid.SetColumn(h, c);
            grid.Children.Add(h);
        }

        for (int r = 0; r < mods.Count; r++)
        {
            SectionNode m = mods[r];
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            UIElement[] cells =
            [
                new TextBlock { Text = m.Path, Margin = new Thickness(2, 0, 6, 4), VerticalAlignment = VerticalAlignment.Center },
                Cell(m.Path, "from", Value(m, "from")), DestinationCell(m), Cell(m.Path, "amount", Value(m, "amount")), Cell(m.Path, "via", Value(m, "via")),
                Act("Remove", "Remove slot", () => song.RemoveSynthSection(block, m.Path)),
            ];
            for (int c = 0; c < cells.Length; c++)
            {
                Grid.SetRow(cells[c], r + 1);
                Grid.SetColumn(cells[c], c);
                grid.Children.Add(cells[c]);
            }
        }

        GroupBox group = Themed(new GroupBox { Header = "Modulation matrix", Content = grid, Margin = new Thickness(0, 0, 0, 8), Padding = new Thickness(8) });
        AutomationProperties.SetName(group, "Modulation matrix");
        return group;
    }

    // an editable box with the destinations the block can name (one list: SynthEditing.ModDestinationList)
    private ComboBox DestinationCell(SectionNode m)
    {
        string value = Value(m, "to");
        BlockNode? node = song.Parsed?.Blocks.FirstOrDefault(b => b.Name == block);
        IReadOnlyList<string> destinations = node is null ? [] : SynthEditing.ModDestinationList(node, type);
        ComboBox box = new() { ItemsSource = destinations, IsEditable = true, Text = value, Margin = new Thickness(0, 0, 6, 4), MinWidth = 150, MinHeight = 24 };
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
    private static Border? Curve(SectionNode s)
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

        Polyline line = new() { Points = new PointCollection(points), StrokeThickness = 1.5, Margin = new Thickness(4) };
        line.SetResourceReference(Shape.StrokeProperty, "Text");
        Border frame = new()
        {
            Width = w + 8,
            Height = h + 8,
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 0, 6),
            Child = line,
        };
        frame.BorderBrush = Brushes.Gray;
        AutomationProperties.SetName(frame, "Curve of " + s.Path);
        return frame;
    }
}
