using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Ample.Serendipity;

/// <summary>
/// The channel rack of the patterns view (owner, 2026-12-17: the grid of Properties in a window was not usable as a pattern editor): a bar with the pattern
/// (its menu: the patterns, New, Duplicate, Rename, Delete), the block's swing, + Voice, Preset, Clear, Loop and Arrange (the sections of the song), and the
/// <see cref="ChannelRackView"/> with a row per voice. It writes the same text as the step editor of Properties.
/// </summary>
public static partial class StepEditors
{
    /// <summary>The channel rack of a drums block.</summary>
    /// <param name="context">What it reads and how it writes.</param>
    /// <param name="redraw">Draws the window again (another pattern chosen, the arrange strip shown).</param>
    /// <param name="arrange">Whether the sections of the song are shown.</param>
    /// <param name="toggleArrange">Shows or hides them.</param>
    /// <returns>The rack.</returns>
    public static FrameworkElement Rack(StepEditorContext context, Action redraw, bool arrange, Action toggleArrange)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(redraw);
        int bar = context.Width;
        (IReadOnlyList<NamedPattern> defined, _) = DrumPatternSet.ParsePatterns(context.Value("patterns"));
        (IReadOnlyList<PatternSection> sections, _) = DrumPatternSet.ParseSong(context.Value("song"));
        string current = ChosenPattern(context.Key);
        if (current != DrumPatternSet.Main && defined.All(p => p.Name != current)) current = DrumPatternSet.Main;
        Chosen[context.Key] = current;
        string main = context.Value("pattern");
        string gridText = current == DrumPatternSet.Main ? (main.Trim().Length > 0 ? main : "beat-A") : defined.First(p => p.Name == current).Grid;
        int width = StepPatterns.GridWidth(gridText, bar, context.Version);   // every bar of the pattern
        void WriteGrid(string grid) => context.Commit(ShownWrite(current, "pattern", grid, defined));
        (IReadOnlyList<DrumVoice> voices, string? named, string? error) = StepPatterns.ParseDrums(gridText, width, context.Version);
        ChannelRackView rack = new();
        void Write(IReadOnlyList<DrumVoice> next)
        {
            voices = next;   // the next change starts from this one, also when the song is not read again yet
            rack.Put(next);
            WriteGrid(current == DrumPatternSet.Main ? StepPatterns.NameOf(next, width) ?? StepPatterns.FormatDrums(next, context.Version) : StepPatterns.FormatDrums(next, context.Version));
        }

        void WriteSet(IReadOnlyList<NamedPattern> patterns, IReadOnlyList<PatternSection> song) =>
            context.Commit([("patterns", DrumPatternSet.FormatPatterns(patterns)), ("song", DrumPatternSet.FormatSong(song))]);
        void Select(string name)
        {
            Chosen[context.Key] = name;
            redraw();
        }

        DockPanel root = new();
        AutomationProperties.SetName(root, "Channel rack of the block");
        DrumKit kit = context.Kit ?? new DrumKit(CommonVoices, false, false);

        // the bar
        Border barBox = new() { Padding = new Thickness(8, 6, 8, 6), BorderThickness = new Thickness(0, 0, 0, 1) };
        barBox.SetResourceReference(Border.BackgroundProperty, "Panel");
        barBox.SetResourceReference(Border.BorderBrushProperty, "Line");
        WrapPanel tools = new();
        barBox.Child = tools;
        string shownName = current == DrumPatternSet.Main ? "Main pattern" : current;
        Button pattern = MenuButton("◆ " + shownName + " ▾", "Pattern", "The pattern the rack edits; New, Duplicate, Rename and Delete");
        pattern.FontWeight = FontWeights.SemiBold;
        pattern.MinWidth = 150;
        pattern.Click += (_, _) =>
        {
            ContextMenu menu = Menu(pattern);
            foreach (string name in (string[])[DrumPatternSet.Main, .. defined.Select(p => p.Name)])
            {
                MenuItem item = new() { Header = name == DrumPatternSet.Main ? "Main pattern" : name, IsCheckable = true, IsChecked = name == current };
                string chosen = name;
                item.Click += (_, _) => Select(chosen);
                menu.Items.Add(item);
            }

            menu.Items.Add(new Separator());
            Window? owner = Window.GetWindow(pattern);
            const string Hint = "Letters, digits, - and _.";
            Add(menu, "New…", true, () =>
            {
                if (ArrangementDialogs.AskName(owner, "New pattern", DrumPatternSet.UniqueName("pattern", defined.Select(p => p.Name)), Hint) is not { Length: > 0 } name) return;
                (IReadOnlyList<NamedPattern> next, string made) = DrumPatternSet.Add(defined, name, "kick:" + new string('.', bar));
                Chosen[context.Key] = made;
                WriteSet(next, sections);
            });
            Add(menu, "Duplicate", true, () =>
            {
                string grid = StepPatterns.Named.TryGetValue(gridText.Trim(), out string? g) ? g : gridText;
                (IReadOnlyList<NamedPattern> next, string made) = DrumPatternSet.Duplicate(defined, current == DrumPatternSet.Main ? "main" : current, grid);
                Chosen[context.Key] = made;
                WriteSet(next, sections);
            });
            Add(menu, "Rename…", current != DrumPatternSet.Main, () =>
            {
                if (ArrangementDialogs.AskName(owner, "Rename pattern", current, Hint) is not { Length: > 0 } name || name == current) return;
                if (DrumPatternSet.Rename(defined, sections, current, name) is not { } renamed)
                {
                    StudioMessage.Tell(owner, "Rename pattern", $"The name {name} is taken or not allowed.");
                    return;
                }

                Chosen[context.Key] = name;
                WriteSet(renamed.Patterns, renamed.Sections);
            });
            Add(menu, "Delete", current != DrumPatternSet.Main, () =>
            {
                (IReadOnlyList<NamedPattern> next, IReadOnlyList<PatternSection> song) = DrumPatternSet.Delete(defined, sections, current);
                Chosen[context.Key] = DrumPatternSet.Main;
                WriteSet(next, song);
            });
            menu.IsOpen = true;
        };
        tools.Children.Add(pattern);

