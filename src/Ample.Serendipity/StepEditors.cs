using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>What a step editor reads and how it writes (plan/native-studio-gaps.md F7).</summary>
/// <param name="Key">Names the block (song and block), so the chosen pattern stays while the panel is drawn again.</param>
/// <param name="Value">The value of a parameter as written, else its default.</param>
/// <param name="Width">The steps of a bar of the block.</param>
/// <param name="BeatsPerBar">The beats of a bar (for the beat numbers).</param>
/// <param name="Commit">Writes parameters as one change (an empty value takes the line away).</param>
public sealed record StepEditorContext(
    string Key,
    Func<string, string> Value,
    int Width,
    double BeatsPerBar,
    Action<IReadOnlyList<(string Name, string Value)>> Commit)
{
    /// <summary>Gets the voices of the kit (null: the common voices, nothing is checked).</summary>
    public DrumKit? Kit { get; init; }

    /// <summary>Gets what plays the sample of a project path (Listen), or null when nothing can play.</summary>
    public Action<string>? Listen { get; init; }

    /// <summary>Gets what plays a voice by its name, also of a kit without files (issue 37), or null when only files can be played.</summary>
    public Action<string>? ListenVoice { get; init; }

    /// <summary>Gets the colour of a step that is on (the group of the block, in AMPLE Metal), or null for the usual one.</summary>
    public System.Windows.Media.Color? Lit { get; init; }

    /// <summary>Gets what starts or stops the loop of the block, or null.</summary>
    public Action? Loop { get; init; }

    /// <summary>Gets what the button of the loop says it plays, or null for the block.</summary>
    public string? LoopTip { get; init; }

    /// <summary>Gets what takes the drawn rack, so that its window can show the place of the sound in it.</summary>
    public Action<ChannelRackView>? Made { get; init; }

    /// <summary>Gets a value indicating whether the block plays in a loop now.</summary>
    public bool Looping { get; init; }

    /// <summary>Gets the AMPLE version of the song: the grids are read and written in it (before ample 2, x7 is two steps).</summary>
    public int Version { get; init; } = Ample.Language.AmpleVersions.Current;

    /// <summary>Gets every parameter the block writes (name and value), for the voice lines of NT12; empty when the caller does not know them.</summary>
    public IReadOnlyDictionary<string, string> Written { get; init; } = new Dictionary<string, string>();
}

/// <summary>
/// The step editors in the Properties panel of the sample instruments (plan/native-studio-gaps.md F7, the web's <c>web/app/stepseq.js</c>): the named patterns and the
/// sections of the song, a grid of steps per drum voice (a click cycles rest, hit, accent, ghost; Shift+click a velocity 3, 5, 7, 9; a press and a drag paints the same
/// value over the row), a velocity lane under each voice, the level, pan, swing, length, tune, Listen and choke of every voice, M, S and ✕; the kit's voices to add,
/// presets, Clear and the loop; and the strum rows of the guitar with its patterns and sections. Every change writes the text parameters as one change of the song.
/// </summary>
public static partial class StepEditors
{
    /// <summary>The voices offered to add when the kit's own list is not known.</summary>
    public static readonly IReadOnlyList<string> CommonVoices = ["kick", "snare", "hat", "hat-open", "clap", "rim", "tom-low", "tom-mid", "tom-high", "crash", "ride", "perc"];

    private const string CellXaml = """
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
            xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="Button">
          <Border x:Name="Cell" Margin="1" CornerRadius="2" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="1">
            <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center" />
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="IsKeyboardFocused" Value="True">
              <Setter TargetName="Cell" Property="BorderBrush" Value="#F1F1F1" />
            </Trigger>
            <Trigger Property="IsMouseOver" Value="True">
              <Setter TargetName="Cell" Property="BorderBrush" Value="#007ACC" />
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
        """;

    private const double CellWidth = 17;

    // a template belongs to the thread that made it (a second UI thread, as a test, gets its own)
    private static readonly ThreadLocal<ControlTemplate?> CellTemplates = new(ParseTemplate);

    // the pattern each block's grid shows (by the context's key); the panel is drawn again after every change, the choice stays
    private static readonly Dictionary<string, string> Chosen = new(StringComparer.Ordinal);

    private static readonly Brush Text = EffectPlot.Paint(0xF1, 0xF1, 0xF1);
    private static readonly Brush Muted = EffectPlot.Paint(0x9D, 0x9D, 0x9D);
    private static readonly Brush Warning = EffectPlot.Paint(0xF4, 0x87, 0x71);

    /// <summary>The pattern a block's editor shows (<see cref="DrumPatternSet.Main"/> for the plain one).</summary>
    /// <param name="key">The block's key.</param>
    public static string ChosenPattern(string key) => Chosen.TryGetValue(key, out string? name) ? name : DrumPatternSet.Main;

    /// <summary>Chooses the pattern a block's editor shows (the section timeline of the patterns view, I2).</summary>
    /// <param name="key">The block's key.</param>
    /// <param name="name">The pattern, or <see cref="DrumPatternSet.Main"/>.</param>
    public static void Choose(string key, string name) => Chosen[key] = name;

    /// <summary>The drum grid of a pattern text, writing only the pattern (the simple form, kept for callers that have nothing else).</summary>
    /// <param name="pattern">The pattern as written (a name or voice grids).</param>
    /// <param name="width">The steps of the grid.</param>
    /// <param name="beatsPerBar">The beats of a bar (for the beat numbers).</param>
    /// <param name="commit">Writes the new pattern text.</param>
    public static FrameworkElement Drums(string pattern, int width, double beatsPerBar, Action<string> commit)
    {
        ArgumentNullException.ThrowIfNull(commit);
        StepEditorContext context = new(
            "\n" + pattern,
            key => key == "pattern" ? pattern : string.Empty,
            width,
            beatsPerBar,
            changes =>
            {
                foreach ((string name, string value) in changes)
                {
                    if (name == "pattern") commit(value);
                }
            });
        return Drums(context);
    }

