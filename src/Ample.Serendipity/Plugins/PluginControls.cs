using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Ample.Language;
using Ample.Serendipity.Controls;

namespace Ample.Serendipity.Plugins;

/// <summary>
/// The controls of a plugin, drawn by the Studio from what the plugin declares (knob, slider, choice, toggle, groups, an XY pad); no code of the plugin runs.
/// A change writes the parameter's line in the block; the right-click menu takes the line away again (back to the preset).
/// </summary>
public static class PluginControls
{
    /// <summary>The most parameters a quick list or a generated page shows.</summary>
    public const int MaxQuick = 32;

    /// <summary>A plugin with more parameters than this gets a search instead of one page with all of them.</summary>
    public const int LargePlugin = 64;

    /// <summary>The sections of the quick panel: every parameter that is not advanced, by group.</summary>
    /// <param name="plugin">The plugin.</param>
    /// <returns>The sections.</returns>
    public static IReadOnlyList<PluginSection> QuickSections(InstalledPlugin plugin)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        // a plugin with hundreds of parameters shows the first 32 here; the rest is reached by search in the editor window
        return [.. plugin.Params.Where(p => !p.Advanced).Take(MaxQuick).GroupBy(p => p.Group).Select(g => new PluginSection(g.Key, [.. g.Select(p => p.Id)], []))];
    }

    /// <summary>The pages of the editor window: the plugin's own, else one page with every parameter by group.</summary>
    /// <param name="plugin">The plugin.</param>
    /// <returns>The pages.</returns>
    public static IReadOnlyList<PluginPage> Pages(InstalledPlugin plugin)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        List<PluginPage> pages = [.. plugin.Pages];
        HashSet<string> shown = [.. pages.SelectMany(p => p.Sections).SelectMany(s => s.Params.Concat(s.Pad))];
        List<PluginParam> rest = [.. plugin.Params.Where(p => !shown.Contains(p.Id)).Take(plugin.Params.Count > LargePlugin ? MaxQuick : int.MaxValue)];
        if (rest.Count > 0)
        {
            pages.Add(new PluginPage(pages.Count == 0 ? "Parameters" : "More",
                [.. rest.GroupBy(p => p.Group).Select(g => new PluginSection(g.Key, [.. g.Select(p => p.Id)], []))]));
        }

        return pages;
    }

    /// <summary>How a parameter is shown when the plugin does not say.</summary>
    /// <param name="p">The parameter.</param>
    /// <returns>knob, slider, choice or toggle.</returns>
    public static string ControlOf(PluginParam p)
    {
        ArgumentNullException.ThrowIfNull(p);
        return PluginControlHints.Resolve(p).Kind switch { "fader" => "slider", "rotary" or "wave" => "choice", var kind => kind };
    }

    /// <summary>Draws sections.</summary>
    /// <param name="plugin">The plugin.</param>
    /// <param name="sections">What to show.</param>
    /// <param name="line">What a line of the block says.</param>
    /// <param name="commit">Writes lines as one change; an empty value takes a line away.</param>
    /// <param name="ui">What the block says about the look, by parameter id.</param>
    /// <param name="configure">Opens the dialog of a control, or null.</param>
    /// <param name="learn">Makes a control learnable, or null.</param>
    /// <param name="block">The block, for the menu of MIDI Learn.</param>
    /// <returns>The panel.</returns>
    public static FrameworkElement Build(InstalledPlugin plugin, IReadOnlyList<PluginSection> sections, Func<string, string> line,
        Action<IReadOnlyList<(string Name, string Value)>> commit, IReadOnlyDictionary<string, UiSpec>? ui = null,
        Action<PluginParam>? configure = null, LearnHook? learn = null, string? block = null)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        ArgumentNullException.ThrowIfNull(sections);
        Dictionary<string, double> values;
        try
        {
            values = PluginValues.Resolve(plugin, line);
        }
        catch (Ample.Core.Abstractions.AmpleException error)
        {
            return new TextBlock { Text = error.Message + " Correct it in the lines above.", TextWrapping = TextWrapping.Wrap, Foreground = Paint(0xE8, 0x80, 0x80), Margin = new Thickness(6) };
        }

        StackPanel root = new() { Margin = new Thickness(4) };
        AutomationProperties.SetName(root, "Plugin controls");
        HashSet<string> inSettings = SettingsNames(line);
        foreach (PluginSection section in Regroup(plugin, sections, ui))
        {
            StackPanel box = new();
            if (section.Title.Length > 0) box.Children.Add(new TextBlock
            {
                Text = section.Title,
                FontWeight = FontWeights.SemiBold,
                Foreground = Paint(0xF1, 0xF1, 0xF1),
                Margin = new Thickness(0, 6, 0, 2)
            });
            WrapPanel items = new();
            if (section.Pad.Count == 2 && Find(plugin, section.Pad[0]) is { } x && Find(plugin, section.Pad[1]) is { } y) items.Children.Add(Pad(x, y, values, commit, plugin.LineOf));
            foreach (string id in section.Params)
            {
                if (Find(plugin, id) is { } p)
                {
                    bool written = inSettings.Contains(p.Id) || line(plugin.LineOf(p.Id)).Length > 0;
                    items.Children.Add(Control(p, values[p.Id], written, commit, plugin.LineOf, ui?.GetValueOrDefault(p.Id), configure, learn, block));
                }
            }

            box.Children.Add(items);
            root.Children.Add(box);
        }

        return root;
    }

    /// <summary>The names a <c>settings</c> line sets: their controls count as written, like a line of their own, and use the same <c>ui</c> look.</summary>
    /// <param name="line">What a line of the block says.</param>
    /// <returns>The parameter ids.</returns>
    internal static HashSet<string> SettingsNames(Func<string, string> line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return [.. line("settings").Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(p => p.IndexOf('=', StringComparison.Ordinal)).Zip(
            line("settings").Split(' ', StringSplitOptions.RemoveEmptyEntries), (at, pair) => at > 0 ? pair[..at] : string.Empty).Where(n => n.Length > 0)];
    }

    /// <summary>The control of a parameter as a line would make it, drawn at its default value (the preview of the control dialog).</summary>
    /// <param name="p">The parameter.</param>
    /// <param name="said">What the line says.</param>
    /// <returns>The control, with its caption.</returns>
    internal static FrameworkElement Preview(PluginParam p, UiSpec said) => Control(p, p.Default, false, _ => { }, id => id, said);

    /// <summary>What the <c>ui</c> section of a block says about its parameters, by parameter id; lines that cannot be read are left out.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The specs.</returns>
    public static IReadOnlyDictionary<string, UiSpec> UiOf(BlockNode? block, AmpleDocument? song = null, IReadOnlyDictionary<string, string>? project = null)
    {
        Dictionary<string, UiSpec> found = new(StringComparer.Ordinal);
        string pluginId = block?.Parameters.LastOrDefault(x => x.Name == "plugin")?.Value.Trim().Trim('"') ?? string.Empty;
        foreach ((string key, string words) in project ?? new Dictionary<string, string>())
        {
            if (!key.StartsWith(pluginId + "/", StringComparison.Ordinal)) continue;
            UiSpec spec = PluginUi.Parse(words, out string? bad);
            if (bad is null) found[key[(pluginId.Length + 1)..]] = spec;
        }

        if (song is not null && song.ParameterUi.TryGetValue(pluginId, out IReadOnlyDictionary<string, string>? said))
        {
            foreach ((string name, string words) in said)
            {
                UiSpec spec = PluginUi.Parse(words, out string? bad);
                if (bad is null) found[name] = PluginUi.Merge(found.GetValueOrDefault(name), spec);
            }
        }

        foreach (Parameter line in block?.Sections.Where(s => s.Kind == "ui").SelectMany(s => s.Parameters) ?? [])
        {
            UiSpec spec = PluginUi.Parse(line.Value, out string? bad);
            if (bad is null) found[line.Name] = PluginUi.Merge(found.GetValueOrDefault(line.Name), spec);
        }

        return found;
    }

    /// <summary>The sections with the parameters moved under the group a <c>ui</c> line names; the order of the parameters and of the first appearance of a group is kept.</summary>
    /// <param name="plugin">The plugin.</param>
    /// <param name="sections">The sections as the plugin gives them.</param>
    /// <param name="ui">What the block says, by parameter id.</param>
    /// <returns>The sections to draw.</returns>
    public static IReadOnlyList<PluginSection> Regroup(InstalledPlugin plugin, IReadOnlyList<PluginSection> sections, IReadOnlyDictionary<string, UiSpec>? ui)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        ArgumentNullException.ThrowIfNull(sections);
        if (ui is null || !ui.Values.Any(u => !string.IsNullOrWhiteSpace(u.Group))) return sections;
        List<(string Title, List<string> Ids)> groups = [];
        List<PluginSection> result = [];
        foreach (PluginSection section in sections)
        {
            if (section.Pad.Count > 0) result.Add(new PluginSection(section.Title, [], section.Pad));
            foreach (string id in section.Params)
            {
                string title = ui.TryGetValue(id, out UiSpec? said) && !string.IsNullOrWhiteSpace(said.Group) ? said.Group.Trim() : section.Title;
                int at = groups.FindIndex(g => g.Title == title);
                if (at < 0)
                {
                    groups.Add((title, []));
                    at = groups.Count - 1;
                }

                groups[at].Ids.Add(id);
            }
        }

        return [.. result, .. groups.Select(g => new PluginSection(g.Title, g.Ids, []))];
    }

    // the tint goes to the control itself (or to the control inside the stack of a caption and a control)
    private static void Tint(FrameworkElement made, string? color)
    {
        if (!PluginUi.TryColor(color, out (byte R, byte G, byte B) rgb)) return;
        Color tint = Color.FromRgb(rgb.R, rgb.G, rgb.B);
        foreach (UIElement part in made is Panel panel ? panel.Children.Cast<UIElement>() : [made])
        {
            switch (part)
            {
                case Knob k: k.Tint = tint; break;
                case FaderControl f: f.Accent = tint; break;
                case ToggleControl t: t.Accent = tint; break;
                case RotarySwitchControl r: r.Accent = tint; break;
                case WaveSelectControl w: w.Accent = tint; break;
            }
        }
    }

    private static PluginParam? Find(InstalledPlugin plugin, string id) => plugin.Params.FirstOrDefault(p => p.Id == id);

    private static SolidColorBrush Paint(byte r, byte g, byte b) => new(Color.FromRgb(r, g, b));

    private static string Number(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);

    private static int Decimals(PluginParam p) => p.Step >= 1 ? 0 : p.Max - p.Min >= 20 ? 1 : 2;

    private static FrameworkElement Control(PluginParam p, double value, bool written, Action<IReadOnlyList<(string Name, string Value)>> commit, Func<string, string> lineOf,
        UiSpec? said, Action<PluginParam>? configure = null, LearnHook? learn = null, string? block = null)
    {
        string name = lineOf(p.Id);
        ResolvedControl look = PluginControlHints.Resolve(p, said is null ? null : PluginControlHints.From(said));
        void Write(double v)
        {
            double snapped = p.Step is { } step ? p.Min + (Math.Round((v - p.Min) / step) * step) : v;
            commit([(name, PluginSchema.Text(p.ToSchema(), Math.Round(Math.Clamp(snapped, p.Min, p.Max), 4)))]);
        }

        TextBlock caption = new()
        {
            Text = look.Label,
            FontSize = 11,
            Foreground = written ? Paint(0x2D, 0xE2, 0xFF) : Paint(0x9D, 0x9D, 0x9D),
            MaxWidth = 150,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        FrameworkElement made, inner;
        Action<double, string>? show = null;
        double Read(string text) => SectionRows.Number(text) ?? value;
        Func<double>? turned = null;   // what a fader or a knob shows now: those get the menu of every control
        switch (look.Kind)
        {
            case "rotary":
                RotarySwitchControl rotary = new() { Labels = p.Labels ?? [], Index = (int)Math.Round(value - p.Min), Alt = look.Alt };
                rotary.Changed += index => Write(p.Min + index);
                inner = rotary;
                made = Stack(caption, rotary);
                break;
            case "wave":
                WaveSelectControl wave = new() { Shapes = WaveShapes(p), Index = (int)Math.Round(value - p.Min), Alt = look.Alt };
                wave.Changed += index => Write(p.Min + index);
                inner = wave;
                made = Stack(caption, wave);
                break;
            case "toggle":
                ToggleControl toggle = new() { IsOn = value >= 0.5, Alt = look.Alt };
                toggle.Toggled += on => Write(on ? p.Max : p.Min);
                inner = toggle;
                made = Stack(caption, toggle);
                break;
            case "fader":
                FaderControl fader = new() { Horizontal = true, Alt = look.Alt, Position = (value - look.Min) / Math.Max(1e-9, look.Max - look.Min), Width = 150 };
                TextBlock shown = new() { Text = Number(value) + (p.Unit is null ? string.Empty : " " + p.Unit), FontSize = 11, Foreground = Paint(0xF1, 0xF1, 0xF1) };
                fader.Moving += at => shown.Text = Number(Math.Round(look.Min + (at * (look.Max - look.Min)), Decimals(p))) + (p.Unit is null ? string.Empty : " " + p.Unit);
                fader.Committed += at => Write(look.Min + (at * (look.Max - look.Min)));
                show = (_, text) =>
                {
                    fader.Position = (Read(text) - look.Min) / Math.Max(1e-9, look.Max - look.Min);
                    shown.Text = text;
                };
                inner = fader;
                made = Stack(caption, fader, shown);
                turned = () => Math.Round(look.Min + (fader.Position * (look.Max - look.Min)), Decimals(p));
                break;
            default:
                Knob knob = new(look.Label, value, look.Min, look.Max, p.Unit ?? string.Empty, Decimals(p)) { Width = 84, Height = 80 };
                knob.Committed += Write;
                made = inner = knob;
                turned = () => knob.Value;
                break;
        }

        bool learns = learn?.Invoke(inner, name, show) == true;

        AutomationProperties.SetName(made, p.Name);
        made.Margin = new Thickness(0, 2, 10, 4);
        Tint(made, look.Color);
        if (Math.Abs(look.Scale - 1) > 1e-9) made.LayoutTransform = new ScaleTransform(look.Scale, look.Scale);
        made.ToolTip = (p.Doc ?? p.Name) + $"\n{name}: {Number(p.Min)} to {Number(p.Max)}" + (written
            ? "\nWritten in the block. Right-click: back to the preset." : "\nFrom the preset or the plugin.");
        ContextMenu menu = new();
        if (written)
        {
            MenuItem reset = new() { Header = "Back to the preset" };
            reset.Click += (_, _) => commit([(name, string.Empty)]);
            menu.Items.Add(reset);
        }

        if (configure is not null)
        {
            MenuItem more = new() { Header = "Control…" };
            more.Click += (_, _) => configure(p);
            menu.Items.Add(more);
        }

        // one menu for the control: what it is, then what this block adds, then MIDI Learn
        if (menu.Items.Count > 0 || turned is not null)
        {
            inner.ContextMenu = null;
            if (learns && block is not null) LearnMenu.Into(menu, () => new LearnTarget(block, name));
            made.ContextMenu = menu;
        }

        if (turned is { } now)
        {
            string unit = p.Unit ?? string.Empty;
            ControlMenu.Attach(made, () => new ControlFacts(look.Label, () => ControlMenu.CopiedText(now(), unit), () => now(), Write)
            {
                Unit = unit,
                Min = look.Min,
                Max = look.Max,
                NoCurve = "A value of a plugin gets no curve from here.",
            });
        }

        return made;
    }

    // the shapes of a wave parameter, from the names of its choices (a name that is no shape is drawn as noise)
    private static List<WaveShape> WaveShapes(PluginParam p) =>
        [.. (p.Labels ?? []).Select(name => name.ToLowerInvariant() switch
        {
            var n when n.Contains("sin", StringComparison.Ordinal) => WaveShape.Sine,
            var n when n.Contains("tri", StringComparison.Ordinal) => WaveShape.Triangle,
            var n when n.Contains("saw", StringComparison.Ordinal) => WaveShape.Saw,
            var n when n.Contains("pulse", StringComparison.Ordinal) => WaveShape.Pulse,
            var n when n.Contains("squ", StringComparison.Ordinal) => WaveShape.Square,
            _ => WaveShape.Noise,
        })];

    private static StackPanel Stack(params UIElement[] children)
    {
        StackPanel panel = new();
        foreach (UIElement child in children) panel.Children.Add(child);
        return panel;
    }

    // one pad for two parameters: left to right is the first, bottom to top the second; written when the button is let go
    private static FrameworkElement Pad(PluginParam x, PluginParam y, IReadOnlyDictionary<string, double> values, Action<IReadOnlyList<(string Name, string Value)>> commit,
        Func<string, string> lineOf)
    {
        const double Side = 130;
        System.Windows.Shapes.Ellipse dot = new() { Width = 12, Height = 12, Fill = Paint(0x2D, 0xE2, 0xFF), IsHitTestVisible = false };
        Canvas canvas = new() { Width = Side, Height = Side, Background = Paint(0x2D, 0x2D, 0x30), Cursor = Cursors.Cross };
        canvas.Children.Add(dot);
        Point at = new((values[x.Id] - x.Min) / Math.Max(1e-9, x.Max - x.Min), (values[y.Id] - y.Min) / Math.Max(1e-9, y.Max - y.Min));
        void Place()
        {
            Canvas.SetLeft(dot, (at.X * Side) - 6);
            Canvas.SetTop(dot, ((1 - at.Y) * Side) - 6);
        }

        void Move(Point p)
        {
            at = new Point(Math.Clamp(p.X / Side, 0, 1), Math.Clamp(1 - (p.Y / Side), 0, 1));
            Place();
        }

        Place();
        canvas.MouseLeftButtonDown += (_, e) => { canvas.CaptureMouse(); Move(e.GetPosition(canvas)); };
        canvas.MouseMove += (_, e) => { if (canvas.IsMouseCaptured) Move(e.GetPosition(canvas)); };
        canvas.MouseLeftButtonUp += (_, _) =>
        {
            if (!canvas.IsMouseCaptured) return;
            canvas.ReleaseMouseCapture();
            commit([
                (lineOf(x.Id), Number(Math.Round(x.Min + (at.X * (x.Max - x.Min)), Decimals(x)))),
                (lineOf(y.Id), Number(Math.Round(y.Min + (at.Y * (y.Max - y.Min)), Decimals(y)))),
            ]);
        };
        AutomationProperties.SetName(canvas, x.Name + " and " + y.Name);
        StackPanel panel = Stack(new TextBlock { Text = $"{x.Name} → · {y.Name} ↑", FontSize = 11, Foreground = Paint(0x9D, 0x9D, 0x9D) }, canvas);
        panel.Margin = new Thickness(0, 2, 12, 4);
        return panel;
    }
}