        tools.Children.Add(BarLabel("Swing"));
        int swing = ChannelRack.SwingOf(context.Value("swing"));
        TextBox swingBox = NumberBox(swing.ToString(CultureInfo.InvariantCulture), "Swing", "Swing of the block in percent (0 to 60)", true, typed =>
            context.Commit([("swing", StepPatterns.Typed(typed, 0, 60, swing).ToString(CultureInfo.InvariantCulture) + "%")]));
        swingBox.Width = 40;
        swingBox.VerticalAlignment = VerticalAlignment.Center;
        tools.Children.Add(swingBox);
        tools.Children.Add(BarLabel(bar.ToString(CultureInfo.InvariantCulture) + (width == bar ? " steps" : $" steps, {width / bar} bars")));

        List<string> free = [.. kit.Voices.Where(c => voices.All(v => v.Name != c))];
        Button addVoice = MenuButton("+ Voice ▾", "Add a voice", free.Count > 0 ? "Add a voice of the kit" : "Every voice of the kit is in the pattern");
        addVoice.IsEnabled = free.Count > 0 && error is null;
        addVoice.Click += (_, _) =>
        {
            ContextMenu menu = Menu(addVoice);
            foreach (string name in free)
            {
                string chosen = name;
                Add(menu, name, true, () => Write([.. voices, new DrumVoice(chosen, new string('.', width), width)]));
            }

            menu.IsOpen = true;
        };
        tools.Children.Add(addVoice);
        Button preset = MenuButton("Preset ▾", "Preset pattern", "Replace the pattern with a preset");
        preset.Click += (_, _) => DrumPresetMenu.Make(preset, kit, WriteGrid).IsOpen = true;
        tools.Children.Add(preset);
        Button clear = MenuButton("Clear", "Clear", "Every step a rest");
        clear.IsEnabled = error is null;
        clear.Click += (_, _) => Write([.. voices.Select(v => v with { Steps = new string('.', width) })]);
        tools.Children.Add(clear);
        if (LoopButton(context) is { } loop)
        {
            loop.Margin = new Thickness(0, 0, 6, 0);
            loop.Padding = new Thickness(10, 3, 10, 3);
            tools.Children.Add(loop);
        }