    /// <summary>The drum editor of a drums block: its patterns and sections, the grid of the chosen pattern with its voice fields and lanes, and its tools.</summary>
    /// <param name="context">What it reads and how it writes.</param>
    public static FrameworkElement Drums(StepEditorContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        StackPanel root = new() { Margin = new Thickness(6, 4, 6, 6) };
        AutomationProperties.SetName(root, "Drum steps");
        int bar = context.Width;
        (IReadOnlyList<NamedPattern> defined, _) = DrumPatternSet.ParsePatterns(context.Value("patterns"));
        (IReadOnlyList<PatternSection> sections, _) = DrumPatternSet.ParseSong(context.Value("song"));
        string current = ChosenPattern(context.Key);
        if (current != DrumPatternSet.Main && defined.All(p => p.Name != current)) current = DrumPatternSet.Main;
        Chosen[context.Key] = current;
        string main = context.Value("pattern");
        string gridText = current == DrumPatternSet.Main ? (main.Trim().Length > 0 ? main : "beat-A") : defined.First(p => p.Name == current).Grid;
        int width = StepPatterns.GridWidth(gridText, bar, context.Version);   // every bar of the pattern: a grid of one bar would lose the others when a step is written

        void WriteGrid(string grid) => context.Commit(ShownWrite(current, "pattern", grid, defined));
        void Write(IReadOnlyList<DrumVoice> next) =>
            WriteGrid(current == DrumPatternSet.Main ? StepPatterns.NameOf(next, width) ?? StepPatterns.FormatDrums(next, context.Version) : StepPatterns.FormatDrums(next, context.Version));
        void WriteSet(IReadOnlyList<NamedPattern> patterns, IReadOnlyList<PatternSection> song) =>
            context.Commit([("patterns", DrumPatternSet.FormatPatterns(patterns)), ("song", DrumPatternSet.FormatSong(song))]);
        void ShowPattern(string name)
        {
            Chosen[context.Key] = name;
            if (root.Parent is Decorator holder) holder.Child = Drums(context);   // the grid of the other pattern (no change of the song)
            else if (root.Parent is ContentControl content) content.Content = Drums(context);
        }

        string Shown() => StepPatterns.Named.TryGetValue(gridText.Trim(), out string? g) ? g : gridText;
        root.Children.Add(PatternBar(context, defined, sections, current, "kick:" + new string('.', bar), Shown, WriteSet, ShowPattern, true));
        (IReadOnlyList<DrumVoice> voices, string? named, string? error) = StepPatterns.ParseDrums(gridText, width, context.Version);
        if (error is not null)
        {
            root.Children.Add(Note($"The pattern cannot be shown: {error}."));
            Button reset = Small("Reset", "Start again from beat-A");
            reset.Click += (_, _) => WriteGrid(current == DrumPatternSet.Main ? "beat-A" : StepPatterns.Named["beat-A"]);
            root.Children.Add(reset);
            return root;
        }

        // NT12: voice lines (hat = every(1/8) | chance(85%)) are programmed: shown read-only with the steps they make; "Bake to grid" writes them into the pattern
        // as plain grids and removes the lines in one change (one undo step), the same text as the web (Ample.Language.DrumHelpers.Effective)
        List<(string Voice, string Expression, int Line)> voiceLines = current != DrumPatternSet.Main ? [] : [.. context.Written
            .Where(p => Ample.Language.DrumHelpers.IsVoiceLine(p.Value)).Select(p => (p.Key.ToLowerInvariant(), p.Value.TrimStart()[1..].Trim(), 0))];
        if (voiceLines.Count > 0)
        {
            // the lines are evaluated together, as the build does: a line may follow another line's voice
            string pattern = main.Trim().Length > 0 ? main : "beat-A";
            IReadOnlyList<(string Voice, string? Grid, int Swing, string? Error)> shown =
                Ample.Language.DrumHelpers.EvaluateLines(pattern, voiceLines, bar, context.BeatsPerBar, context.Version);
            for (int i = 0; i < voiceLines.Count; i++)
            {
                root.Children.Add(Note($"{voiceLines[i].Voice} = {voiceLines[i].Expression}  →  {shown[i].Error ?? shown[i].Grid} (generated)"));
            }

            Button bake = Small("Bake to grid", "Write the programmed voices into the pattern as plain steps and remove their lines");
            bake.Click += (_, _) =>
            {
                string written = main.Trim().Length > 0 ? main : "beat-A";
                string baked = Ample.Language.DrumHelpers.Effective(
                    written, voiceLines, bar, context.BeatsPerBar, out List<(string Voice, int Line, string Error)> bakeErrors, context.Version);
                if (bakeErrors.Count > 0) return;
                List<(string Name, string Value)> changes = [("pattern", baked)];
                changes.AddRange(context.Written.Keys.Where(k => Ample.Language.DrumHelpers.IsVoiceLine(context.Written[k])).Select(k => (k, string.Empty)));
                context.Commit(changes);
            };
            root.Children.Add(bake);
        }

        DrumKit kit = context.Kit ?? new DrumKit(CommonVoices, false, false);
        IReadOnlyList<string> missing = kit.Listed ? StepPatterns.MissingVoices(voices, kit.Voices) : [];
        IReadOnlyDictionary<string, string> map = StepPatterns.ParseVoiceMap(context.Value("map"));
        IReadOnlyDictionary<string, IReadOnlyList<string>> choke = StepPatterns.ParseChoke(context.Value("choke"));
        int perBeat = Math.Max(1, (int)Math.Round(bar / Math.Max(1, context.BeatsPerBar)));
        const int Fields = 10;   // M, S, level, pan, swing, length, tune, Listen, closed by, ✕
        Grid grid = new();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (int i = 0; i < width; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(CellWidth) });
        for (int i = 0; i < Fields; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (int i = 0; i < width; i += perBeat)
        {
            Put(grid, new TextBlock { Text = ((i / perBeat) + 1).ToString(CultureInfo.InvariantCulture), FontSize = 9, Foreground = Muted }, 0, i + 1);
        }

        string[] heads = ["", "", "dB", "pan", "sw", "len", "tune", "", "closed by", ""];
        for (int i = 0; i < heads.Length; i++) Put(grid, new TextBlock { Text = heads[i], FontSize = 9, Foreground = Muted, Margin = new Thickness(2, 0, 0, 0) }, 0, width + 1 + i);

        // painting by drag: a press cycles the cell as a click does, then the cells the pointer goes over in the same row take that value; the release writes it once
        int paintVoice = -1;
        char paintValue = '.';
        char[]? painted = null;
        void EndPaint()
        {
            if (painted is null || paintVoice < 0) return;
            string steps = new(painted);
            int index = paintVoice;
            painted = null;
            paintVoice = -1;
            if (steps != voices[index].Steps) Write([.. voices.Select((x, xi) => xi == index ? x with { Steps = steps } : x)]);
        }

        root.PreviewMouseLeftButtonUp += (_, _) => EndPaint();
        root.MouseLeave += (_, _) => EndPaint();

        int row = 1;
        for (int v = 0; v < voices.Count; v++)
        {
            int index = v;
            DrumVoice voice = voices[v];
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(20) });
            bool lacks = missing.Contains(voice.Name);
            TextBlock label = RowName(voice.Name, lacks ? Warning : voice.Mute ? Muted : Text);
            label.ToolTip = lacks ? $"The kit has no {voice.Name}.wav" : voice.Name + ".wav";
            Put(grid, label, row, 0);
            for (int i = 0; i < width; i++)
            {
                int step = i;
                bool beyond = i >= voice.Length;
                Button cell = Cell(voice.Steps[i], i % perBeat == 0, beyond, $"{voice.Name} step {i + 1}", context.Lit);
                cell.ToolTip = beyond
                    ? $"step {i + 1}: beyond the length of this voice (the first {voice.Length} steps repeat)"
                    : $"step {i + 1}: click cycles rest, hit, accent, ghost; Shift+click sets a velocity 3, 5, 7 or 9; drag to paint";
                cell.IsEnabled = !beyond;
                bool onBeat = i % perBeat == 0;
                // a click from the keyboard or UI Automation (Invoke); a mouse press is handled below and never becomes a click
                cell.Click += (_, _) =>
                {
                    IReadOnlyList<char> cycle = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? StepPatterns.VelocityCycle : StepPatterns.DrumCycle;
                    Write([.. voices.Select((x, xi) => xi == index ? x with { Steps = StepPatterns.CycleCell(x.Steps, step, cycle, width) } : x)]);
                };
                cell.PreviewMouseLeftButtonDown += (_, e) =>
                {
                    e.Handled = true;
                    IReadOnlyList<char> cycle = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? StepPatterns.VelocityCycle : StepPatterns.DrumCycle;
                    painted = StepPatterns.CycleCell(voice.Steps, step, cycle, width).ToCharArray();
                    paintVoice = index;
                    paintValue = painted[step];
                    Show(cell, paintValue, onBeat, context.Lit);
                };
                cell.MouseEnter += (_, e) =>
                {
                    if (painted is null || paintVoice != index || e.LeftButton != MouseButtonState.Pressed) return;
                    painted[step] = paintValue;
                    Show(cell, paintValue, onBeat, context.Lit);
                };
                Put(grid, cell, row, i + 1);
            }

