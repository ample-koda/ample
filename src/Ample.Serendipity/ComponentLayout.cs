using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The mini layout of a component (plan/native-studio-gaps.md F5, docs/language/19-components.md "Layout and live preview", <c>web/lib/component-values.mjs</c>):
/// knobs, sliders, switches, choices, an xy pad, a curve, readouts and fields in rows, columns and titled groups, drawn in the Properties panel (and so in the
/// controls window of a block, the native popup). A value is written the way a component writes it (tight: <c>35%</c>, <c>-3dB</c>; a String choice in quotes);
/// an xy pad writes both axes as one change.
/// </summary>
public static class ComponentLayout
{
    private static readonly Dictionary<string, (double Min, double Max, double Step)> TypeRanges = new(StringComparer.Ordinal)
    {
        ["Percent"] = (0, 100, 1),
        ["Probability"] = (0, 100, 1),
        ["Gain"] = (-60, 12, 0.5),
        ["Frequency"] = (20, 20000, 1),
        ["Velocity"] = (1, 127, 1),
        ["Octave"] = (-4, 4, 1),
        ["Int"] = (0, 100, 1),
        ["Float"] = (0, 100, 0.1),
        ["Number"] = (0, 100, 0.1),
    };

    private static readonly Dictionary<string, (byte R, byte G, byte B)> Tints = new(StringComparer.Ordinal)
    {
        ["accent"] = (0x00, 0x7A, 0xCC),
        ["green"] = (0x4E, 0xC9, 0x7A),
        ["yellow"] = (0xE5, 0xC0, 0x7B),
        ["orange"] = (0xF5, 0x9E, 0x4A),
        ["red"] = (0xF4, 0x87, 0x71),
        ["pink"] = (0xF0, 0x6E, 0xC8),
        ["purple"] = (0xB1, 0x80, 0xF0),
        ["blue"] = (0x5F, 0xB3, 0xFF),
        ["teal"] = (0x4F, 0xD1, 0xC5),
        ["gray"] = (0x9D, 0x9D, 0x9D),
    };

    /// <summary>The component a block is an instance of (the version it asked for, else the one the spec shows), or null for a block of the catalogue.</summary>
    /// <param name="document">The song.</param>
    /// <param name="node">The block.</param>
    /// <param name="template">The template the block is shown with.</param>
    public static ComponentDefinition? DefinitionOf(AmpleDocument? document, BlockNode node, TemplateSpec template)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(template);
        if (document is null || !template.Component) return null;
        List<ComponentDefinition> family = [.. document.Components.Concat(document.ImportedComponents).Where(c => c.Name == node.Type)];
        if (family.Count == 0) return null;
        if (node.Class == "pinned" && node.Version.Length > 0 && VersionRequest.TryParse(node.Version, out VersionRequest request)
            && ComponentVersions.Pick(family, request) is { } pinned)
        {
            return pinned;
        }

