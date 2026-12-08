using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Ample.Stairway;

/// <summary>The controls of the option cards: one factory by kind of control, data-driven from the template (no option is named here).</summary>
public static class OptionCard
{
    /// <summary>The width of every cell, so that the controls of a card line up in columns.</summary>
    public const double CellWidth = 140;

    private static readonly string[] CommonWaves = ["sine", "triangle", "saw", "square", "white", "drawn"];

    private static readonly Dictionary<string, string> WaveIcons = new(StringComparer.Ordinal)
    {
        ["sine"] = "M0,9 C4,-3 8,-3 12,9 C16,21 20,21 24,9",
        ["triangle"] = "M0,9 L6,0 L18,18 L24,9",
        ["saw"] = "M0,16 L12,2 L12,16 L24,2",
        ["square"] = "M0,16 L0,2 L12,2 L12,16 L24,16 L24,2",
        ["white"] = "M0,9 L3,2 L5,16 L8,5 L11,14 L14,3 L17,15 L20,6 L24,10",
        ["drawn"] = "M0,14 L5,4 L10,12 L15,3 L20,15 L24,8",
    };
    /// <summary>Builds the control of one option with its name and the unit. A long press or a right click opens the menu of the option.</summary>
    /// <param name="row">The option.</param>
    /// <param name="commit">Writes a value (path, text).</param>
    /// <param name="act">Runs a menu action (id, path): remove, reset, raw.</param>
    /// <param name="advanced">True when the card shows raw text input.</param>
    /// <returns>The cell.</returns>
    public static FrameworkElement Cell(SectionRow row, Action<string, string> commit, Action<string, string> act, bool advanced, Color accent = default)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (accent == default) accent = Colors.DeepSkyBlue;
        FrameworkElement cell = OptionCardLogic.KindOf(row) == OptionControlKind.Slider ? KnobCell(row, commit, accent) : LabeledCell(row, commit);
        return ContextActions.Attach(cell, () => OptionCardLogic.MenuActions(row, advanced), id => act(id, row.Path));
    }

    /// <summary>The automation name of the control of an option, "name of section" (as the old text boxes were named): <c>cutoff of filter1</c>.</summary>
    /// <param name="row">The option.</param>
    /// <returns>The name.</returns>
    public static string AutomationName(SectionRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        int dot = row.Path.LastIndexOf('.');
        return dot < 0 ? row.Name : row.Name + " of " + row.Path[..dot];
    }

    /// <summary>The raw text cell of an option (the Advanced mode): name and a text box.</summary>
    /// <param name="row">The option.</param>
    /// <param name="commit">Writes a value (path, text).</param>
    /// <returns>The cell.</returns>
    public static FrameworkElement RawCell(SectionRow row, Action<string, string> commit)
    {
        ArgumentNullException.ThrowIfNull(row);
        TextBlock name = new() { Text = row.Name, FontSize = 11, Margin = new Thickness(0, 0, 0, 3) };
        name.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        AutomationValueBox box = new() { Text = row.Value, MinHeight = 32, VerticalContentAlignment = VerticalAlignment.Center };
        if (row.Value.Length == 0 && row.Default is { Length: > 0 }) box.ToolTip = "Default " + row.Default;
        void Send() { if (box.Text.Trim() is { Length: > 0 } t && t != row.Value) commit(row.Path, t); }
        box.LostKeyboardFocus += (_, _) => Send();
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) Send(); };
        box.ValueSetByAutomation += Send;   // a value set through UI Automation commits at once
        AutomationProperties.SetName(box, AutomationName(row));
        StackPanel cell = new() { Margin = new Thickness(0, 0, 10, 8), Width = CellWidth };
        cell.Children.Add(name);
        cell.Children.Add(box);
        return cell;
    }

    private static FrameworkElement LabeledCell(SectionRow row, Action<string, string> commit)
    {
        TextBlock name = new() { Text = row.Name, Margin = new Thickness(0, 0, 0, 3), FontSize = 11 };
        name.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        bool wide = OptionCardLogic.KindOf(row) is OptionControlKind.Segmented or OptionControlKind.Range || row.Name == "wave";
        StackPanel cell = new() { Margin = new Thickness(0, 0, 10, 10) };
        // a wide cell (the wave icons, a row of choices) takes what the card gives, up to its width: in a narrow card it wraps instead of running out of the card
        if (wide) cell.MaxWidth = row.Name == "wave" ? 3 * CellWidth : 2 * CellWidth;
        else cell.Width = CellWidth;
        cell.Children.Add(name);
        FrameworkElement editor = Editor(row, commit);
        editor.MinHeight = Math.Max(editor.MinHeight, 40);
        cell.Children.Add(editor);
        return cell;
    }

    private static FrameworkElement KnobCell(SectionRow r, Action<string, string> commit, Color accent)
    {
        double start = SectionRows.NumberIn(r.Value, r.Unit) ?? SectionRows.NumberIn(r.Default ?? string.Empty, r.Unit) ?? r.Min ?? 0;
        bool log = OptionCardLogic.IsLog(r);
        double lo = r.Min ?? 0, hi = r.Max ?? 1;
        double Val(double position) => log ? LogScale.ToValue(position, lo, hi) : lo + (position * (hi - lo));
        double Pos(double value) => log ? LogScale.ToPosition(value, lo, hi) : hi > lo ? Math.Clamp((value - lo) / (hi - lo), 0, 1) : 0;
        string Show(double position) => SectionRows.Written(Val(position), r.Unit);
        KnobControl knob = new() { Accent = accent, Position = Pos(start), HorizontalAlignment = HorizontalAlignment.Center };
        AutomationValueBox lcd = new()
        {
            Text = SectionRows.Written(start, r.Unit),
            Width = 80,
            Height = 24,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 12,
            TextAlignment = TextAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Foreground = new SolidColorBrush(Color.FromRgb((byte)Math.Min(255, accent.R + 70), (byte)Math.Min(255, accent.G + 70), (byte)Math.Min(255, accent.B + 70))),
            Background = Skin.Vertical(Color.FromArgb(0xC0, 0, 0, 0), Color.FromArgb(0x80, 0, 0, 0)),
            BorderBrush = Skin.Vertical(Color.FromArgb(0xB0, 0, 0, 0), Color.FromArgb(0x50, 255, 255, 255)),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { ShadowDepth = 0, BlurRadius = 6, Color = accent, Opacity = 0.35 },
            ToolTip = r.Doc.Length > 0 ? r.Doc : null,
            Margin = new Thickness(0, 4, 0, 0),
        };
        string Compose(string text) => SectionRows.NumberIn(text, r.Unit) is double v && !text.Contains('/', StringComparison.Ordinal) ? SectionRows.Written(v, r.Unit) : text;
        knob.Moving += p => lcd.Text = Show(p);
        knob.Committed += p => commit(r.Path, Show(p));
        void Send()
        {
            string t = lcd.Text.Trim();
            if (t.Length == 0 || t == Show(knob.Position)) return;
            commit(r.Path, Compose(t));
            if (SectionRows.NumberIn(t, r.Unit) is double v) knob.Position = Pos(v);
        }

        lcd.LostKeyboardFocus += (_, _) => Send();
        lcd.KeyDown += (_, e) => { if (e.Key == Key.Enter) Send(); };
        lcd.ValueSetByAutomation += Send;   // a value set through UI Automation commits at once
        TextBlock name = new() { Text = r.Name, HorizontalAlignment = HorizontalAlignment.Center, FontSize = 11, Margin = new Thickness(0, 2, 0, 0) };
        name.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        AutomationProperties.SetName(knob, AutomationName(r) + " knob");
        AutomationProperties.SetName(lcd, AutomationName(r));
        StackPanel cell = new() { Width = 92, Margin = new Thickness(0, 0, 6, 10) };
        cell.Children.Add(knob);
        cell.Children.Add(name);
        cell.Children.Add(lcd);
        return cell;
    }

    private static string? Pick(SectionRow r) =>
        r.Choices!.Contains(r.Value) ? r.Value : r.Choices.Contains(r.Default ?? string.Empty) ? r.Default : null;

    private static FrameworkElement Editor(SectionRow r, Action<string, string> commit)
    {
        if (r.Name == "wave" && r.Choices is { } wc && CommonWaves.All(wc.Contains)) return WaveButtons(r, commit);
        switch (OptionCardLogic.KindOf(r))
        {
            case OptionControlKind.Range:
                bool isKeys = r.Name == "keys";
                int lo = isKeys ? 0 : 1, hi = 127;
                string current = r.Value.Length > 0 ? r.Value : r.Default ?? string.Empty;
                if (!OptionCardLogic.TryRange(current, lo, hi, out int rangeLow, out int rangeHigh)) { rangeLow = lo; rangeHigh = hi; }
                RangeStrip strip = new(lo, hi, isKeys, rangeLow, rangeHigh) { HorizontalAlignment = HorizontalAlignment.Stretch };
                strip.Name(AutomationName(r));
                TextBlock readout = new() { Text = Range(rangeLow, rangeHigh, isKeys), FontSize = 11, Margin = new Thickness(0, 3, 0, 0) };
                readout.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
                strip.Moving += (x, y) => readout.Text = Range(x, y, isKeys);
                strip.Committed += (x, y) => commit(r.Path, x == y ? x.ToString(System.Globalization.CultureInfo.InvariantCulture) : x + "-" + y);
                StackPanel rangeBox = new();
                rangeBox.Children.Add(strip);
                rangeBox.Children.Add(readout);
                return rangeBox;
            case OptionControlKind.Toggle:
                string state = r.Value.Length > 0 ? r.Value : r.Default ?? "off";
                ToggleButton sw = new() { Template = Skin.Lit(), Content = state, IsChecked = state == "on", MinWidth = 72, HorizontalAlignment = HorizontalAlignment.Left };
                sw.Checked += (_, _) => commit(r.Path, "on");   // Checked and Unchecked also come from the Toggle pattern, which raises no Click
                sw.Unchecked += (_, _) => commit(r.Path, "off");
                AutomationProperties.SetName(sw, AutomationName(r));
                return sw;
            case OptionControlKind.Segmented:
                WrapPanel seg = new();   // wraps in a narrow card: a label is never cut off at the edge
                foreach (string choice in r.Choices!)
                {
                    ToggleButton b = new() { Template = Skin.Lit(), Content = choice, Padding = new Thickness(10, 2, 10, 2), MinHeight = 40 };
                    b.IsChecked = choice == r.Value || (r.Value.Length == 0 && choice == r.Default);
                    bool done = b.IsChecked == true;
                    b.Checked += (_, _) =>
                    {
                        if (!done) commit(r.Path, choice);   // also from the Toggle pattern, which raises no Click
                        done = true;
                    };
                    b.Click += (_, _) => b.IsChecked = true;   // a click on the chosen word keeps it chosen
                    AutomationProperties.SetName(b, AutomationName(r) + " " + choice);
                    seg.Children.Add(b);
                }

                return seg;
            case OptionControlKind.Dropdown:
                ComboBox combo = new() { ItemsSource = r.Choices, SelectedItem = Pick(r), MinWidth = 120, MinHeight = 24 };
                if (r.Value.Length == 0 && r.Default is not null) combo.ToolTip = "Default " + r.Default;
                combo.SelectionChanged += (_, _) => { if (combo.SelectedItem is string s && s != r.Value) commit(r.Path, s); };
                AutomationProperties.SetName(combo, AutomationName(r));
                return combo;
            default:
                string shownText = r.Value.Length > 0 ? r.Value : r.Default ?? string.Empty;
                AutomationValueBox box = new() { Text = shownText, MinWidth = 120, TextWrapping = TextWrapping.Wrap, VerticalContentAlignment = VerticalAlignment.Center };
                if (r.Value.Length == 0 && shownText.Length > 0) box.Opacity = 0.65;
                void Send() { if (box.Text.Trim() is { Length: > 0 } t && t != shownText) commit(r.Path, t); }
                box.LostKeyboardFocus += (_, _) => Send();
                box.KeyDown += (_, e) => { if (e.Key == Key.Enter) Send(); };
                box.ValueSetByAutomation += Send;   // a value set through UI Automation commits at once
                AutomationProperties.SetName(box, AutomationName(r));
                return box;
        }
    }

    private static readonly string[] NoteNames = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"];

    private static string Range(int low, int high, bool keys)
    {
        string Note(int n) => NoteNames[n % 12] + ((n / 12) - 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
        string text = low == high ? low.ToString(System.Globalization.CultureInfo.InvariantCulture) : low + "-" + high;
        return keys ? text + "  (" + Note(low) + (low == high ? string.Empty : " to " + Note(high)) + ")" : text;
    }

    private static FrameworkElement WaveButtons(SectionRow r, Action<string, string> commit)
    {
        string current = r.Value.Length > 0 ? r.Value : r.Default ?? string.Empty;
        WrapPanel icons = new();
        foreach (string wave in CommonWaves)
        {
            ToggleButton b = new()
            {
                Template = Skin.Lit(),
                Width = 40,
                Height = 40,
                Margin = new Thickness(0, 0, 4, 4),
                IsChecked = wave == current,
                ToolTip = wave,
                Content = new System.Windows.Shapes.Path { Data = Geometry.Parse(WaveIcons[wave]), Stroke = Brushes.White, StrokeThickness = 1.8, Width = 24, Height = 18, Stretch = Stretch.None },
            };
            ((System.Windows.Shapes.Path)b.Content).SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Text");
            b.Click += (_, _) => commit(r.Path, wave);
            AutomationProperties.SetName(b, "wave " + wave);
            icons.Children.Add(b);
        }

        List<string> more = [.. r.Choices!.Except(CommonWaves)];
        if (more.Count > 0)
        {
            bool extraOn = more.Contains(current);
            ToggleButton open = new() { Template = Skin.Lit(), Content = extraOn ? current : "more", Height = 40, MinWidth = 64, Margin = new Thickness(0, 0, 4, 4), IsChecked = extraOn };
            open.ToolTip = "More waves";
            open.Click += (_, _) =>
            {
                open.IsChecked = extraOn;
                ContextMenu menu = new() { PlacementTarget = open, Placement = PlacementMode.Bottom };
                foreach (string w in more)
                {
                    MenuItem item = new() { Header = w, MinHeight = 40, IsChecked = w == current };
                    item.Click += (_, _) => commit(r.Path, w);
                    menu.Items.Add(item);
                }

                menu.IsOpen = true;
            };
            AutomationProperties.SetName(open, "More waves");
            icons.Children.Add(open);
        }

        return icons;
    }

    /// <summary>The picker: a search box and a list of the options that are not shown, each with one line of the doc and the range.</summary>
    /// <param name="candidates">The options not shown.</param>
    /// <param name="picked">Called with the name that was picked.</param>
    /// <returns>The button that opens it.</returns>
    public static Button Picker(IReadOnlyList<SectionRow> candidates, Action<string> picked)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        Button open = new() { Content = "+ option", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 6, 0), IsEnabled = candidates.Count > 0 };
        AutomationProperties.SetName(open, "Add option");
        Popup popup = new() { PlacementTarget = open, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = false };
        TextBox search = new() { Margin = new Thickness(0, 0, 0, 4) };
        ListBox list = new() { MaxHeight = 300, Width = 360 };
        AutomationProperties.SetName(search, "Search options");
        void Fill()
        {
            list.Items.Clear();
            foreach (SectionRow r in OptionCardLogic.Search(candidates, search.Text))
            {
                StackPanel item = new();
                string range = OptionCardLogic.RangeText(r);
                item.Children.Add(new TextBlock { Text = range.Length > 0 ? r.Name + "   " + range : r.Name, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
                if (r.Doc.Length > 0) item.Children.Add(new TextBlock { Text = r.Doc, TextWrapping = TextWrapping.Wrap, Opacity = 0.75, Margin = new Thickness(0, 0, 0, 3) });
                list.Items.Add(new ListBoxItem { Content = item, Tag = r.Name, MinHeight = 40 });
            }
        }

        search.TextChanged += (_, _) => Fill();
        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedItem is not ListBoxItem { Tag: string n }) return;
            popup.IsOpen = false;
            picked(n);
        };
        StackPanel box = new() { Margin = new Thickness(8) };
        box.Children.Add(search);
        box.Children.Add(list);
        Border frame = new() { Child = box, BorderThickness = new Thickness(1), Padding = new Thickness(2) };
        frame.SetResourceReference(Border.BackgroundProperty, "Chrome");
        frame.SetResourceReference(Border.BorderBrushProperty, "Muted");
        popup.Child = frame;
        open.Click += (_, _) =>
        {
            search.Text = string.Empty;
            Fill();
            popup.IsOpen = true;
            search.Focus();
        };
        return open;
    }
}