            void Change(DrumVoice next) => Write([.. voices.Select((x, xi) => xi == index ? next : x)]);
            int column = width + 1;
            Button mute = Small("M", $"Mute {voice.Name}");
            if (voice.Mute) mute.SetResourceReference(Control.ForegroundProperty, "Accent");
            mute.FontWeight = voice.Mute ? FontWeights.Bold : FontWeights.Normal;
            AutomationProperties.SetName(mute, $"Mute {voice.Name}");
            mute.Click += (_, _) => Change(voice with { Mute = !voice.Mute });
            Put(grid, mute, row, column++);
            Button solo = Small("S", $"Solo {voice.Name} (mutes the others in the text)");
            AutomationProperties.SetName(solo, $"Solo {voice.Name}");
            solo.Click += (_, _) => Write(StepPatterns.ToggleSolo(voices, index));
            Put(grid, solo, row, column++);
            Put(grid, NumberBox(voice.Level.ToString(CultureInfo.InvariantCulture), $"Level of {voice.Name}", $"Level of {voice.Name} in dB (-24 to 12)", true, typed =>
                Change(voice with { Level = StepPatterns.Typed(typed, -24, 12, voice.Level) })), row, column++);
            string builtIn = kit.BuiltIn ? ", not used by the built-in sound" : string.Empty;
            Put(grid, NumberBox(voice.Pan.ToString(CultureInfo.InvariantCulture), $"Pan of {voice.Name}", $"Pan of {voice.Name} (-32 left, 32 right){builtIn}", !kit.BuiltIn, typed =>
                Change(voice with { Pan = StepPatterns.Typed(typed, -32, 32, voice.Pan) })), row, column++);
            Put(grid, NumberBox(voice.Swing >= 0 ? voice.Swing.ToString(CultureInfo.InvariantCulture) : string.Empty, $"Swing of {voice.Name}",
                $"Swing of {voice.Name} in percent (0 to 60); empty follows the block's swing", true, typed =>
                Change(voice with { Swing = typed.Trim().Length == 0 ? -1 : StepPatterns.Typed(typed, 0, 60, Math.Max(0, voice.Swing)) })), row, column++);
            Put(grid, NumberBox(voice.Length.ToString(CultureInfo.InvariantCulture), $"Length of {voice.Name}", $"Length of {voice.Name} in steps (1 to {width}); a shorter row repeats", true, typed =>
                Change(StepPatterns.WithLength(voice, StepPatterns.Typed(typed, 1, width, voice.Length), width))), row, column++);
            Put(grid, NumberBox(voice.Tune.ToString(CultureInfo.InvariantCulture), $"Tune of {voice.Name}", $"Pitch of {voice.Name} in semitones (-24 to 24){builtIn}", !kit.BuiltIn, typed =>
                Change(voice with { Tune = StepPatterns.Typed(typed, -24, 24, voice.Tune) })), row, column++);
            string sample = StepPatterns.VoiceSamplePath(voice.Name, map, context.Value("kit"));
            Button listen = Small("▶", sample.Length > 0 ? $"Listen to {voice.Name} ({sample})" : context.ListenVoice is not null
                ? $"Listen to {voice.Name}" : $"No single sample to hear for {voice.Name} (an .sfz or pack kit, or no kit)");
            AutomationProperties.SetName(listen, $"Listen to {voice.Name}");
            listen.IsEnabled = context.ListenVoice is not null || (sample.Length > 0 && context.Listen is not null);
            listen.Click += (_, _) =>
            {
                if (context.ListenVoice is { } hear) hear(voice.Name);
                else context.Listen?.Invoke(sample);
            };
            Put(grid, listen, row, column++);
            string closers = choke.TryGetValue(voice.Name, out IReadOnlyList<string>? cut) ? string.Join(',', cut) : string.Empty;
            TextBox closedBy = TextField(closers, $"Closed by for {voice.Name}", $"Voices that, when hit, cut {voice.Name} short (comma separated, for example hat)", 70, typed =>
                context.Commit([("choke", StepPatterns.WithChoke(choke, voice.Name, typed))]));
            Put(grid, closedBy, row, column++);
            Button remove = Small("✕", $"Remove {voice.Name} from the pattern");
            AutomationProperties.SetName(remove, $"Remove {voice.Name}");
            remove.IsEnabled = voices.Count > 1;
            remove.Click += (_, _) => Write([.. voices.Where((_, xi) => xi != index)]);
            Put(grid, remove, row, column);
            row++;