        return family.FirstOrDefault(c => c.Version.ToString() == template.Version) ?? family.FirstOrDefault(c => c.Current) ?? family[^1];
    }

    /// <summary>True when a layout needs the drawn controls: any item that is not the plain field of the panel.</summary>
    public static bool UsesLayout(IReadOnlyList<ComponentUiNode> nodes) => (nodes ?? []).Any(n => n.Kind != "field");

    /// <summary>The properties a layout shows (they leave the standard rows; a meter names an output, not a property).</summary>
    public static ISet<string> PropertiesIn(IReadOnlyList<ComponentUiNode> nodes)
    {
        HashSet<string> names = new(StringComparer.Ordinal);
        foreach (ComponentUiNode n in nodes ?? [])
        {
            if (n.Property is not null && n.Kind != "meter") names.Add(n.Property);
            if (n.Second is not null) names.Add(n.Second);
            names.UnionWith(PropertiesIn(n.Children));
        }

        return names;
    }

    /// <summary>The range, step, decimals and scale of a number property: its attributes, else what its type usually means.</summary>
    public static (double Min, double Max, double Step, int Decimals, bool Log) RangeOf(ComponentProperty property)
    {
        ArgumentNullException.ThrowIfNull(property);
        ComponentControl control = ComponentControl.Of(property);
        string type = property.Type.TrimEnd('?');
        (double min, double max, double step) = TypeRanges.GetValueOrDefault(type, (0, 100, 1));
        min = control.Min ?? min;
        max = control.Max is double hi && hi > min ? hi : Math.Max(max, min + 1);
        step = control.Step is double s && s > 0 ? s : step;
        int decimals = step >= 1 ? 0 : Math.Min(4, (int)Math.Ceiling(-Math.Log10(step)));
        return (min, max, step, decimals, type == "Frequency" && min > 0);
    }

    /// <summary>A number as a component writes it: at most four decimals and the unit right after it (35%, -3dB).</summary>
    public static string NumberText(double value, string? unit) => Knob.Format(value, 4) + (unit ?? string.Empty);

    /// <summary>The number of a value as written (a unit after it is ignored); the fallback when there is none.</summary>
    public static double NumberOf(string? text, double fallback) =>
        EffectMath.Number(new Dictionary<string, string> { ["v"] = text ?? string.Empty }, "v", fallback);

    /// <summary>The points of a curve value, x:y pairs from 0 to 1 ("0:0 0.5:1 1:0"); two points (0:0, 1:1) when there are fewer than two.</summary>
    public static IReadOnlyList<Point> CurvePoints(string? text)
    {
        List<Point> points = [];
        foreach (string pair in (text ?? string.Empty).Trim().Trim('"').Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] xy = pair.Split(':');
            if (xy.Length == 2 && double.TryParse(xy[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double x)
                && double.TryParse(xy[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double y) && double.IsFinite(x) && double.IsFinite(y))
            {
                points.Add(new Point(EffectMath.Clamp(x, 0, 1), EffectMath.Clamp(y, 0, 1)));
            }
        }

        return points.Count >= 2 ? points : [new Point(0, 0), new Point(1, 1)];
    }

    /// <summary>The text of curve points, in quotes.</summary>
    public static string CurveText(IEnumerable<Point> points) =>
        "\"" + string.Join(' ', points.Select(p => Knob.Format(p.X, 3) + ":" + Knob.Format(p.Y, 3))) + "\"";

    /// <summary>Draws a layout.</summary>
    /// <param name="definition">The component.</param>
    /// <param name="nodes">The items of the layout.</param>
    /// <param name="values">The values of the block as written.</param>
    /// <param name="commit">Writes one or more properties as one change.</param>
    /// <param name="audition">Hears a value while a knob turns (the live chain), or null.</param>
    /// <param name="jam">The button that opens the note roll of a Notes property, or null.</param>
    /// <param name="level">The level 0..1 a meter shows (its property, or null for the block's output) while the block runs live, null when it does not.</param>
    /// <param name="auditionMany">Hears several values as one change while an xy pad moves, or null.</param>
    /// <param name="learn">Makes a control learnable, or null.</param>
    public static FrameworkElement Build(ComponentDefinition definition, IReadOnlyList<ComponentUiNode> nodes, IReadOnlyDictionary<string, string> values,
        Action<IReadOnlyList<(string Name, string Value)>> commit, Func<string, string, bool>? audition = null, Func<string?, double?>? level = null,
        Func<string, FrameworkElement?>? jam = null, Func<IReadOnlyList<(string Name, string Value)>, bool>? auditionMany = null,
        LearnHook? learn = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(commit);
        Dictionary<string, ComponentProperty> properties = definition.Properties.GroupBy(p => p.Name).ToDictionary(g => g.Key, g => g.Last(), StringComparer.Ordinal);
        string ValueOf(ComponentProperty p) => values.TryGetValue(p.Name, out string? v) ? v : p.Default ?? string.Empty;
        static string LabelOf(ComponentUiNode n, ComponentProperty p)
        {
            if (n.Label is { } own) return own;
            return p.Attributes.FirstOrDefault(a => a.Name == "DisplayName") is { Args.Count: > 0 } d ? d.Args[0].Trim().Trim('"') : p.Name;
        }

        FrameworkElement? Widget(ComponentUiNode n)
        {
            if (n.Kind == "meter")
            {
                return Labelled(n.Label ?? n.Property ?? "meter", MeterWidget(n.Property, level));
            }

            if (n.Property is null || !properties.TryGetValue(n.Property, out ComponentProperty? p)) return null;
            ComponentControl control = ComponentControl.Of(p);
            string value = ValueOf(p);
            string label = LabelOf(n, p);
            switch (n.Kind)
            {
                case "knob":
                    {
                        var r = RangeOf(p);
                        Knob knob = new(label, NumberOf(value, r.Min), r.Min, r.Max, control.Unit ?? string.Empty, r.Decimals, r.Log);
                        double size = n.Size switch { "s" => 52, "l" => 80, _ => 64 };
                        knob.Width = size;
                        knob.Height = size + 16;
                        knob.Previewed += v => audition?.Invoke(p.Name, NumberText(v, control.Unit));   // F5: heard while it turns when the block runs live
                        knob.Committed += v => commit([(p.Name, NumberText(v, control.Unit))]);
                        learn?.Invoke(knob, p.Name);
                        return knob;
                    }

                case "slider":
                    {
                        var r = RangeOf(p);
                        return Labelled(label, SettledSlider(label, NumberOf(value, r.Min), r.Min, r.Max, r.Step, r.Decimals, control.Unit, v => commit([(p.Name, NumberText(v, control.Unit))]),
                            v => audition?.Invoke(p.Name, NumberText(v, control.Unit)), learn is null ? null : (s, own) => learn(s, p.Name, null, own)));
                    }

                case "toggle":
                    {
                        bool on = value.Trim() == "true";
                        ToggleButton toggle = new() { IsChecked = on, Content = on ? "On" : "Off", MinWidth = 44, Margin = new Thickness(0, 0, 6, 0), Padding = new Thickness(6, 1, 6, 1) };
                        AutomationProperties.SetName(toggle, label);
                        toggle.Click += (_, _) => commit([(p.Name, toggle.IsChecked == true ? "true" : "false")]);
                        bool now = on;
                        learn?.Invoke(toggle, p.Name, null, new LearnValue(() => now ? 1 : 0, place => now = place >= 0.5, () => commit([(p.Name, now ? "true" : "false")])) { IsSwitch = true });
                        StackPanel line = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 8, 3) };
                        line.Children.Add(toggle);
                        line.Children.Add(Caption(label));
                        return line;
                    }

                case "choice":
                    {
                        bool quoted = p.Type.TrimEnd('?') == "String";
                        IReadOnlyList<string> options = control.Kind == "toggle" ? ["false", "true"] : control.Options;
                        string current = value.Trim().Trim('"');
                        ComboBox choice = new() { ItemsSource = options, SelectedItem = options.Contains(current) ? current : null, MinWidth = 90 };
                        AutomationProperties.SetName(choice, label);
                        choice.SelectionChanged += (_, _) =>
                        {
                            if (choice.SelectedItem is string chosen && chosen != current) commit([(p.Name, quoted ? "\"" + chosen + "\"" : chosen)]);
                        };
                        return Labelled(label, choice);
                    }

                case "jam":
                    return control.Kind == "notes" ? jam?.Invoke(p.Name) : null;

                case "xy":
                    {
                        if (n.Second is null || !properties.TryGetValue(n.Second, out ComponentProperty? q)) return null;
                        return Labelled(n.Label ?? $"{p.Name} / {q.Name}", XyPad(p, q, ValueOf(p), ValueOf(q), commit,
                            auditionMany ?? (all => all.All(v => audition?.Invoke(v.Name, v.Value) == true)), learn));
                    }

                case "readout":
                    return Labelled(label, new TextBlock { Text = value.Trim().Trim('"'), Foreground = EffectPlot.Paint(0xF1, 0xF1, 0xF1) });

                case "curve":
                    return Labelled(label, CurveEditor(label, value, text => commit([(p.Name, text)])));

                default:
                    return Labelled(label, Field(label, value, text => commit([(p.Name, text)])));
            }
        }

        UIElement[] Draw(IReadOnlyList<ComponentUiNode> items) => [.. items.Select(n => (UIElement?)(n.Kind switch
        {
            "card" => null,
            "row" => Tinted(n, Panel(new WrapPanel(), Draw(n.Children))),
            "column" => Tinted(n, Panel(new StackPanel(), Draw(n.Children))),
            "group" => Tinted(n, Group(n.Label ?? string.Empty, Draw(n.Children))),
            _ => Widget(n) is { } made ? Tinted(n, made) : null,
        })).OfType<UIElement>()];

        StackPanel root = Panel(new StackPanel { Margin = new Thickness(6, 4, 6, 6) }, Draw(nodes));
        AutomationProperties.SetName(root, "Controls");
        return root;
    }

    private static T Panel<T>(T panel, IEnumerable<UIElement> children)
        where T : Panel
    {
        foreach (UIElement child in children) panel.Children.Add(child);
        return panel;
    }

    private static TextBlock Caption(string text) => new()
    {
        Text = text,
        Foreground = EffectPlot.Paint(0x9D, 0x9D, 0x9D),
        FontSize = 11,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(0, 0, 0, 2),
    };

    // F5: the meter of a layout: a bar that follows the level of the block in the live chain (twenty times a second while it is shown), empty while it does not run live
    private static Border MeterWidget(string? property, Func<string?, double?>? level)
    {
        Border fill = new() { Width = 0, HorizontalAlignment = HorizontalAlignment.Left, Background = EffectPlot.Paint(0x4E, 0xC9, 0xB0) };
        Border bar = new()
        {
            Width = 120,
            Height = 10,
            Background = EffectPlot.Paint(0x2D, 0x2D, 0x30),
            BorderBrush = EffectPlot.Paint(0x3F, 0x3F, 0x46),
            BorderThickness = new Thickness(1),
            ToolTip = $"The level of {property ?? "the block"}: it moves while the block runs live (Live, or Listen live)",
            Child = fill,
        };
        AutomationProperties.SetName(bar, "Meter " + (property ?? "level"));
        if (level is null) return bar;
        DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(50) };
        timer.Tick += (_, _) =>
        {
            double? now = level(property);
            fill.Width = 118 * Math.Clamp(now ?? 0, 0, 1);
            AutomationProperties.SetItemStatus(bar, now is double v ? v.ToString("0.00", CultureInfo.InvariantCulture) : "not live");
        };
        bar.Loaded += (_, _) => timer.Start();
        bar.Unloaded += (_, _) => timer.Stop();
        return bar;
    }

    private static StackPanel Labelled(string label, FrameworkElement control)
    {
        StackPanel item = new() { Margin = new Thickness(0, 3, 10, 3) };
        item.Children.Add(Caption(label));
        item.Children.Add(control);
        return item;
    }

    private static Border Group(string title, IEnumerable<UIElement> children)
    {
        StackPanel inside = new();
        TextBlock legend = new() { Text = title, FontWeight = FontWeights.SemiBold, Foreground = EffectPlot.Paint(0xF1, 0xF1, 0xF1), Margin = new Thickness(0, 0, 0, 2) };
        AutomationProperties.SetName(legend, title);
        inside.Children.Add(legend);
        foreach (UIElement child in children) inside.Children.Add(child);
        Border box = new()
        {
            Child = inside,
            BorderBrush = EffectPlot.Paint(0x3F, 0x3F, 0x46),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(3),
            Padding = new Thickness(6, 3, 6, 4),
            Margin = new Thickness(0, 3, 0, 3),
        };
        AutomationProperties.SetName(box, title);
        return box;
    }

    private static T Tinted<T>(ComponentUiNode n, T element)
        where T : FrameworkElement
    {
        if (n.Tint is not { } tint) return element;
        Color? colour = Tints.TryGetValue(tint, out var c) ? StudioTheme.Rgb(c.R, c.G, c.B)
            : tint.Length == 7 && tint[0] == '#' && uint.TryParse(tint[1..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgb)
                ? Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb)
                : null;
        if (colour is not { } shade) return element;
        SolidColorBrush brush = new(shade);
        brush.Freeze();
        if (element is Border border) border.BorderBrush = brush;
        else element.SetValue(TextElement.ForegroundProperty, brush);
        return element;
    }

    // a slider that writes when it rests: after a drag, a key or a change from UI Automation (never once per pixel)
    private static FrameworkElement SettledSlider(
        string label, double value, double min, double max, double step, int decimals, string? unit, Action<double> commit, Action<double>? hear = null,
        Action<Slider, LearnValue>? learn = null)
    {
        Slider slider = new() { Minimum = min, Maximum = max, Value = value, SmallChange = step, LargeChange = (max - min) / 10, Width = 140, VerticalAlignment = VerticalAlignment.Center };
        if (step > 0) { slider.TickFrequency = step; slider.IsSnapToTickEnabled = (max - min) / step <= 2000; }
        AutomationProperties.SetName(slider, label);
        TextBlock shown = new() { Text = Knob.Format(value, decimals) + (unit ?? string.Empty), Foreground = EffectPlot.Paint(0xF1, 0xF1, 0xF1), Margin = new Thickness(6, 0, 0, 0), MinWidth = 44 };
        double committed = value;
        DispatcherTimer settle = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(300) };
        void Commit()
        {
            settle.Stop();
            double now = Math.Round(slider.Value, decimals);
            if (now == committed) return;
            committed = now;
            commit(now);
        }

        settle.Tick += (_, _) =>
        {
            if (Mouse.LeftButton != MouseButtonState.Pressed) Commit();
        };
        slider.ValueChanged += (_, e) =>
        {
            shown.Text = Knob.Format(e.NewValue, decimals) + (unit ?? string.Empty);
            if (Math.Round(e.NewValue, decimals) != Math.Round(e.OldValue, decimals)) hear?.Invoke(Math.Round(e.NewValue, decimals));   // heard before it is written
            settle.Stop();
            settle.Start();
        };
        slider.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, _) => Commit()));
        // the slider writes by itself when it rests, so a MIDI control moves the slider
        learn?.Invoke(slider, new LearnValue(() => (slider.Value - min) / (max - min), place => slider.Value = min + (place * (max - min)), Commit)
        {
            Text = () => shown.Text,
            Range = new MidiLive.ParameterRange(min, max, unit ?? string.Empty, decimals, false),
        });
        StackPanel line = new() { Orientation = Orientation.Horizontal };
        line.Children.Add(slider);
        line.Children.Add(shown);
        return line;
    }

    // an xy pad over two number properties: a drag writes both in one change; the two sliders under it are the keyboard and UI Automation face
    private static FrameworkElement XyPad(
        ComponentProperty px, ComponentProperty py, string xText, string yText, Action<IReadOnlyList<(string Name, string Value)>> commit,
        Func<IReadOnlyList<(string Name, string Value)>, bool> hear, LearnHook? learn = null)
    {
        var rx = RangeOf(px);
        var ry = RangeOf(py);
        string? ux = ComponentControl.Of(px).Unit, uy = ComponentControl.Of(py).Unit;
        double x = NumberOf(xText, rx.Min), y = NumberOf(yText, ry.Min);
        double startX = x, startY = y;
        EffectPlot pad = new($"{px.Name} and {py.Name}", 160, 110, (dc, _) =>
        {
            Pen grid = new(EffectPlot.Paint(0x3F, 0x3F, 0x46), 1);
            dc.DrawLine(grid, new Point(80, 4), new Point(80, 106));
            dc.DrawLine(grid, new Point(4, 55), new Point(156, 55));
        })
        { MaxWidth = 200 };
        Point Place() => new(6 + (EffectMath.Normalize(x, rx.Min, rx.Max, rx.Log) * 148), 104 - (EffectMath.Normalize(y, ry.Min, ry.Max, ry.Log) * 98));
        void Done()
        {
            List<(string, string)> changes = [];
            if (Math.Round(x, rx.Decimals) != Math.Round(startX, rx.Decimals)) changes.Add((px.Name, NumberText(Math.Round(x, rx.Decimals), ux)));
            if (Math.Round(y, ry.Decimals) != Math.Round(startY, ry.Decimals)) changes.Add((py.Name, NumberText(Math.Round(y, ry.Decimals), uy)));
            if (changes.Count == 0) return;
            (startX, startY) = (x, y);
            commit(changes);
        }

        pad.Add(new PlotHandle(
            "point",
            Place,
            p =>
            {
                x = EffectMath.Denormalize((p.X - 6) / 148, rx.Min, rx.Max, rx.Log);
                y = EffectMath.Denormalize((104 - p.Y) / 98, ry.Min, ry.Max, ry.Log);
                hear([(px.Name, NumberText(Math.Round(x, rx.Decimals), ux)), (py.Name, NumberText(Math.Round(y, ry.Decimals), uy))]);   // both axes as one change
            },
            (dx, dy) =>
            {
                x = EffectMath.Clamp(x + (dx * rx.Step), rx.Min, rx.Max);
                y = EffectMath.Clamp(y + (dy * ry.Step), ry.Min, ry.Max);
            },
            Done));
        StackPanel column = new();
        column.Children.Add(pad);
        column.Children.Add(SettledSlider(px.Name, x, rx.Min, rx.Max, rx.Step, rx.Decimals, ux, v => commit([(px.Name, NumberText(v, ux))]), v => hear([(px.Name, NumberText(v, ux))]),
            learn is null ? null : (s, own) => learn(s, px.Name, null, own)));
        column.Children.Add(SettledSlider(py.Name, y, ry.Min, ry.Max, ry.Step, ry.Decimals, uy, v => commit([(py.Name, NumberText(v, uy))]), v => hear([(py.Name, NumberText(v, uy))]),
            learn is null ? null : (s, own) => learn(s, py.Name, null, own)));
        return column;
    }

    // a curve of points from 0 to 1: drag a point (between its neighbours), written in quotes when the drag ends
    private static FrameworkElement CurveEditor(string label, string value, Action<string> commit)
    {
        List<Point> points = [.. CurvePoints(value)];
        string start = CurveText(points);
        EffectPlot plot = new(label + " curve", 240, 120, (dc, _) =>
        {
            dc.DrawGeometry(null, new Pen(EffectPlot.Paint(0x5F, 0xB3, 0xFF), 2), EffectPlot.Line(points.Select(p => new Point(6 + (p.X * 228), 114 - (p.Y * 108)))));
        })
        { MaxWidth = 300 };
        for (int i = 0; i < points.Count; i++)
        {
            int index = i;
            void MoveTo(double nx, double ny)
            {
                double low = index == 0 ? 0 : points[index - 1].X, high = index == points.Count - 1 ? 1 : points[index + 1].X;
                points[index] = new Point(EffectMath.Clamp(nx, low, high), EffectMath.Clamp(ny, 0, 1));
            }

            plot.Add(new PlotHandle(
                $"point {index + 1}",
                () => new Point(6 + (points[index].X * 228), 114 - (points[index].Y * 108)),
                p => MoveTo((p.X - 6) / 228, (114 - p.Y) / 108),
                (dx, dy) => MoveTo(points[index].X + (dx * 0.01), points[index].Y + (dy * 0.01)),
                () =>
                {
                    string now = CurveText(points);
                    if (now == start) return;
                    start = now;
                    commit(now);
                }));
        }

        return plot;
    }

    // the standard field of a property: Enter or leaving it writes the text
    private static TextBox Field(string label, string value, Action<string> commit)
    {
        TextBox box = new() { Text = value, MinWidth = 120 };
        AutomationProperties.SetName(box, label);
        string sent = value;
        void Commit()
        {
            string text = box.Text.Trim();
            if (text == sent.Trim()) return;
            sent = text;
            commit(text);
        }

        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Commit(); e.Handled = true; }
        };
        box.LostKeyboardFocus += (_, _) => Commit();
        return box;
    }
}
