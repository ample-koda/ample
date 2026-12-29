using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The melody and chords editor of a midi-clip (plan/native-studio-gaps.md I3, web melody-editor.js): a piano roll for a <c>melody</c> line (draw, move, resize, erase)
/// and a bar ribbon with root and quality buttons and a keyboard picture for a <c>chords</c> line. The line in the song stays the only truth: every finished gesture is
/// one change of that parameter (one Undo step), the other lines of the clip are never touched, and a text the editor does not understand is left alone.
/// </summary>
public sealed partial class MelodyEditorWindow : Window
{
    private readonly SongDocument doc;
    private readonly MelodyRoll roll;
    private readonly WrapPanel ribbon = new() { Margin = new Thickness(8) };
    private readonly WrapPanel roots = new() { Margin = new Thickness(8, 0, 8, 4) };
    private readonly WrapPanel qualities = new() { Margin = new Thickness(8, 0, 8, 4) };
    private readonly ChordKeys keys = new() { Height = 70, Margin = new Thickness(8, 4, 8, 8), HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock textLine = new() { Margin = new Thickness(8, 4, 8, 6), TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Consolas") };
    private readonly TextBlock problemLine = new() { Margin = new Thickness(8, 4, 8, 0), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
    private readonly ToggleButton melodyMode, chordsMode;
    private readonly Button playButton;
    private readonly ScrollViewer rollScroll;
    private readonly StackPanel chordsPanel = new();
    private readonly DispatcherTimer playTimer = new() { Interval = TimeSpan.FromMilliseconds(20) };
    private List<(double At, IReadOnlyList<int> Pitches, int Velocity)> playEvents = [];
    private int playNext;
    private DateTime playStart;
    private double playEnd;
    private string lastValue = string.Empty;
    private bool quoted = true;
    private bool scrolled;
    private readonly TextBlock hint = new()
    {
        Text = "Click to draw a note, drag to move it, drag its right edge to make it longer, right-click or Delete to remove it.",
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(12, 0, 0, 0),
    };
    private IReadOnlyList<IReadOnlyList<ChordWord>> bars = [];
    private (int Bar, int Index) chosenChord;

    /// <summary>Opens the editor of a midi-clip of a song.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="block">The midi-clip.</param>
    /// <param name="mode">"melody" or "chords".</param>
    public MelodyEditorWindow(SongDocument doc, string block, string mode)
    {
        this.doc = doc ?? throw new ArgumentNullException(nameof(doc));
        Block = block;
        Mode = mode == "chords" ? "chords" : "melody";
        Title = "Melody editor - " + block;
        Width = 920;
        Height = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Back");
        roll = new MelodyRoll(this);
        rollScroll = new ScrollViewer { Content = roll, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        notationScroll = new ScrollViewer
        {
            Content = notation,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Visibility = Visibility.Collapsed,
        };
        melodyMode = new ToggleButton { Content = "Melody", Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(0, 0, 4, 0) };
        chordsMode = new ToggleButton { Content = "Chords", Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(0, 0, 12, 0) };
        melodyMode.Click += (_, _) => SwitchMode("melody");
        chordsMode.Click += (_, _) => SwitchMode("chords");
        playButton = Button("▶ Play", "Hear the line (a preview tone; the song is not built). Space plays and stops.", TogglePlay);
        System.Windows.Automation.AutomationProperties.SetName(playButton, "Play the line");
        StackPanel bar = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 8, 8, 4) };
        bar.Children.Add(melodyMode);
        bar.Children.Add(chordsMode);
        bar.Children.Add(playButton);
        bar.Children.Add(Button("Undo", "Undo the last change of the song" + KeyMap.Hint("undo"), () => doc.Undo()));
        bar.Children.Add(Button("Redo", "Redo" + KeyMap.Hint("redo"), () => doc.Redo()));
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        AddExtras(bar);
        bar.Children.Add(hint);

        StackPanel chordButtons = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 8, 4) };
        chordButtons.Children.Add(Button("+ Bar", "Add a bar with the chord C at the end", () => EditChords(b => [.. b, [new ChordWord("C", string.Empty, string.Empty)]], "Added a bar.")));
        chordButtons.Children.Add(Button("Two chords in this bar", "Put a second chord into the chosen bar (written Am.F)", ShareBar));
        chordButtons.Children.Add(Button("Remove", "Remove the chosen chord", RemoveChord));
        chordsPanel.Children.Add(Section("Bars"));
        chordsPanel.Children.Add(ribbon);
        chordsPanel.Children.Add(chordButtons);
        chordsPanel.Children.Add(Section("Root"));
        chordsPanel.Children.Add(roots);
        chordsPanel.Children.Add(Section("Quality"));
        chordsPanel.Children.Add(qualities);
        chordsPanel.Children.Add(keys);
        foreach (string root in MelodyText.Roots)
        {
            string r = root;
            ToggleButton b = Choice(r, "Set the root of the chosen chord", () => SetChord(c => c with { Root = r }));
            b.Tag = r;
            System.Windows.Automation.AutomationProperties.SetName(b, "Root " + r);
            roots.Children.Add(b);
        }

        foreach ((string suffix, string label) in MelodyText.QualityChoices)
        {
            string s = suffix;
            ToggleButton b = Choice(label, "Set the quality of the chosen chord", () => SetChord(c => c with { Quality = s }));
            b.Tag = s;
            System.Windows.Automation.AutomationProperties.SetName(b, "Quality " + label);
            qualities.Children.Add(b);
        }

        problemLine.SetResourceReference(TextBlock.ForegroundProperty, "Error");
        textLine.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        System.Windows.Automation.AutomationProperties.SetName(textLine, "Line text");
        Grid grid = new();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(problemLine, 1);
        Grid.SetRow(rollScroll, 2);
        ScrollViewer chordsScroll = new() { Content = chordsPanel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Grid.SetRow(chordsScroll, 2);
        Grid.SetRow(textLine, 4);
        grid.Children.Add(bar);
        grid.Children.Add(problemLine);
        grid.Children.Add(rollScroll);
        grid.Children.Add(chordsScroll);
        grid.Children.Add(textLine);
        AddLane(grid);
        Content = grid;
        chordsScroll.SetBinding(VisibilityProperty, new System.Windows.Data.Binding(nameof(Visibility)) { Source = chordsPanel });
        System.Windows.Automation.AutomationProperties.SetName(this, "Melody editor of " + block);

        doc.Checked += Reload;
        Closed += (_, _) =>
        {
            doc.Checked -= Reload;
            StopPlay();
        };
        playTimer.Tick += (_, _) => PlayTick();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Space && Keyboard.Modifiers == ModifierKeys.None) { TogglePlay(); e.Handled = true; }
            else if (e.Key == Key.Z && Keyboard.Modifiers == ModifierKeys.Control) { doc.Undo(); e.Handled = true; }
            else if (e.Key == Key.Y && Keyboard.Modifiers == ModifierKeys.Control) { doc.Redo(); e.Handled = true; }
            else if (e.Key == Key.Escape) { Close(); e.Handled = true; }
            else if (e.Key is Key.Delete or Key.Back && Mode == "melody") { roll.RemoveSelected(); e.Handled = true; }
        };
        Load();
    }

    /// <summary>Gets the midi-clip the editor edits.</summary>
    public string Block { get; }

    /// <summary>Gets the line that is edited: "melody" or "chords".</summary>
    public string Mode { get; private set; }

    /// <summary>Gets the melody as the editor shows it (also when it could not be read: then with its problem).</summary>
    public Melody Melody { get; private set; } = new([], [], 0, 0, string.Empty);

    /// <summary>Gets the bars of the chords line.</summary>
    public IReadOnlyList<IReadOnlyList<ChordWord>> Bars => bars;

    /// <summary>Gets the quarter beats per bar of the song.</summary>
    public double BeatsPerBar => ClipGrid.First;

    /// <summary>Gets the bars of the clip (a song can change its meter).</summary>
    internal RollBars ClipGrid { get; private set; } = RollBars.Of(4);

    private Ample.Language.ProjectInfo? here;   // the composition line from the bar where the clip starts

    /// <summary>Gets the beats the roll shows (the bars of the clip, longer when the melody is longer).</summary>
    public double TotalBeats { get; private set; } = 32;

    /// <summary>Gets the beat that plays, or null.</summary>
    public double? PlayBeat { get; private set; }

    private BlockNode? Node => doc.Parsed?.Blocks.FirstOrDefault(b => b.Name == Block);

    private string? Value(string name) => Node?.Parameters.FirstOrDefault(p => p.Name == name)?.Value;

    /// <summary>Writes a new melody as one change of the song (nothing when the text is the same).</summary>
    /// <param name="notes">The notes.</param>
    /// <param name="done">What changed.</param>
    internal void WriteMelody(IEnumerable<MelodyNote> notes, string done)
    {
        if (!Melody.Ok) return;
        string text = MelodyText.Melody(notes, Melody.Marks, Melody.TrailingRest);
        string value = MelodyText.Quote(text, quoted);
        if (value == lastValue) { roll.InvalidateVisual(); return; }
        lastValue = value;
        doc.SetParameter(Block, "melody", value);
        StatusLine(done);
        Melody = MelodyText.ParseMelody(value);   // shown at once; the check of the song confirms it a moment later
        textLine.Text = "melody " + value;
        roll.Refresh();
    }

    internal void Preview(int midi, int velocity = 100) => NotePreview.Shared.Play(midi, velocity);

    private void StatusLine(string line) => textLine.ToolTip = line;

    private void Reload(IReadOnlyList<Diagnostic> problems)
    {
        if (roll.Dragging) return;   // a drag in progress keeps its notes; the text it writes comes back here
        Load();
    }

    private void Load()
    {
        BlockNode? node = Node;
        here = SongTime.Here(doc.Parsed, Node?.Name);
        ClipGrid = RollBars.Of(doc.Parsed?.Project, node);
        bool hasMelody = node?.Parameters.Any(p => p.Name == "melody") == true, hasChords = node?.Parameters.Any(p => p.Name == "chords") == true;
        melodyMode.IsEnabled = hasMelody || !hasChords;
        chordsMode.IsEnabled = hasChords || !hasMelody;
        if (Mode == "melody" && !hasMelody && hasChords) Mode = "chords";
        if (Mode == "chords" && !hasChords && hasMelody) Mode = "melody";
        melodyMode.IsChecked = Mode == "melody";
        chordsMode.IsChecked = Mode == "chords";
        string value = Value(Mode) ?? string.Empty;
        lastValue = value;
        quoted = MelodyText.IsQuoted(value);
        int clipBars = int.TryParse(Value("bars"), NumberStyles.None, CultureInfo.InvariantCulture, out int b) && b is >= 1 and <= 999 ? b : 8;
        if (Mode == "melody")
        {
            Melody = MelodyText.ParseMelody(value);
            TotalBeats = ClipGrid.Start(Math.Max(clipBars, ClipGrid.Count(Melody.Total)) + 1);
            problemLine.Text = Melody.Ok ? string.Empty : Melody.Problem + ": the editor leaves the text alone; change it in the Source view.";
        }
        else
        {
            bars = MelodyText.ParseChords(value);
            if (chosenChord.Bar >= bars.Count || chosenChord.Index >= (bars.ElementAtOrDefault(chosenChord.Bar)?.Count ?? 0)) chosenChord = (0, 0);
            problemLine.Text = string.Empty;
            ShowChords();
        }

        problemLine.Visibility = problemLine.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        rollScroll.Visibility = Mode == "melody" ? Visibility.Visible : Visibility.Collapsed;
        chordsPanel.Visibility = Mode == "chords" ? Visibility.Visible : Visibility.Collapsed;
        if (Mode == "chords")
        {
            SizeToContent = SizeToContent.Height;   // Z21: the chords take the room they need, no empty space under the keys
        }
        else if (SizeToContent != SizeToContent.Manual)
        {
            SizeToContent = SizeToContent.Manual;
            Height = 560;
        }
        textLine.Text = Mode + " " + value;
        if (node is null) textLine.Text = Block + " is no longer in the song.";
        hint.Visibility = Mode == "melody" ? Visibility.Visible : Visibility.Collapsed;
        roll.Refresh();
        UpdateExtras();
        if (!scrolled && Mode == "melody" && Melody.Notes.Count > 0)
        {
            scrolled = true;   // the first time: the notes in view (the highest one near the top)
            double top = MelodyRoll.YOf(Math.Min(MelodyRoll.High, Melody.Notes.Max(n => n.Midi) + 4));
            Dispatcher.BeginInvoke(() => rollScroll.ScrollToVerticalOffset(top), DispatcherPriority.Loaded);
        }
    }

    private void SwitchMode(string mode)
    {
        StopPlay();
        Mode = mode;
        Load();
    }

    // ---- chords ----

    private void ShowChords()
    {
        ribbon.Children.Clear();
        (int keyRoot, bool minor) = MelodyText.KeyOf(null, bars.FirstOrDefault()?.FirstOrDefault());   // I3: the numerals are read in the key of the first chord
        for (int b = 0; b < bars.Count; b++)
        {
            StackPanel cell = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 10, 4) };
            TextBlock number = new() { Text = (b + 1).ToString(CultureInfo.InvariantCulture), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };
            number.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            cell.Children.Add(number);
            for (int i = 0; i < bars[b].Count; i++)
            {
                (int Bar, int Index) at = (b, i);
                ToggleButton chord = new()
                {
                    Content = new TextBlock
                    {
                        Text = bars[b][i].Name + Environment.NewLine + MelodyText.Roman(bars[b][i], keyRoot, minor),
                        TextAlignment = TextAlignment.Center,
                    },
                    IsChecked = at == chosenChord,
                    MinWidth = 54,
                    Padding = new Thickness(8, 4, 8, 4),
                    Margin = new Thickness(0, 0, 2, 0),
                };
                System.Windows.Automation.AutomationProperties.SetName(chord, $"Bar {b + 1} chord {bars[b][i].Name}");
                chord.Click += (_, _) =>
                {
                    chosenChord = at;
                    ShowChords();
                    foreach (int p in MelodyText.ChordSound(bars[at.Bar][at.Index])) Preview(p, 90);
                };
                cell.Children.Add(chord);
            }

            ribbon.Children.Add(cell);
        }

        ChordWord? chosen = bars.ElementAtOrDefault(chosenChord.Bar)?.ElementAtOrDefault(chosenChord.Index);
        keys.Show(chosen is null ? [] : MelodyText.ChordClasses(chosen));
        // Z21: the root and the quality of the chosen chord are lit (an enharmonic root, A# for Bb, lights its button too)
        foreach (ToggleButton b in roots.Children.OfType<ToggleButton>())
            b.IsChecked = chosen is { Raw: null } && MelodyText.SameRoot(chosen.Root, (string)b.Tag);
        foreach (ToggleButton b in qualities.Children.OfType<ToggleButton>())
            b.IsChecked = chosen is { Raw: null } && MelodyText.SameQuality(chosen.Quality, (string)b.Tag);
    }

    private void EditChords(Func<List<List<ChordWord>>, List<List<ChordWord>>> change, string done)
    {
        List<List<ChordWord>> copy = [.. bars.Select(b => b.ToList())];
        List<List<ChordWord>> next = [.. change(copy).Where(b => b.Count > 0)];
        string value = MelodyText.Quote(MelodyText.Chords(next), quoted);
        if (value == lastValue) return;
        lastValue = value;
        doc.SetParameter(Block, "chords", value);
        StatusLine(done);
        bars = MelodyText.ParseChords(value);   // shown at once; the check of the song confirms it a moment later
        if (chosenChord.Bar >= bars.Count || chosenChord.Index >= bars[chosenChord.Bar].Count) chosenChord = (Math.Max(0, bars.Count - 1), 0);
        textLine.Text = "chords " + value;
        ShowChords();
    }

    private void SetChord(Func<ChordWord, ChordWord> change)
    {
        if (bars.ElementAtOrDefault(chosenChord.Bar)?.ElementAtOrDefault(chosenChord.Index) is not { } chord) return;
        ChordWord start = chord.Raw is null ? chord : new ChordWord("C", string.Empty, string.Empty);   // a word that is not understood is replaced only on purpose
        ChordWord next = change(start);
        (int bar, int index) = chosenChord;
        EditChords(b => { b[bar][index] = next; return b; }, $"Bar {bar + 1}: {next.Name}.");
        foreach (int p in MelodyText.ChordSound(next)) Preview(p, 90);
    }

    private void ShareBar()
    {
        if (chosenChord.Bar >= bars.Count) return;
        int bar = chosenChord.Bar;
        EditChords(b => { b[bar].Add(b[bar][^1]); return b; }, $"Bar {bar + 1} holds {bars[bar].Count + 1} chords.");
    }

    private void RemoveChord()
    {
        if (bars.ElementAtOrDefault(chosenChord.Bar)?.ElementAtOrDefault(chosenChord.Index) is null) return;
        (int bar, int index) = chosenChord;
        chosenChord = (Math.Max(0, bar - (bars[bar].Count == 1 ? 1 : 0)), 0);
        EditChords(b => { b[bar].RemoveAt(index); return b; }, $"Removed a chord of bar {bar + 1}.");
    }

    // ---- the preview ----

    private void TogglePlay()
    {
        if (playTimer.IsEnabled) { StopPlay(); return; }
        if (Mode == "melody")
        {
            if (!Melody.Ok || Melody.Notes.Count == 0) return;
            playEvents = [.. Melody.Notes.Select(n => (n.At, (IReadOnlyList<int>)[n.Midi], MelodyText.EffectiveVelocity(n, Melody.Marks)))];
            playEnd = Melody.Notes.Max(n => n.At + n.Length);
        }
        else
        {
            playEvents = [];
            for (int b = 0; b < bars.Count; b++)
            {
                for (int i = 0; i < bars[b].Count; i++) playEvents.Add((ClipGrid.At(b + 1 + ((double)i / bars[b].Count)), MelodyText.ChordSound(bars[b][i]), 90));
            }

            playEnd = ClipGrid.Start(bars.Count + 1);
            if (playEvents.Count == 0) return;
        }

        playEvents.Sort((a, b) => a.At.CompareTo(b.At));
        double first = ClipGrid.Start(ClipGrid.BarOf(playEvents[0].At));   // a long rest in front is not waited for
        playStart = DateTime.UtcNow - TimeSpan.FromSeconds(SecondsAt(first));
        playNext = 0;
        playButton.Content = "■ Stop";
        playTimer.Start();
    }

    // the seconds of a beat of the clip, and back, at the speed of the preview and through the later tempos of the song
    private double SecondsAt(double beat) => SongPlaces.SecondsAt(here, SongPlaces.BarsOfQuarters(here, beat)) / Speed;

    private double BeatAt(double seconds) => SongPlaces.QuartersAt(here, SongPlaces.BarsAt(here, seconds * Speed));

    private void PlayTick()
    {
        double beat = BeatAt((DateTime.UtcNow - playStart).TotalSeconds);
        while (playNext < playEvents.Count && playEvents[playNext].At <= beat)
        {
            foreach (int p in playEvents[playNext].Pitches) Preview(p, playEvents[playNext].Velocity);
            playNext++;
        }

        PlayBeat = beat;
        roll.InvalidateVisual();
        if (beat > playEnd + 0.3) StopPlay();
    }

    private void StopPlay()
    {
        playTimer.Stop();
        PlayBeat = null;
        playButton.Content = "▶ Play";
        roll.InvalidateVisual();
    }

    private static ToggleButton Choice(string content, string tip, Action run)
    {
        ToggleButton b = new() { Content = content, ToolTip = tip, Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 4), MinWidth = 34 };
        b.Click += (_, _) => run();   // the lit state follows the chord (ShowChords), not the click
        return b;
    }

    private static Button Button(string content, string tip, Action run)
    {
        Button b = new() { Content = content, ToolTip = tip, Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 4), MinWidth = 34 };
        b.Click += (_, _) => run();
        return b;
    }

    private static TextBlock Section(string text)
    {
        TextBlock t = new() { Text = text, Margin = new Thickness(8, 8, 8, 2), FontWeight = FontWeights.SemiBold };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        return t;
    }

    /// <summary>The roll of a melody: keys on the left, a row per pitch and a column per beat; draw, move, resize and erase notes.</summary>
    internal sealed class MelodyRoll : FrameworkElement
    {
        internal const int Low = 36, High = 96;
        internal const double Row = 12, KeysWidth = 44, BeatWidth = 48, Top = 18;
        private static readonly Brush Back = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x1E, 0x1E, 0x1E)));
        private static readonly Brush BlackRow = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x25, 0x25, 0x26)));
        private static readonly Brush WhiteKey = Frozen(new SolidColorBrush(StudioTheme.Rgb(0xD8, 0xD8, 0xD8)));
        private static readonly Brush BlackKey = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x2D, 0x2D, 0x30)));
        private static readonly Brush Note = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x37, 0x94, 0xFF)));
        private static readonly Brush NoteChosen = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x6F, 0xB8, 0xFF)));
        private static readonly Brush Text = Frozen(new SolidColorBrush(StudioTheme.Rgb(0xF1, 0xF1, 0xF1)));
        private static readonly Brush Dim = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x9D, 0x9D, 0x9D)));
        private static readonly Pen BeatLine = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x2D, 0x2D, 0x30)), 1));
        private static readonly Pen BarLine = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x55, 0x55, 0x5E)), 1));
        private static readonly Pen Head = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0xF1, 0xF1, 0xF1)), 2));
        private static readonly Typeface Face = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        private readonly MelodyEditorWindow owner;
        private MelodyNote? chosen;
        private (MelodyNote Note, bool Edge, Point Start)? drag;
        private MelodyNote? dragShown;

        public MelodyRoll(MelodyEditorWindow owner)
        {
            this.owner = owner;
            Focusable = true;
            HorizontalAlignment = HorizontalAlignment.Left;
            VerticalAlignment = VerticalAlignment.Top;
            System.Windows.Automation.AutomationProperties.SetName(this, "Melody roll");
        }

        /// <summary>Gets whether a note is being dragged.</summary>
        public bool Dragging => drag is not null;

        private static double Grid => 0.5;

        public void Refresh()
        {
            Width = KeysWidth + (owner.TotalBeats * BeatWidth) + 8;
            Height = Top + ((High - Low + 1) * Row) + 4;
            if (chosen is not null) chosen = owner.Melody.Notes.FirstOrDefault(n => Math.Abs(n.At - chosen.At) < 1e-9 && n.Midi == chosen.Midi);
            InvalidateVisual();
        }

        internal static double XOf(double beat) => KeysWidth + (beat * BeatWidth);

        internal static double YOf(int midi) => Top + ((High - midi) * Row);

        internal static Rect Box(MelodyNote n) => new(XOf(n.At) + 1, YOf(n.Midi) + 1, Math.Max(4, (n.Length * BeatWidth) - 2), Row - 2);

        protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new DrawnViewPeer(this, "MelodyRoll");

        protected override void OnRender(DrawingContext dc)
        {
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip, w = ActualWidth, h = ActualHeight;
            dc.DrawRectangle(Back, null, new Rect(0, 0, w, h));
            for (int m = Low; m <= High; m++)
            {
                bool black = IsBlack(m);
                if (black) dc.DrawRectangle(BlackRow, null, new Rect(KeysWidth, YOf(m), w - KeysWidth, Row));
                dc.DrawRectangle(black ? BlackKey : WhiteKey, null, new Rect(0, YOf(m), KeysWidth - 2, Row - 1));
                if (m % 12 == 0) dc.DrawText(Label(MelodyText.NameOf(m), black ? Text : Back, dpi), new Point(4, YOf(m)));
            }

            RollBars grid = owner.ClipGrid;
            for (int beat = 0; beat <= (int)owner.TotalBeats; beat++)
            {
                bool barLine = grid.IsLine(beat);
                if (barLine && grid.Changes) continue;   // drawn below, each at its own place
                dc.DrawLine(barLine ? BarLine : BeatLine, new Point(XOf(beat), Top), new Point(XOf(beat), h));
                if (barLine) dc.DrawText(Label(grid.BarOf(beat).ToString(CultureInfo.InvariantCulture), Dim, dpi), new Point(XOf(beat) + 3, 2));
            }

            for (int bar = 1; grid.Changes && grid.Start(bar) <= owner.TotalBeats; bar++)
            {
                double x = XOf(grid.Start(bar));
                dc.DrawLine(BarLine, new Point(x, Top), new Point(x, h));
                dc.DrawText(Label(bar.ToString(CultureInfo.InvariantCulture), Dim, dpi), new Point(x + 3, 2));
            }

            foreach (MelodyNote n in owner.Melody.Notes)
            {
                MelodyNote shown = drag is { } d && ReferenceEquals(d.Note, n) && dragShown is { } moved ? moved : n;
                dc.DrawRectangle(ReferenceEquals(n, chosen) ? NoteChosen : Note, null, Box(shown));
            }

            if (owner.PlayBeat is { } at) dc.DrawLine(Head, new Point(XOf(at), 0), new Point(XOf(at), h));
        }

        private static FormattedText Label(string text, Brush brush, double dpi) =>
            new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 9, brush, dpi);

        private static bool IsBlack(int midi) => (((midi % 12) + 12) % 12) is 1 or 3 or 6 or 8 or 10;

        private MelodyNote? NoteAt(Point p) => owner.Melody.Notes.LastOrDefault(n => Box(n).Contains(p));

        private static double Snap(double beat) => Math.Max(0, Math.Floor(beat / Grid) * Grid);

        private static int PitchAt(double y) => Math.Clamp(High - (int)Math.Floor((y - Top) / Row), Low, High);

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            MouseFocus.Take(this);
            e.Handled = true;
            if (!owner.Melody.Ok) return;
            Point p = e.GetPosition(this);
            if (p.X < KeysWidth)
            {
                owner.Preview(PitchAt(p.Y));
                return;
            }

            if (NoteAt(p) is { } hit)
            {
                chosen = hit;
                drag = (hit, p.X > Box(hit).Right - 6, p);
                dragShown = null;
                CaptureMouse();
                owner.Preview(hit.Midi, MelodyText.EffectiveVelocity(hit, owner.Melody.Marks));
                InvalidateVisual();
                return;
            }

            double at = Snap((p.X - KeysWidth) / BeatWidth);
            int pitch = PitchAt(p.Y);
            double length = Math.Min(1, MelodyText.Room(owner.Melody.Notes, at, owner.TotalBeats + 64));
            if (length < Grid - 1e-9 || MelodyText.Overlaps(owner.Melody.Notes, at, length)) return;   // a melody plays one note at a time
            MelodyNote added = new(pitch, at, length, null);
            chosen = added;
            owner.Preview(pitch);
            owner.WriteMelody([.. owner.Melody.Notes, added], $"Drew {MelodyText.NameOf(pitch)} at beat {MelodyText.Short(at + 1)}.");
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (drag is not { } d || !IsMouseCaptured) return;
            Point p = e.GetPosition(this);
            if (Math.Abs(p.X - d.Start.X) < 3 && Math.Abs(p.Y - d.Start.Y) < 3) return;
            double beats = (p.X - d.Start.X) / BeatWidth;
            MelodyNote next;
            if (d.Edge)
            {
                double room = MelodyText.Room(owner.Melody.Notes, d.Note.At, owner.TotalBeats + 64, d.Note);
                next = d.Note with { Length = Math.Clamp(Math.Round((d.Note.Length + beats) / Grid) * Grid, Grid, Math.Max(Grid, room)) };
            }
            else
            {
                double at = Math.Max(0, Math.Round((d.Note.At + beats) / Grid) * Grid);
                next = d.Note with { At = at, Midi = PitchAt(p.Y) };
                if (next.Midi != (dragShown ?? d.Note).Midi) owner.Preview(next.Midi);
            }

            dragShown = next;
            InvalidateVisual();
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (drag is not { } d) return;
            drag = null;
            ReleaseMouseCapture();
            MelodyNote? to = dragShown;
            dragShown = null;
            if (to is null || to == d.Note) { InvalidateVisual(); return; }
            List<MelodyNote> others = [.. owner.Melody.Notes.Where(n => !ReferenceEquals(n, d.Note))];
            if (MelodyText.Overlaps(others, to.At, to.Length))
            {
                InvalidateVisual();   // a note never lies over another: it goes back
                return;
            }

            chosen = to;
            owner.WriteMelody([.. others, to], d.Edge ? $"{MelodyText.NameOf(to.Midi)} lasts {MelodyText.Short(to.Length)} beat(s)." : $"Moved a note to {MelodyText.NameOf(to.Midi)}.");
        }

        protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseRightButtonUp(e);
            if (!owner.Melody.Ok || NoteAt(e.GetPosition(this)) is not { } hit) return;
            e.Handled = true;
            owner.WriteMelody(owner.Melody.Notes.Where(n => !ReferenceEquals(n, hit)), $"Removed {MelodyText.NameOf(hit.Midi)}.");
        }

        public void RemoveSelected()
        {
            if (chosen is not { } c || !owner.Melody.Ok) return;
            chosen = null;
            owner.WriteMelody(owner.Melody.Notes.Where(n => !ReferenceEquals(n, c)), $"Removed {MelodyText.NameOf(c.Midi)}.");
        }

        private static T Frozen<T>(T f)
            where T : Freezable
        {
            f.Freeze();
            return f;
        }
    }

    /// <summary>Two octaves of keys with the notes of the chosen chord lit (the bass in another colour).</summary>
    internal sealed class ChordKeys : FrameworkElement
    {
        private static readonly Brush White = StaticFrozen.Of(new SolidColorBrush(StudioTheme.Rgb(0xD8, 0xD8, 0xD8)));
        private static readonly Brush Black = StaticFrozen.Of(new SolidColorBrush(StudioTheme.Rgb(0x2D, 0x2D, 0x30)));
        private static readonly Brush Lit = StaticFrozen.Of(new SolidColorBrush(StudioTheme.Rgb(0x37, 0x94, 0xFF)));
        private static readonly Brush Bass = StaticFrozen.Of(new SolidColorBrush(StudioTheme.Rgb(0xF2, 0x99, 0x4A)));
        private static readonly Pen Edge = StaticFrozen.Of(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x3F, 0x3F, 0x46)), 1));
        private IReadOnlyList<int> classes = [];

        public ChordKeys()
        {
            Width = 14 * 22;
            System.Windows.Automation.AutomationProperties.SetName(this, "Keys of the chord");
        }

        public void Show(IReadOnlyList<int> pitchClasses)
        {
            classes = pitchClasses;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            int[] whites = [0, 2, 4, 5, 7, 9, 11];
            double kw = 22, h = ActualHeight;
            Brush Fill(int pc, Brush normal) => classes.Count > 0 && classes[0] == pc ? Bass : classes.Contains(pc) ? Lit : normal;
            for (int i = 0; i < 14; i++) dc.DrawRectangle(Fill(whites[i % 7], White), Edge, new Rect(i * kw, 0, kw, h));
            for (int i = 0; i < 14; i++)
            {
                int pc = whites[i % 7];
                if (pc is 4 or 11) continue;
                dc.DrawRectangle(Fill(pc + 1, Black), Edge, new Rect((i * kw) + (kw * 0.65), 0, kw * 0.7, h * 0.6));
            }
        }
    }
}