            // the velocity lane: one bar per step; press and drag up and down to set 1 (low) to 9 (high), the bottom edge a rest; the release writes it once
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(16) });
            VelocityLane lane = new(voice.Steps, voice.Length, width, CellWidth, steps =>
            {
                if (steps != voice.Steps) Write([.. voices.Select((x, xi) => xi == index ? x with { Steps = steps } : x)]);
            });
            if (context.Lit is { } own) lane.Bar = StudioMaterials.Solid(own);
            AutomationProperties.SetName(lane, $"Velocity of {voice.Name}");
            lane.ToolTip = $"Velocity of {voice.Name}: press and drag the bars";
            Grid.SetColumnSpan(lane, width);
            Put(grid, lane, row, 1);
            row++;
        }

        root.Children.Add(new ScrollViewer { Content = grid, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled });
        if (missing.Count > 0) root.Children.Add(Note($"No sample for: {string.Join(", ", missing)}. The build fails until the file is in the kit or the voice is removed.", Warning));

        WrapPanel tools = new() { Margin = new Thickness(0, 4, 0, 0) };
        ComboBox add = new() { MinWidth = 120, Margin = new Thickness(0, 0, 6, 0) };
        List<string> free = [.. kit.Voices.Where(c => voices.All(v => v.Name != c))];
        add.ItemsSource = (string[])[free.Count > 0 ? "+ add a voice…" : "every voice is in the pattern", .. free];
        add.SelectedIndex = 0;
        AutomationProperties.SetName(add, "Add a voice");
        add.SelectionChanged += (_, _) =>
        {
            if (add.SelectedIndex > 0 && add.SelectedItem is string name) Write([.. voices, new DrumVoice(name, new string('.', width), width)]);
        };
        ComboBox presets = new() { MinWidth = 100, Margin = new Thickness(0, 0, 6, 0), ItemsSource = (string[])["preset…", .. StepPatterns.Named.Keys], SelectedIndex = 0 };
        AutomationProperties.SetName(presets, "Preset pattern");
        presets.SelectionChanged += (_, _) =>
        {
            if (presets.SelectedIndex > 0 && presets.SelectedItem is string name) WriteGrid(current == DrumPatternSet.Main ? name : StepPatterns.Named[name]);
        };
        Button clear = Small("Clear", "Every step a rest");
        clear.Click += (_, _) => Write([.. voices.Select(v => v with { Steps = new string('.', width) })]);
        tools.Children.Add(add);
        tools.Children.Add(presets);
        tools.Children.Add(clear);
        if (LoopButton(context) is { } loop) tools.Children.Add(loop);
        root.Children.Add(tools);
        root.Children.Add(Note(named is null ? width == bar ? $"{bar} steps a bar." : $"{bar} steps a bar, {width / bar} bars." : $"The named pattern {named}; a click writes it as grids."));
        return root;
    }

    /// <summary>The strum rows of a guitar, writing only the strum (the simple form).</summary>
    /// <param name="strum">The strum as written.</param>
    /// <param name="width">The steps of a bar.</param>
    /// <param name="commit">Writes the new strum text.</param>
    public static FrameworkElement Strum(string strum, int width, Action<string> commit)
    {
        ArgumentNullException.ThrowIfNull(commit);
        StepEditorContext context = new(
            "\n" + strum,
            key => key == "strum" ? strum : string.Empty,
            width,
            4,
            changes =>
            {
                foreach ((string name, string value) in changes)
                {
                    if (name == "strum") commit(value);
                }
            });
        return Strum(context);
    }

    /// <summary>The strum editor of a guitar: its patterns and sections and the strum rows of the chosen one.</summary>
    /// <param name="context">What it reads and how it writes.</param>
    public static FrameworkElement Strum(StepEditorContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        int width = context.Width;
        StackPanel root = new() { Margin = new Thickness(6, 4, 6, 6) };
        AutomationProperties.SetName(root, "Strum steps");
        (IReadOnlyList<NamedPattern> defined, _) = DrumPatternSet.ParsePatterns(context.Value("patterns"));
        (IReadOnlyList<PatternSection> sections, _) = DrumPatternSet.ParseSong(context.Value("song"));
        string current = ChosenPattern(context.Key);
        if (current != DrumPatternSet.Main && defined.All(p => p.Name != current)) current = DrumPatternSet.Main;
        Chosen[context.Key] = current;
        string main = context.Value("strum");
        string strumText = current == DrumPatternSet.Main ? (main.Trim().Length > 0 ? main : "D...D...D.u.D.u.") : defined.First(p => p.Name == current).Grid;

        void Write(IEnumerable<string> bars) => context.Commit(ShownWrite(current, "strum", StepPatterns.FormatStrum(bars), defined));
        void WriteSet(IReadOnlyList<NamedPattern> patterns, IReadOnlyList<PatternSection> song) =>
            context.Commit([("patterns", DrumPatternSet.FormatPatterns(patterns)), ("song", DrumPatternSet.FormatSong(song))]);
        void ShowPattern(string name)
        {
            Chosen[context.Key] = name;
            if (root.Parent is Decorator holder) holder.Child = Strum(context);
            else if (root.Parent is ContentControl content) content.Content = Strum(context);
        }

        root.Children.Add(PatternBar(context, defined, sections, current, new string('.', width), () => strumText, WriteSet, ShowPattern, false));
        (IReadOnlyList<string> bars, string? error) = StepPatterns.ParseStrum(strumText, width);
        if (error is not null && error != "the strum is empty")
        {
            root.Children.Add(Note($"The strum cannot be shown: {error}."));
            Button reset = Small("Reset", "Start again from D...D...D.u.D.u.");
            reset.Click += (_, _) => Write(["D...D...D.u.D.u."]);
            root.Children.Add(reset);
            return root;
        }

        Grid grid = new();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (int i = 0; i < width; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(CellWidth) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (int b = 0; b < bars.Count; b++)
        {
            int bar = b;
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(20) });
            Put(grid, RowName(bars.Count > 1 ? $"bar {b + 1}" : "strum", Text), b, 0);
            for (int i = 0; i < width; i++)
            {
                int step = i;
                Button cell = Cell(bars[b][i], i % 4 == 0, false, $"strum bar {b + 1} step {i + 1}", context.Lit);
                cell.ToolTip = $"step {i + 1}: click cycles rest, D down, d soft down, U up, u soft up, x mute";
                cell.Click += (_, _) => Write(bars.Select((x, xi) => xi == bar ? StepPatterns.CycleCell(x, step, StepPatterns.StrumCycle, width) : x));
                Put(grid, cell, b, i + 1);
            }

            Button remove = Small("✕", $"Remove bar {b + 1}");
            AutomationProperties.SetName(remove, $"Remove strum bar {b + 1}");
            remove.IsEnabled = bars.Count > 1;
            remove.Click += (_, _) => Write(bars.Where((_, xi) => xi != bar));
            Put(grid, remove, b, width + 1);
        }

        root.Children.Add(new ScrollViewer { Content = grid, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled });
        WrapPanel tools = new() { Margin = new Thickness(0, 4, 0, 0) };
        Button addBar = Small("+ bar", "A bar more: the strum cycles through its bars");
        AutomationProperties.SetName(addBar, "Add a strum bar");
        addBar.IsEnabled = bars.Count < 8;
        addBar.Click += (_, _) => Write([.. bars, bars[^1]]);
        tools.Children.Add(addBar);
        if (LoopButton(context) is { } loop) tools.Children.Add(loop);
        root.Children.Add(tools);
        root.Children.Add(Note("D down, d soft down, U up, u soft up, x mute, . let it ring."));
        return root;
    }

    // the chooser of the pattern the grid edits, its New / Duplicate / Rename / Delete, and the sections of the song as a row of chips
    private static FrameworkElement PatternBar(
        StepEditorContext context,
        IReadOnlyList<NamedPattern> defined,
        IReadOnlyList<PatternSection> sections,
        string current,
        string newGrid,
        Func<string> shownGrid,
        Action<IReadOnlyList<NamedPattern>, IReadOnlyList<PatternSection>> writeSet,
        Action<string> select,
        bool builtIns)
    {
        StackPanel box = new() { Margin = new Thickness(0, 0, 0, 4) };
        DockPanel bar = new();
        bar.Children.Add(new TextBlock { Text = "pattern", Foreground = Muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
        bar.Children.Add(PatternChooser(defined, current, select));
        IReadOnlyList<Button> keys = PatternKeys(() => Window.GetWindow(box), context.Key, defined, sections, current, newGrid, shownGrid, writeSet);
        System.Windows.Controls.Primitives.UniformGrid acts = new() { Rows = 1, Margin = new Thickness(0, 4, 0, 4) };
        foreach (Button act in keys)
        {
            act.Margin = new Thickness(0, 0, act == keys[^1] ? 0 : 4, 0);
            act.Padding = new Thickness(0, 2, 0, 2);
            act.FontWeight = FontWeights.Normal;
            acts.Children.Add(act);
        }

        box.Children.Add(bar);
        box.Children.Add(acts);
        box.Children.Add(SectionStrip(defined, sections, current, builtIns, writeSet, select));
        return box;
    }

    /// <summary>The list with the patterns of a block; a choice shows that one.</summary>
    /// <param name="defined">The named patterns.</param>
    /// <param name="current">The pattern shown.</param>
    /// <param name="select">Shows another one.</param>
    internal static ComboBox PatternChooser(IReadOnlyList<NamedPattern> defined, string current, Action<string> select)
    {
        List<string> names = [DrumPatternSet.Main, .. defined.Select(p => p.Name)];
        ComboBox chooser = new()
        {
            MinWidth = 110,
            ToolTip = "The pattern the grid below edits",
            ItemsSource = names.Select(n => n == DrumPatternSet.Main ? "main pattern" : n).ToArray(),
            SelectedIndex = Math.Max(0, names.IndexOf(current)),
        };
        AutomationProperties.SetName(chooser, "Pattern");
        chooser.SelectionChanged += (_, _) =>
        {
            if (chooser.SelectedIndex >= 0 && names[chooser.SelectedIndex] != current) select(names[chooser.SelectedIndex]);
        };
        return chooser;
    }

    /// <summary>The keys New, Duplicate, Rename and Delete of the pattern that is shown.</summary>
    /// <param name="owner">The window a question belongs to.</param>
    /// <param name="key">The key the chosen pattern is kept under.</param>
    /// <param name="defined">The named patterns.</param>
    /// <param name="sections">The sections of the song.</param>
    /// <param name="current">The pattern shown.</param>
    /// <param name="newGrid">The text of a new pattern.</param>
    /// <param name="shownGrid">The text of the pattern shown.</param>
    /// <param name="writeSet">Writes the patterns and the sections.</param>
    internal static IReadOnlyList<Button> PatternKeys(
        Func<Window?> owner,
        string key,
        IReadOnlyList<NamedPattern> defined,
        IReadOnlyList<PatternSection> sections,
        string current,
        string newGrid,
        Func<string> shownGrid,
        Action<IReadOnlyList<NamedPattern>, IReadOnlyList<PatternSection>> writeSet)
    {
        const string Hint = "Letters, digits, - and _.";
        Button add = Small("New", "A new empty pattern");
        AutomationProperties.SetName(add, "New pattern");
        add.Click += (_, _) =>
        {
            if (ArrangementDialogs.AskName(owner(), "New pattern", DrumPatternSet.UniqueName("pattern", defined.Select(p => p.Name)), Hint) is not { Length: > 0 } name) return;
            (IReadOnlyList<NamedPattern> next, string made) = DrumPatternSet.Add(defined, name, newGrid);
            Chosen[key] = made;
            writeSet(next, sections);
        };
        Button copy = Small("Duplicate", "A copy of the pattern that is shown");
        AutomationProperties.SetName(copy, "Duplicate pattern");
        copy.Click += (_, _) =>
        {
            (IReadOnlyList<NamedPattern> next, string made) = DrumPatternSet.Duplicate(defined, current == DrumPatternSet.Main ? "main" : current, shownGrid());
            Chosen[key] = made;
            writeSet(next, sections);
        };
        Button rename = Small("Rename", current == DrumPatternSet.Main ? "The main pattern has no name" : "Rename this pattern; the song follows");
        AutomationProperties.SetName(rename, "Rename pattern");
        rename.IsEnabled = current != DrumPatternSet.Main;
        rename.Click += (_, _) =>
        {
            if (ArrangementDialogs.AskName(owner(), "Rename pattern", current, Hint) is not { Length: > 0 } name || name == current) return;
            if (DrumPatternSet.Rename(defined, sections, current, name) is not { } renamed)
            {
                string refused = $"The name {name} is taken or not allowed.";
                StudioMessage.Tell(owner(), "Rename pattern", refused);
                return;
            }

            Chosen[key] = name;
            writeSet(renamed.Patterns, renamed.Sections);
        };
        Button delete = Small("Delete", current == DrumPatternSet.Main ? "The main pattern stays" : "Delete this pattern and its sections");
        AutomationProperties.SetName(delete, "Delete pattern");
        delete.IsEnabled = current != DrumPatternSet.Main;
        delete.Click += (_, _) =>
        {
            (IReadOnlyList<NamedPattern> next, IReadOnlyList<PatternSection> song) = DrumPatternSet.Delete(defined, sections, current);
            Chosen[key] = DrumPatternSet.Main;
            writeSet(next, song);
        };
        return [add, copy, rename, delete];
    }

    // a button without a face: its place lights up under the mouse
    private const string FlatXaml = "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'>"
        + "<Border x:Name='Face' Background='Transparent' CornerRadius='2' Padding='{TemplateBinding Padding}' BorderThickness='1' BorderBrush='Transparent'>"
        + "<ContentPresenter VerticalAlignment='Center' HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}' /></Border><ControlTemplate.Triggers>"
        + "<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Face' Property='Background' Value='{DynamicResource Hover}' /></Trigger>"
        + "<Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='Face' Property='BorderBrush' Value='{DynamicResource Muted}' /></Trigger>"
        + "<Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.3' /></Trigger></ControlTemplate.Triggers></ControlTemplate>";

    /// <summary>A pattern as a person reads it.</summary>
    /// <param name="pattern">The name in the song.</param>
    internal static string Word(string pattern) => pattern == DrumPatternSet.Main ? "main" : pattern;

    // the patterns a section can play, as items of a menu
    private static void SectionChoices(
        ItemsControl menu,
        int index,
        IReadOnlyList<PatternSection> sections,
        IReadOnlyList<NamedPattern> defined,
        IReadOnlyList<string> offered,
        Action<IReadOnlyList<NamedPattern>, IReadOnlyList<PatternSection>> writeSet)
    {
        string now = sections[index].Name;
        foreach (string other in offered)
        {
            MenuItem item = new() { Header = Word(other), IsChecked = other == now };
            item.Click += (_, _) => { if (other != now) writeSet(defined, DrumPatternSet.SetSectionName(sections, index, other)); };
            menu.Items.Add(item);
        }
    }

    /// <summary>The menu of a section: its pattern, its bars, its place, and its end.</summary>
    /// <param name="owner">The window a question belongs to.</param>
    /// <param name="index">The section.</param>
    /// <param name="sections">The sections of the song.</param>
    /// <param name="defined">The named patterns.</param>
    /// <param name="offered">The patterns a section can play.</param>
    /// <param name="writeSet">Writes the patterns and the sections.</param>
    internal static ContextMenu SectionMenu(
        Func<Window?> owner,
        int index,
        IReadOnlyList<PatternSection> sections,
        IReadOnlyList<NamedPattern> defined,
        IReadOnlyList<string> offered,
        Action<IReadOnlyList<NamedPattern>, IReadOnlyList<PatternSection>> writeSet)
    {
        ContextMenu all = new();
        MenuItem play = new() { Header = "Pattern" };
        SectionChoices(play, index, sections, defined, offered, writeSet);
        all.Items.Add(play);
        void Item(string text, bool enabled, Action run)
        {
            MenuItem item = new() { Header = text, IsEnabled = enabled };
            item.Click += (_, _) => run();
            all.Items.Add(item);
        }

        Item("Bars…", true, () =>
        {
            int now = sections[index].Bars;
            if (ArrangementDialogs.AskName(owner(), "Bars of the section", now.ToString(CultureInfo.InvariantCulture), "From 1 to 999.") is not { Length: > 0 } typed) return;
            if (SectionBars(typed) is { } bars)
            {
                if (bars != now) writeSet(defined, DrumPatternSet.SetBars(sections, index, bars));
            }
            else
            {
                StudioMessage.Tell(owner(), "Bars of the section", $"{typed} is not a number of bars from 1 to 999.");
            }
        });
        all.Items.Add(new Separator());
        Item("Earlier", index > 0, () => writeSet(defined, DrumPatternSet.MoveSection(sections, index, index - 1)));
        Item("Later", index < sections.Count - 1, () => writeSet(defined, DrumPatternSet.MoveSection(sections, index, index + 1)));
        Item("Remove section", true, () => writeSet(defined, DrumPatternSet.RemoveSection(sections, index)));
        ThingMenu.Keep(all, "step-editor-section");
        return all;
    }

    /// <summary>The bars a person typed for a section, or null when that is no number of bars.</summary>
    /// <param name="typed">The text.</param>
    internal static int? SectionBars(string typed) =>
        int.TryParse(typed.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int bars) && bars is >= 1 and <= 999 ? bars : null;

    // the sections of the song in order, as a list: the bar, the pattern and its bars in columns; what changes a section shows in the row under the mouse
    private static FrameworkElement SectionStrip(
        IReadOnlyList<NamedPattern> defined,
        IReadOnlyList<PatternSection> sections,
        string current,
        bool builtIns,
        Action<IReadOnlyList<NamedPattern>, IReadOnlyList<PatternSection>> writeSet,
        Action<string> select)
    {
        StackPanel strip = new() { Margin = new Thickness(0, 4, 0, 0) };
        AutomationProperties.SetName(strip, "Sections");
        ControlTemplate? flat = null;
        Button Flat(object text, string name, string tip, Action run)
        {
            Button made = new() { Content = text, ToolTip = tip, Padding = new Thickness(4, 1, 4, 1), MinWidth = 22, FontWeight = FontWeights.Normal };
            made.Template = flat ??= (ControlTemplate)System.Windows.Markup.XamlReader.Parse(StudioTheme.InTheme(FlatXaml));
            made.SetResourceReference(Control.ForegroundProperty, "Text");
            AutomationProperties.SetName(made, name);
            made.Click += (_, _) => run();
            return made;
        }

        IReadOnlyList<string> offered = DrumPatternSet.SectionNames(defined, builtIns);
        Grid head = SectionRow();
        Put(head, new TextBlock { Text = "bar", FontSize = 10, Foreground = Muted, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 8, 2) }, 0, 0);
        Put(head, new TextBlock { Text = "song", FontSize = 10, Foreground = Muted, Margin = new Thickness(5, 0, 0, 2) }, 0, 1);
        Put(head, new TextBlock { Text = "bars", FontSize = 10, Foreground = Muted, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 6, 2) }, 0, 2);
        if (sections.Count > 0) strip.Children.Add(head);
        else strip.Children.Add(new TextBlock { Text = "No sections: the pattern plays on every bar.", Foreground = Muted, FontSize = 11, TextWrapping = TextWrapping.Wrap });

        foreach ((int index, PatternSection section, int start) in DrumPatternSet.Ranges(sections))
        {
            Grid line = SectionRow();
            Border row = new() { Child = line, MinHeight = 24, BorderThickness = new Thickness(2, 0, 0, 0), BorderBrush = Brushes.Transparent, Background = Brushes.Transparent };
            AutomationProperties.SetName(row, $"Section {index + 1}");
            if (section.Name == current)
            {
                row.SetResourceReference(Border.BorderBrushProperty, "Accent");
                row.SetResourceReference(Border.BackgroundProperty, "Hover");
            }

            TextBlock at = new() { Text = start.ToString(CultureInfo.InvariantCulture), FontSize = 11, Foreground = Muted, VerticalAlignment = VerticalAlignment.Center };
            at.HorizontalAlignment = HorizontalAlignment.Right;
            at.Margin = new Thickness(0, 0, 8, 0);
            TextBlock word = new() { Text = Word(section.Name), TextTrimming = TextTrimming.CharacterEllipsis };
            Button name = Flat(word, $"Section {index + 1} {section.Name}", $"Bar {start}: {Word(section.Name)}, {section.Bars} bars. A click shows its pattern.",
                () => select(defined.Any(p => p.Name == section.Name) ? section.Name : DrumPatternSet.Main));
            name.HorizontalContentAlignment = HorizontalAlignment.Left;
            TextBox bars = TextField(section.Bars.ToString(CultureInfo.InvariantCulture), $"Bars of section {index + 1}", "Bars (1 to 999)", 38, typed =>
                writeSet(defined, DrumPatternSet.SetBars(sections, index, StepPatterns.Typed(typed, 1, 999, section.Bars))));
            bars.TextAlignment = TextAlignment.Right;
            bars.BorderThickness = new Thickness(0);
            bars.Margin = new Thickness(0, 2, 4, 2);

            void Choices(ItemsControl menu) => SectionChoices(menu, index, sections, defined, offered, writeSet);

            void Earlier() => writeSet(defined, DrumPatternSet.MoveSection(sections, index, index - 1));
            void Later() => writeSet(defined, DrumPatternSet.MoveSection(sections, index, index + 1));
            void Remove() => writeSet(defined, DrumPatternSet.RemoveSection(sections, index));
            StackPanel acts = new() { Orientation = Orientation.Horizontal, Opacity = 0, VerticalAlignment = VerticalAlignment.Center };
            Button other = Flat("▾", $"Pattern of section {index + 1}", "Another pattern", () => { });
            other.Click += (_, _) =>
            {
                ContextMenu menu = new() { PlacementTarget = other, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
                Choices(menu);
                menu.IsOpen = true;
            };
            Button up = Flat("↑", $"Section {index + 1} earlier", "Earlier", Earlier), down = Flat("↓", $"Section {index + 1} later", "Later", Later);
            up.IsEnabled = index > 0;
            down.IsEnabled = index < sections.Count - 1;
            foreach (Button act in (Button[])[other, up, down, Flat("✕", $"Remove section {index + 1}", "Remove this section", Remove)]) acts.Children.Add(act);
            void ShowActs() => acts.Opacity = row.IsMouseOver || row.IsKeyboardFocusWithin ? 1 : 0;
            row.MouseEnter += (_, _) => ShowActs();
            row.MouseLeave += (_, _) => ShowActs();
            row.IsKeyboardFocusWithinChanged += (_, _) => ShowActs();

            row.ContextMenu = SectionMenu(() => Window.GetWindow(strip), index, sections, defined, offered, writeSet);
            Put(line, at, 0, 0);
            Put(line, name, 0, 1);
            Put(line, bars, 0, 2);
            Put(line, acts, 0, 3);
            strip.Children.Add(row);
        }

        Button addSection = Flat("+ Section", "Add a section", "Adds the pattern shown at the end of the song", () => writeSet(defined, DrumPatternSet.AddSection(sections, current, 1)));
        addSection.HorizontalAlignment = HorizontalAlignment.Left;
        addSection.Margin = new Thickness(sections.Count > 0 ? 36 : 0, 2, 0, 0);
        strip.Children.Add(addSection);
        foreach (string problem in DrumPatternSet.Check(defined, sections)) strip.Children.Add(Note(problem, Warning));
        return strip;
    }

    // the columns of the list of sections: the same in every row, so nothing jumps
    private static Grid SectionRow()
    {
        Grid row = new();
        foreach (GridLength width in (GridLength[])[new GridLength(34), new GridLength(1, GridUnitType.Star), new GridLength(44), new GridLength(96)])
        {
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        }

        return row;
    }

    /// <summary>The change that writes the grid of the pattern shown: the plain parameter for the main pattern, else the patterns line with that one replaced.</summary>
    /// <param name="current">The pattern shown.</param>
    /// <param name="mainParameter">The plain parameter (pattern or strum).</param>
    /// <param name="grid">The new grids.</param>
    /// <param name="defined">The named patterns.</param>
    public static IReadOnlyList<(string Name, string Value)> ShownWrite(string current, string mainParameter, string grid, IReadOnlyList<NamedPattern> defined)
    {
        List<(string Name, string Value)> change = [];
        if (current == DrumPatternSet.Main) change.Add((mainParameter, grid));
        else change.Add(("patterns", DrumPatternSet.FormatPatterns(DrumPatternSet.SetGrid(defined, current, grid))));
        return change;
    }

    private static Button? LoopButton(StepEditorContext context)
    {
        if (context.Loop is not { } loop) return null;
        Button button = Small(context.Looping ? "■ Stop loop" : "▶ Loop", context.LoopTip ?? "Loop this block; changes play next loop");
        AutomationProperties.SetName(button, context.Looping ? "Stop loop" : "Loop");
        button.Click += (_, _) => loop();
        return button;
    }

    private static Button Cell(char value, bool onBeat, bool beyond, string name, Color? lit)
    {
        Button cell = new()
        {
            BorderBrush = EffectPlot.Paint(0x3F, 0x3F, 0x46),
            Foreground = Text,
            FontSize = 10,
            Padding = new Thickness(0),
            Opacity = beyond ? 0.4 : 1,
            Cursor = Cursors.Hand,
        };
        if (CellTemplates.Value is { } template) cell.Template = template;
        AutomationProperties.SetName(cell, name);
        Show(cell, value, onBeat, lit);
        return cell;
    }

    // the face of a cell for a value (also while a drag paints it, before the change is written)
    private static void Show(Button cell, char value, bool onBeat, Color? lit)
    {
        cell.Background = value switch
        {
            '.' => onBeat ? EffectPlot.Paint(0x3A, 0x3A, 0x40) : EffectPlot.Paint(0x2D, 0x2D, 0x30),
            _ when lit is { } own => StudioMaterials.Solid(StudioMaterials.StepLight(own, value switch { 'X' or '9' or 'D' => 9, 'o' or '3' or '5' or 'u' or 'd' => 4, _ => 7 }) ?? own),
            'X' or '9' or 'D' => EffectPlot.Paint(0x5F, 0xB3, 0xFF),
            'o' or '3' or '5' or 'u' or 'd' => EffectPlot.Paint(0x00, 0x7A, 0xCC, 0x80),
            _ => EffectPlot.Paint(0x00, 0x7A, 0xCC),
        };
        cell.Foreground = lit is not null && value != '.' ? StudioMaterials.DarkInkBrush : Text;
        cell.Content = value == '.' ? string.Empty : value.ToString();
        AutomationProperties.SetItemStatus(cell, value.ToString());
    }

    private static TextBlock RowName(string text, Brush colour) => new()
    {
        Text = text,
        Foreground = colour,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(0, 0, 6, 0),
        MinWidth = 44,
    };

    private static Button Small(string text, string tip)
    {
        Button button = new() { Content = text, ToolTip = tip, Padding = new Thickness(4, 0, 4, 0), Margin = new Thickness(2, 1, 0, 1), MinWidth = 20 };
        AutomationProperties.SetName(button, text);
        return button;
    }

    // a small number field of a voice: written when Enter is pressed or the focus leaves it, and only when the text changed
    private static TextBox NumberBox(string value, string name, string tip, bool enabled, Action<string> commit) => TextField(value, name, tip, 30, commit, enabled);

    private static TextBox TextField(string value, string name, string tip, double width, Action<string> commit, bool enabled = true)
    {
        TextBox box = new()
        {
            Text = value,
            Width = width,
            Margin = new Thickness(2, 1, 0, 1),
            Padding = new Thickness(1, 0, 1, 0),
            FontSize = 11,
            ToolTip = tip,
            IsEnabled = enabled,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        box.SetResourceReference(Control.BackgroundProperty, "Chrome");
        box.SetResourceReference(Control.ForegroundProperty, "Text");
        AutomationProperties.SetName(box, name);
        bool done = false;
        void Commit()
        {
            if (done || box.Text == value) return;
            done = true;   // the panel is drawn again by the change; a second Enter or the lost focus after it writes nothing more
            commit(box.Text);
        }

        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                Commit();
            }
            else if (e.Key == Key.Escape)
            {
                box.Text = value;
            }
        };
        box.LostKeyboardFocus += (_, _) => Commit();
        return box;
    }

    private static TextBlock Note(string text, Brush? colour = null) =>
        new() { Text = text, Foreground = colour ?? Muted, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };

    private static void Put(Grid grid, UIElement element, int row, int column)
    {
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        grid.Children.Add(element);
    }

    private static ControlTemplate? ParseTemplate()
    {
        try
        {
            return System.Windows.Markup.XamlReader.Parse(StudioTheme.InTheme(CellXaml)) as ControlTemplate;
        }
        catch (System.Windows.Markup.XamlParseException)
        {
            return null;
        }
    }
}