        ToggleButton arrangeButton = new() { Content = "Arrange", IsChecked = arrange, Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 6, 0), Focusable = false };
        arrangeButton.ToolTip = "The sections of the song: which pattern plays for how many bars";
        AutomationProperties.SetName(arrangeButton, "Arrange");
        arrangeButton.Click += (_, _) => toggleArrange();
        tools.Children.Add(arrangeButton);
        DockPanel.SetDock(barBox, Dock.Top);
        root.Children.Add(barBox);

        if (arrange)
        {
            Border strip = new() { Padding = new Thickness(8, 4, 8, 6), BorderThickness = new Thickness(0, 0, 0, 1) };
            strip.SetResourceReference(Border.BorderBrushProperty, "Line");
            strip.Child = new ScrollViewer
            {
                Content = SectionStrip(defined, sections, current, true, WriteSet, Select),
                MaxHeight = 170,
                MaxWidth = 420,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            };
            DockPanel.SetDock(strip, Dock.Top);
            root.Children.Add(strip);
        }

        StackPanel notes = new() { Margin = new Thickness(8, 4, 8, 6) };
        DockPanel.SetDock(notes, Dock.Bottom);
        root.Children.Add(notes);
        if (error is not null)
        {
            notes.Children.Add(Note($"The pattern cannot be shown: {error}."));
            Button reset = Small("Reset", "Start again from beat-A");
            reset.HorizontalAlignment = HorizontalAlignment.Left;
            reset.Click += (_, _) => WriteGrid(current == DrumPatternSet.Main ? "beat-A" : StepPatterns.Named["beat-A"]);
            notes.Children.Add(reset);
            return root;
        }

        IReadOnlyList<string> missing = kit.Listed ? StepPatterns.MissingVoices(voices, kit.Voices) : [];
        if (missing.Count > 0) notes.Children.Add(Note($"No sample for: {string.Join(", ", missing)}. The build fails until the file is in the kit or the voice is removed.", Warning));
        if (current == DrumPatternSet.Main && context.Written.Any(p => Ample.Language.DrumHelpers.IsVoiceLine(p.Value)))
        {
            notes.Children.Add(Note("Some voices are written as lines (hat = every(1/8)); Properties shows them and bakes them into the grid."));
        }

        if (sections.Count > 0 && sections.All(s => s.Name != current))
        {
            notes.Children.Add(Note($"The song does not play {(current == DrumPatternSet.Main ? "the main pattern" : current)}. Loop plays it on its own."));
        }

        if (named is not null) notes.Children.Add(Note($"The preset {named}; a change writes it out as steps."));

        IReadOnlyDictionary<string, string> map = StepPatterns.ParseVoiceMap(context.Value("map"));
        IReadOnlyDictionary<string, IReadOnlyList<string>> choke = StepPatterns.ParseChoke(context.Value("choke"));
        rack.Missing = [.. missing];
        rack.Write = Write;
        rack.Show(voices, width, context.BeatsPerBar * width / bar);
        context.Made?.Invoke(rack);
        if (context.ListenVoice is { } hear) rack.Listen = hear;
        else if (context.Listen is { } listen)
        {
            rack.Listen = name =>
            {
                string sample = StepPatterns.VoiceSamplePath(name, map, context.Value("kit"));
                if (sample.Length > 0) listen(sample);
            };
        }

        rack.FillMenu = (index, menu) =>
        {
            DrumVoice voice = voices[index];
            Window? owner = Window.GetWindow(rack);
            void Change(DrumVoice next) => Write([.. voices.Select((x, xi) => xi == index ? next : x)]);
            int? Ask(string title, int value, int min, int max, string hint) =>
                ArrangementDialogs.AskName(owner, title, value.ToString(CultureInfo.InvariantCulture), hint) is { } typed ? StepPatterns.Typed(typed, min, max, value) : null;
            Add(menu, voice.Mute ? "Unmute" : "Mute", true, () => Change(voice with { Mute = !voice.Mute }));
            Add(menu, "Solo", true, () => Write(StepPatterns.ToggleSolo(voices, index)));
            menu.Items.Add(new Separator());
            Add(menu, $"Length ({voice.Length} steps)…", true, () =>
            {
                if (Ask($"Length of {voice.Name}", voice.Length, 1, width, $"1 to {width} steps; a shorter row repeats.") is { } n) Change(StepPatterns.WithLength(voice, n, width));
            });
            Add(menu, $"Tune ({voice.Tune} st)…", !kit.BuiltIn, () =>
            {
                if (Ask($"Tune of {voice.Name}", voice.Tune, -24, 24, "Semitones, -24 to 24.") is { } n) Change(voice with { Tune = n });
            });
            Add(menu, voice.Swing >= 0 ? $"Swing ({voice.Swing}%)…" : "Swing (the block's)…", true, () =>
            {
                if (ArrangementDialogs.AskName(owner, $"Swing of {voice.Name}", voice.Swing >= 0 ? voice.Swing.ToString(CultureInfo.InvariantCulture) : string.Empty,
                    "Percent, 0 to 60; empty follows the block's swing.") is { } typed)
                {
                    Change(voice with { Swing = typed.Trim().Length == 0 ? -1 : StepPatterns.Typed(typed, 0, 60, Math.Max(0, voice.Swing)) });
                }
            });
            string closers = choke.TryGetValue(voice.Name, out IReadOnlyList<string>? cut) ? string.Join(',', cut) : string.Empty;
            Add(menu, closers.Length > 0 ? $"Closed by {closers}…" : "Closed by…", true, () =>
            {
                if (ArrangementDialogs.AskName(owner, $"Closed by for {voice.Name}", closers, "Voices that cut it short when they hit, comma separated (hat).") is { } typed)
                {
                    context.Commit([("choke", StepPatterns.WithChoke(choke, voice.Name, typed))]);
                }
            });
            menu.Items.Add(new Separator());
            Add(menu, "Remove", voices.Count > 1, () => Write([.. voices.Where((_, xi) => xi != index)]));
        };
        root.Children.Add(new ScrollViewer { Content = rack, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        return root;
    }

    private static Button MenuButton(string text, string name, string tip)
    {
        Button button = new() { Content = text, Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 6, 0), ToolTip = tip, Focusable = false };
        AutomationProperties.SetName(button, name);
        return button;
    }

    private static TextBlock BarLabel(string text) =>
        new() { Text = text, Foreground = Muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) };

    private static ContextMenu Menu(UIElement under) => new() { PlacementTarget = under, Placement = PlacementMode.Bottom };

    private static void Add(ContextMenu menu, string header, bool enabled, Action run)
    {
        MenuItem item = new() { Header = header, IsEnabled = enabled };
        item.Click += (_, _) => run();
        menu.Items.Add(item);
    }
}
