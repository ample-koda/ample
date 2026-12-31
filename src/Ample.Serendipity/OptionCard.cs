using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Ample.Language;

namespace Ample.Serendipity;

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
    /// <summary>
    /// Builds the control of one option with its name and the unit. A right click opens the menu of the option; on the knob it is the menu of the knob, with the lines
    /// of the option in it.
    /// </summary>
    /// <param name="row">The option.</param>
    /// <param name="commit">Writes a value (path, text).</param>
    /// <param name="act">Runs a menu action (id, path): remove, reset, raw.</param>
    /// <param name="advanced">True when the card shows raw text input.</param>
    /// <param name="accent">The colour of the knob.</param>
    /// <param name="hear">Lets the live chain hear a value while its knob turns (path, text), or null.</param>
    /// <param name="learn">Makes the knob or the switch learnable, or null.</param>
    /// <param name="song">The song, for the curve of an option that can follow one, or null.</param>
    /// <param name="block">The block, for the curve and the menu of MIDI Learn.</param>
    /// <param name="twins">Lets the other controls of the option follow the knob, and the knob them, or null.</param>
    /// <returns>The cell.</returns>
    public static FrameworkElement Cell(SectionRow row, Action<string, string> commit, Action<string, string> act, bool advanced, Color accent = default,
        Action<string, string>? hear = null, LearnHook? learn = null, SongDocument? song = null, string? block = null, OptionTwins? twins = null)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (accent == default) accent = Colors.DeepSkyBlue;
        bool learns = false;
        LearnHook? asked = learn is null ? null : (control, name, show, own) => learns = learn(control, name, show, own);
        FrameworkElement cell = OptionCardLogic.KindOf(row) == OptionControlKind.Slider
            ? KnobCell(row, commit, accent, hear, asked, song, block, twins, OptionLines) : LabeledCell(row, commit, asked, twins);
        // a curve or a control moves it: no line that takes the option away (SongDocument.WhyNoReset)
        bool Moved() => song is not null && block is not null && song.WhyNoReset(block, row.Path, row.Name) is not null;
        // reset and the curve are in the menu of every knob already
        IReadOnlyList<ControlMenuLine> OptionLines() =>
        [
            .. OptionCardLogic.MenuActions(row, advanced, Moved())
                .Where(a => a.Id is "raw" or "remove")
                .Select(a => new ControlMenuLine(a.Text, () => act(a.Id, row.Path), song?.IsReadOnly != true || a.Id == "raw")),
        ];

        Action<ContextMenu>? more = learns && block is not null ? menu => LearnMenu.Fill(menu, new LearnTarget(block, row.Path)) : null;
        if (song is null || block is null || song.WhyNoCurve(block, row.Path) is not null)
        {
            return ContextActions.Attach(cell, () => OptionCardLogic.MenuActions(row, advanced, Moved()), id => act(id, row.Path), more);
        }

        if (OptionCardLogic.KindOf(row) != OptionControlKind.Slider) CurveMark.Attach(cell, () => song.FollowsCurve(block, row.Path), () => song.EditAutomation(block, row.Path));
        return ContextActions.Attach(
            cell,
            () => [("curve", song.FollowsCurve(block, row.Path) ? "Edit automation…" : "Create automation clip"), .. OptionCardLogic.MenuActions(row, advanced, Moved())],
            id =>
            {
                if (id != "curve") act(id, row.Path);
                else if (song.FollowsCurve(block, row.Path)) song.EditAutomation(block, row.Path);
                else song.CreateCurve(block, row.Path);
            },
            more);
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
    /// <param name="twins">Lets the box follow the other controls of the option, or null.</param>
    /// <returns>The cell.</returns>
    public static FrameworkElement RawCell(SectionRow row, Action<string, string> commit, OptionTwins? twins = null)
    {
        ArgumentNullException.ThrowIfNull(row);
        TextBlock name = new() { Text = row.Name, FontSize = 11, Margin = new Thickness(0, 0, 0, 3) };
        name.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        AutomationValueBox box = new() { Text = row.Value, VerticalContentAlignment = VerticalAlignment.Center };
        EditorButtons.Field(box);
        if (row.Value.Length == 0 && row.Default is { Length: > 0 }) box.ToolTip = "Default " + row.Default;
        OptionFade fade = OptionFade.Of(row.Limits, row.Value, row.Default);
        OptionFadeLook.Apply(box, fade);
        OptionEntryBox.Attach(box, new OptionEntry(row.Limits, row.Value, tightPercent: false), text =>
        {
            OptionFadeLook.Moved(box, fade);
            commit(row.Path, text);
        });
        AutomationProperties.SetName(box, AutomationName(row));
        Follow(twins, row, box);
        StackPanel cell = new() { Margin = new Thickness(0, 0, 10, 8), Width = CellWidth };
        cell.Children.Add(name);
        cell.Children.Add(box);
        return cell;
    }

    // the box shows what the other controls of the option have; what a person types is left alone
    private static void Follow(OptionTwins? twins, SectionRow r, TextBox box) => twins?.Add(r.Path, box, (_, text) =>
    {
        if (!box.IsKeyboardFocusWithin) box.Text = text;
    });

    private static FrameworkElement LabeledCell(SectionRow row, Action<string, string> commit, LearnHook? learn, OptionTwins? twins)
    {
        TextBlock name = new() { Text = row.Name, Margin = new Thickness(0, 0, 0, 3), FontSize = 11 };
        name.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        bool wide = OptionCardLogic.KindOf(row) is OptionControlKind.Segmented or OptionControlKind.Range || row.Name == "wave";
        StackPanel cell = new() { Margin = new Thickness(0, 0, 10, 10) };
        // a wide cell (the wave icons, a row of choices) takes what the card gives, up to its width: in a narrow card it wraps instead of running out of the card
        if (wide) cell.MaxWidth = row.Name == "wave" ? 3 * CellWidth : 2 * CellWidth;
        else cell.Width = CellWidth;
        cell.Children.Add(name);
        FrameworkElement editor = Editor(row, commit, learn, twins);
        if (OptionCardLogic.KindOf(row) == OptionControlKind.Slider) editor.MinHeight = Math.Max(editor.MinHeight, 40);   // the others are compact: their own height
        cell.Children.Add(editor);
        return cell;
    }

    /// <summary>
    /// The live audition of a block's option knobs: a plain parameter (the main card) or an option inside a section (a dotted path) is heard while its knob turns
    /// when the block runs live (the preview places it in a copy of the block; nothing is written before the release).
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="preview">Hears a value (block, parameter or option path, value); the Studio passes <c>FuseChainHost.Preview</c>.</param>
    /// <returns>What a knob calls while it turns.</returns>
    public static Action<string, string> Hear(string block, Func<string, string, string, bool> preview)
    {
        ArgumentNullException.ThrowIfNull(preview);
        return (path, text) =>
        {
            if (Heard(path)) preview(block, path, text);
        };
    }

    /// <summary>Whether an option path can be heard while it turns: a plain parameter or an option inside a section, not an empty path.</summary>
    /// <param name="path">The path.</param>
    /// <returns>True when it is heard.</returns>
    public static bool Heard(string path) => !string.IsNullOrWhiteSpace(path);

    /// <summary>The value at a place of the knob of an option.</summary>
    /// <param name="r">The option.</param>
    /// <param name="place">0 to 1.</param>
    /// <returns>The value.</returns>
    internal static double ValueAt(SectionRow r, double place)
    {
        double lo = r.Min ?? 0, hi = r.Max ?? 1;
        return OptionCardLogic.IsLog(r) ? LogScale.ToValue(place, lo, hi) : lo + (place * (hi - lo));
    }

    /// <summary>The place of a value on the knob of an option.</summary>
    /// <param name="r">The option.</param>
    /// <param name="value">The value.</param>
    /// <returns>0 to 1.</returns>
    internal static double PlaceOf(SectionRow r, double value)
    {
        double lo = r.Min ?? 0, hi = r.Max ?? 1;
        return OptionCardLogic.IsLog(r) ? LogScale.ToPosition(value, lo, hi) : hi > lo ? Math.Clamp((value - lo) / (hi - lo), 0, 1) : 0;
    }

    private static FrameworkElement KnobCell(
        SectionRow r, Action<string, string> commit, Color accent, Action<string, string>? hear, LearnHook? learn, SongDocument? song, string? block,
        OptionTwins? twins, Func<IReadOnlyList<ControlMenuLine>> lines)
    {
        // one rule for every control (OptionValues): the knob and its box write only valid values; an invalid value in the song fades the cell (OptionFade)
        OptionFade fade = OptionFade.Of(r.Limits, r.Value, r.Default);
        double start = fade.Faded || r.Value.Length == 0 ? fade.Start : SectionRows.NumberIn(r.Value, r.Unit) is double written ? OptionValues.Nearest(r.Limits, written) : fade.Start;
        double Val(double position) => ValueAt(r, position);
        double Pos(double value) => PlaceOf(r, value);
        string Show(double position) => Written(r, Val(position));
        KnobControl knob = new() { Accent = accent, Position = Pos(start), HorizontalAlignment = HorizontalAlignment.Center };
        // a value outside the range, or one the knob cannot read, stands at another place: a move from there is a change
        knob.Differs = fade.Faded || (SectionRows.NumberIn(r.Value, r.Unit) is double given && (given < (r.Min ?? given) || given > (r.Max ?? given)));
        AutomationValueBox lcd = new()
        {
            Text = fade.Faded ? fade.Raw : Written(r, start),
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
        ControlMenu.Attach(knob, () => new ControlFacts(r.Name, () => Show(knob.Position), () => Val(knob.Position), v =>
        {
            knob.Position = Pos(v);
            commit(r.Path, Written(r, v));
        })
        {
            Unit = r.Unit ?? string.Empty,
            Min = r.Min ?? 0,
            Max = r.Max ?? 1,
            Default = SectionRows.NumberIn(r.Default ?? string.Empty, r.Unit),
            Song = song,
            Block = block,
            Parameter = r.Path,
            More = lines(),
        });
        StackPanel cell = new() { Width = 92, Margin = new Thickness(0, 0, 6, 10) };
        OptionEntry entry = new(r.Limits, lcd.Text, tightPercent: false);
        knob.Moving += p =>
        {
            OptionFadeLook.Moved(cell, fade);
            lcd.Text = Show(p);
            hear?.Invoke(r.Path, lcd.Text);   // heard while it turns when the block runs live (written on release)
            twins?.Turned(r.Path, knob, Val(p), lcd.Text);
        };
        string shownAtStart = lcd.Text;
        knob.Returned += () =>
        {
            lcd.Text = shownAtStart;
            if (block is not null) KnobTape.Back(block, r.Path);
        };
        knob.Committed += p =>
        {
            OptionFadeLook.Moved(cell, fade);
            string written = Show(p);
            entry.Wrote(written);
            commit(r.Path, written);
        };
        // a typed entry is written only when it is valid; Enter on an invalid one keeps it with the reason, Esc or leaving the box puts the value back
        TextBlock error = new()
        {
            FontSize = 10,
            TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(Color.FromRgb(0xF4, 0x47, 0x47)),
            Visibility = Visibility.Collapsed,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        OptionEntryBox.Attach(lcd, entry, text =>
        {
            OptionFadeLook.Moved(cell, fade);
            commit(r.Path, text);
            if (SectionRows.NumberIn(text, r.Unit) is double at) knob.Position = Pos(at);
        }, null, message =>
        {
            error.Text = message ?? string.Empty;
            error.Visibility = message is null ? Visibility.Collapsed : Visibility.Visible;
        });
        TextBlock name = new() { Text = r.Name, HorizontalAlignment = HorizontalAlignment.Center, FontSize = 11, Margin = new Thickness(0, 2, 0, 0) };
        name.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        learn?.Invoke(knob, r.Path, (place, text) =>
        {
            (knob.Position, lcd.Text) = (place, text);
            twins?.Turned(r.Path, knob, Val(place), text);
        });
        twins?.Add(r.Path, knob, (v, _) =>
        {
            knob.Position = Pos(v);   // a knob that is held keeps its own place
            if (!lcd.IsKeyboardFocusWithin) lcd.Text = Written(r, v);
        });
        AutomationProperties.SetName(knob, AutomationName(r) + " knob");
        AutomationProperties.SetName(lcd, AutomationName(r));
        OptionFadeLook.Apply(cell, fade);
        cell.Children.Add(knob);
        cell.Children.Add(name);
        cell.Children.Add(lcd);
        cell.Children.Add(error);
        return cell;
    }

    // a number as a knob writes it: two decimals below 100, whole numbers above (finer for a small range), always valid for the option
    internal static string Written(SectionRow r, double value)
    {
        string number = OptionValues.NearestText(r.Limits, value, Math.Abs(value) >= 100 ? 0 : 2);
        return r.Limits.WrittenUnit is { } unit ? number + " " + unit : number;
    }

    private static string? Pick(SectionRow r)
    {
        IReadOnlyList<string> choices = r.Choices ?? [];
        return choices.Contains(r.Value) ? r.Value : choices.Contains(r.Default ?? string.Empty) ? r.Default : null;
    }

    private static FrameworkElement Editor(SectionRow r, Action<string, string> commit, LearnHook? learn, OptionTwins? twins)
    {
        if (r.Name == "wave" && r.Choices is { } wc && CommonWaves.All(wc.Contains)) return WaveButtons(r, commit);
        switch (OptionCardLogic.KindOf(r))
        {
            case OptionControlKind.Range:
                bool isKeys = r.Name == "keys";
                int lo = isKeys ? 0 : 1, hi = 127;
                string current = r.Value.Length > 0 ? r.Value : r.Default ?? string.Empty;
                bool rangeBad = !OptionCardLogic.TryRange(current, lo, hi, out int rangeLow, out int rangeHigh);
                if (rangeBad) { rangeLow = lo; rangeHigh = hi; }
                RangeStrip strip = new(lo, hi, isKeys, rangeLow, rangeHigh) { HorizontalAlignment = HorizontalAlignment.Stretch };
                strip.SetAutomationName(AutomationName(r));
                TextBlock readout = new() { Text = Range(rangeLow, rangeHigh, isKeys), FontSize = 11, Margin = new Thickness(0, 3, 0, 0) };
                readout.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
                strip.Moving += (x, y) => readout.Text = Range(x, y, isKeys);
                StackPanel rangeBox = new();
                OptionFade rangeFade = OptionFade.Invalid(r.Value, rangeBad && r.Value.Length > 0, $"not a range from {lo} to {hi}");
                OptionFadeLook.Apply(rangeBox, rangeFade);
                strip.Committed += (x, y) =>
                {
                    OptionFadeLook.Moved(rangeBox, rangeFade);
                    commit(r.Path, x == y ? x.ToString(System.Globalization.CultureInfo.InvariantCulture) : x + "-" + y);
                };
                rangeBox.Children.Add(strip);
                rangeBox.Children.Add(readout);
                return rangeBox;
            case OptionControlKind.Toggle:
                string state = r.Value.Length > 0 ? r.Value : r.Default ?? "off";
                ToggleButton sw = new() { Content = state, IsChecked = state == "on", MinWidth = 44 };
                OptionFade switchFade = OptionFade.Of(r.Limits, r.Value, r.Default);
                OptionFadeLook.Apply(sw, switchFade);
                sw.Checked += (_, _) =>
                {
                    sw.Content = "on";
                    OptionFadeLook.Moved(sw, switchFade);
                    commit(r.Path, "on");   // Checked and Unchecked also come from the Toggle pattern, which raises no Click
                };
                sw.Unchecked += (_, _) =>
                {
                    sw.Content = "off";
                    OptionFadeLook.Moved(sw, switchFade);
                    commit(r.Path, "off");
                };
                AutomationProperties.SetName(sw, AutomationName(r));
                learn?.Invoke(sw, r.Path);
                return EditorButtons.Strip([sw]);   // one key, in the same look as the choice strips
            case OptionControlKind.Segmented:
                List<ToggleButton> keys = [];
                Border seg = new();   // the strip in the look of the project; filled below
                OptionFade segFade = OptionFade.Of(r.Limits, r.Value, r.Default);
                OptionFadeLook.Apply(seg, segFade);
                foreach (string choice in r.Choices!)
                {
                    ToggleButton b = new() { Content = choice };
                    b.IsChecked = choice == r.Value || (r.Value.Length == 0 && choice == r.Default);
                    bool done = b.IsChecked == true;
                    b.Checked += (_, _) =>
                    {
                        if (!done)
                        {
                            OptionFadeLook.Moved(seg, segFade);
                            commit(r.Path, choice);   // also from the Toggle pattern, which raises no Click
                        }

                        done = true;
                    };
                    b.Click += (_, _) => b.IsChecked = true;   // a click on the chosen word keeps it chosen
                    AutomationProperties.SetName(b, AutomationName(r) + " " + choice);
                    keys.Add(b);
                }

                EditorButtons.Strip(keys, seg);
                return seg;
            case OptionControlKind.Dropdown:
                ComboBox combo = new() { ItemsSource = r.Choices, SelectedItem = Pick(r), MinWidth = 120, HorizontalAlignment = HorizontalAlignment.Left };
                EditorButtons.Choice(combo);
                if (r.Value.Length == 0 && r.Default is not null) combo.ToolTip = "Default " + r.Default;
                OptionFade comboFade = OptionFade.Of(r.Limits, r.Value, r.Default);
                OptionFadeLook.Apply(combo, comboFade);
                combo.SelectionChanged += (_, _) =>
                {
                    if (combo.SelectedItem is not string s || s == r.Value) return;
                    OptionFadeLook.Moved(combo, comboFade);
                    commit(r.Path, s);
                };
                AutomationProperties.SetName(combo, AutomationName(r));
                return combo;
            default:
                string shownText = r.Value.Length > 0 ? r.Value : r.Default ?? string.Empty;
                AutomationValueBox box = new()
                {
                    Text = shownText,
                    MinWidth = 120,
                    TextWrapping = TextWrapping.Wrap,
                    VerticalContentAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Left,
                };
                EditorButtons.Field(box);
                if (r.Value.Length == 0 && shownText.Length > 0) box.Opacity = 0.65;
                OptionFade boxFade = OptionFade.Of(r.Limits, r.Value, r.Default);
                OptionFadeLook.Apply(box, boxFade);
                OptionEntryBox.Attach(box, new OptionEntry(r.Limits, shownText, tightPercent: false), text =>
                {
                    OptionFadeLook.Moved(box, boxFade);
                    commit(r.Path, text);
                });
                AutomationProperties.SetName(box, AutomationName(r));
                Follow(twins, r, box);
                return box;
        }
    }

    private static string Range(int low, int high, bool keys)
    {
        string text = low == high ? low.ToString(System.Globalization.CultureInfo.InvariantCulture) : low + "-" + high;
        return keys ? text + "  (" + PitchNames.Shown(low) + (low == high ? string.Empty : " to " + PitchNames.Shown(high)) + ")" : text;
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

        OptionFadeLook.Apply(icons, OptionFade.Of(r.Limits, r.Value, r.Default));
        return icons;
    }

    /// <summary>The "enabled" switch of a section as a power key for the card's header.</summary>
    /// <param name="r">The row (an on/off option).</param>
    /// <param name="commit">Writes a path and its text.</param>
    /// <param name="learn">Makes the key learnable, or null.</param>
    /// <returns>The key.</returns>
    public static ToggleButton PowerKey(SectionRow r, Action<string, string> commit, LearnHook? learn = null)
    {
        ArgumentNullException.ThrowIfNull(r);
        ArgumentNullException.ThrowIfNull(commit);
        string state = r.Value.Length > 0 ? r.Value : r.Default ?? "off";
        ToggleButton key = EditorButtons.Power();
        key.IsChecked = state == "on";
        key.ToolTip = r.Name;
        key.Checked += (_, _) => commit(r.Path, "on");   // also from the Toggle pattern, which raises no Click
        key.Unchecked += (_, _) => commit(r.Path, "off");
        AutomationProperties.SetName(key, AutomationName(r));
        learn?.Invoke(key, r.Path);
        return key;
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
        MenuToggle.Of(popup);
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