/// <summary>
/// The velocity lane of a drum voice (F7, the web's <c>.seqlane</c>): a bar per step as high as its velocity (0 to 9); a press and a drag set the bars under the pointer,
/// the bottom edge makes a rest, and the release hands the new grid over once. Steps past the voice's length are dimmed and not changed.
/// </summary>
public sealed class VelocityLane : FrameworkElement
{
    /// <summary>Gets or sets the brush of a bar.</summary>
    internal Brush Bar { get; set; } = EffectPlot.Paint(0x00, 0x7A, 0xCC);
    private static readonly Brush Track = EffectPlot.Paint(0x2D, 0x2D, 0x30);
    private readonly int length;
    private readonly int width;
    private readonly double cell;
    private readonly Action<string> commit;
    private string steps;
    private bool dragging;

    /// <summary>Initializes a new instance of the <see cref="VelocityLane"/> class.</summary>
    /// <param name="steps">The grid of the voice (as wide as the grid).</param>
    /// <param name="length">The steps the voice has.</param>
    /// <param name="width">The steps of the grid.</param>
    /// <param name="cell">The width of a step.</param>
    /// <param name="commit">Gets the new grid when a drag ends.</param>
    public VelocityLane(string steps, int length, int width, double cell, Action<string> commit)
    {
        this.steps = StepPatterns.Full(steps, width);
        this.length = length;
        this.width = width;
        this.cell = cell;
        this.commit = commit;
        Height = 14;
        Width = width * cell;
        Cursor = Cursors.SizeNS;
        HorizontalAlignment = HorizontalAlignment.Left;
    }

    /// <summary>Gets the grid as it is shown (with a drag that has not ended yet).</summary>
    public string Steps => steps;

    /// <summary>Sets the step under a point to the velocity of its height (what a press or a drag does); a point outside the steps of the voice changes nothing.</summary>
    /// <param name="at">The point in the lane.</param>
    public void SetAt(Point at)
    {
        int step = (int)Math.Floor(at.X / cell);
        if (step < 0 || step >= Math.Min(length, width)) return;
        double h = Math.Max(1, ActualHeight > 0 ? ActualHeight : Height);
        int level = (int)Math.Clamp(Math.Round((1 - (at.Y / h)) * 9), 0, 9);
        string next = StepPatterns.WithVelocity(steps, step, level, width);
        if (next == steps) return;
        steps = next;
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseLeftButtonDown(e);
        dragging = CaptureMouse();
        SetAt(e.GetPosition(this));
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseMove(e);
        if (dragging) SetAt(e.GetPosition(this));
    }

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!dragging) return;
        dragging = false;
        ReleaseMouseCapture();
        commit(steps);
    }

    /// <inheritdoc/>
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (!dragging) return;
        dragging = false;
        commit(steps);
    }

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        double h = ActualHeight > 0 ? ActualHeight : Height;
        for (int i = 0; i < width; i++)
        {
            double x = (i * cell) + 1;
            double w = Math.Max(1, cell - 2);
            drawingContext.PushOpacity(i < length ? 1 : 0.35);
            drawingContext.DrawRectangle(Track, null, new Rect(x, 0, w, h));
            double fill = h * StepPatterns.VelocityOf(steps[i]) / 9.0;
            if (fill > 0) drawingContext.DrawRectangle(Bar, null, new Rect(x, h - fill, w, fill));
            drawingContext.Pop();
        }
    }
}
