using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Ample.Language;
using Ample.Serendipity.Controls;
using Ample.Serendipity.MidiLive;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity;

/// <summary>
/// The Keyboard panel (M25, contract part 8; the twin of the web's keyboard dock, <c>web/app/keys-dock.js</c>): what the keys play, the recording strip or the take
/// that was just played (<c>KeyboardPanel.Take.cs</c>), the pitch wheel and the keys, and the bar of the whole range when there is height for it. With a
/// <see cref="KeyboardHost.Router"/> it only sends its keys there; without one it plays the live instruments of the Fuse chain, the General MIDI sound of the chosen
/// block or its own instrument. The computer keyboard plays only while the panel has the focus.
/// </summary>
public sealed partial class KeyboardPanel : UserControl, IStudioPanel
{
    private const double FullHeight = 240;   // from here on the bar of the range is shown
    private const double LowHeight = 260;   // under it a take that waits takes the place of the instrument row
    private const double PlanHeight = 340;   // from here on a narrow panel has room for the whole plan of a take
    private const double LowNarrow = 300;   // the same in a narrow panel, where the controls take more lines
    private const double KeysHeight = 60;
    private const double NarrowWidth = 640;   // under it the count-in is chosen in the recording options, so the strip stays one line

    private readonly KeyboardHost host;
    private readonly KeysSurface keys = new();
    private readonly KeysOverview overview = new() { Margin = new Thickness(28, 4, 0, 0) };
    private readonly BendWheel wheel = new();
    private readonly Flyout instrument;
    private readonly InstrumentList instruments = new();
    private SoundSetPanel? sets;
    private readonly List<MenuItem> soundRows = [];   // of the open list of General MIDI sounds
    private Dictionary<string, string> cannot = [];   // the blocks the keys cannot play, with the reason
    private AmpleDocument? asked;   // the song the reasons are of, or are asked for
    private SongDocument? askedIn;   // and its document: a block of another song can have the same name
    private readonly TextBlock plays = NeonParts.Label("Plays: -", "Text", 12);
    private readonly TextBlock way = NeonParts.Label(string.Empty, "Muted", 11);
    private readonly TextBlock says = NeonParts.Label(string.Empty, "Warning", 12);
    private readonly StackPanel notHeard = new();
    private readonly SegmentedChoice? effects;
    private readonly SegmentedChoice? pluginKeys;
    private readonly FieldRow? pluginRow;
    private readonly StackPanel instrumentRow;
    private StackPanel right = new();   // More and All notes off
    private readonly ScrollViewer top = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
    private readonly Flyout notHeardButton;
    private readonly TextBlock range = NeonParts.Label(string.Empty, "Text", 12);
    private readonly TextBlock transposeLabel = NeonParts.Label("0 st", "Text", 12);
    private readonly Flyout scaleButton;
    private readonly ToggleButton hold = Switch("Hold", "Keep the notes sounding after the keys are let go");
    private readonly ToggleButton midi = Switch("MIDI in", "Play with MIDI devices");
    private readonly CheckBox lockBox = new() { Content = "Lock keys to the scale", ToolTip = "A key outside the scale plays the nearest note of the scale" };
    private readonly Dictionary<Key, int> down = [];   // the keys of the computer keyboard that are held, and the pitch each one plays
    private readonly DispatcherTimer refresh = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly Dictionary<int, (int Pitch, string Port)> sounding = [];   // a pressed key, the pitch it sounds (transposed, on the scale) and where it was pressed
    private readonly Dictionary<int, string> holding = [];   // pitches Hold keeps sounding after their key was let go
    private bool fixedVelocity;
    private int ownProgram;
    private bool custom;
    private long previewTicket;
    private bool[]? scale;
    private string scaleName = "off";
    private int root;
    private int transpose;
    private string? drums;   // the drum block that plays
    private (int First, int Last)? beforeDrums;   // the view before it went to the drums

    /// <summary>Initializes a new instance of the <see cref="KeyboardPanel"/> class.</summary>
    /// <param name="host">What it needs from the Studio.</param>
    public KeyboardPanel(KeyboardHost host)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        MinWidth = 360;
        Focusable = true;
        FocusVisualStyle = null;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        AutomationProperties.SetName(this, "Keyboard");

        if (host.Effects is not null)
        {
            effects = new SegmentedChoice("Effects while playing", [.. LiveEffectChoices.Labels.Select(l => new Segment(l.Label))], 1);
            effects.Chosen += i => host.SetEffects?.Invoke(LiveEffectChoices.Labels[i].Value);
        }

        if (host.PlaysPlugin is not null)
        {
            pluginKeys = new SegmentedChoice(PluginKeysChoice.Title,
                [.. PluginKeysChoice.Labels.Select((l, i) => new Segment(l.Label, i == 0 ? PluginKeysChoice.SharedTip : PluginKeysChoice.OwnTip))], 0);
            pluginKeys.Chosen += i => host.SetPluginKeys?.Invoke(PluginKeysChoice.Labels[i].Value);
            pluginRow = new FieldRow(PluginKeysChoice.Title, pluginKeys) { Visibility = Visibility.Collapsed };
        }

        instrument = new Flyout("Instrument", "What the keys play", InstrumentChoices()) { Trims = true };
        instruments.Chosen += ChooseInstrument;
        instrument.Opening += BeginInstruments;
        instrument.Shown += () => Dispatcher.BeginInvoke(instruments.FocusCurrent, DispatcherPriority.Input);   // a row that is not on the screen yet takes no focus
        notHeardButton = new Flyout("Effects not heard", "The effects the keys do not go through, and why", notHeard) { Visibility = Visibility.Collapsed };
        scaleButton = new Flyout("Scale: Off", "Mark a scale on the keys", ScaleChoices());
        countInGroup = Group(NeonParts.Label("Count-in", "Muted", 11), countIn);
        optionsButton = new Flyout("Recording options", "The song, the loop, punch in and out, the latency", options);
        takesButton = new Flyout("Takes", "The last takes with their own timing", takeList);
        moreButton = new Flyout("More", "Export to MIDI, or copy as a clip", MakeMore());

        Grid all = new() { Margin = new Thickness(8) };
        foreach (GridLength height in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto })
        {
            all.RowDefinitions.Add(new RowDefinition { Height = height });
        }

        DockPanel row = new() { Margin = new Thickness(0, 4, 0, 0) };
        DockPanel.SetDock(wheel, Dock.Left);
        row.Children.Add(wheel);
        row.Children.Add(keys);
        instrumentRow = InstrumentRow();
        StackPanel controls = new();
        foreach (UIElement part in new UIElement[] { instrumentRow, BuildRecording(), message }) controls.Children.Add(part);
        top.Content = controls;
        int at = 0;
        foreach (UIElement part in new UIElement[] { top, row, overview })
        {
            Grid.SetRow(part, at++);
            all.Children.Add(part);
        }

        Content = all;
        WireKeys();
        (int first, int last) = VirtualKeys.RangeFor(3, 2);
        SetRange(first, last, false);
        SizeChanged += (_, _) => Fit();
        IsKeyboardFocusWithinChanged += (_, _) => ShowLetters();
        overview.SizeChanged += (_, _) => Fit();
        controls.SizeChanged += (_, _) => Fit();
        refresh.Tick += (_, _) => ShowNow();
        Hook();
        ShowTarget();
    }

    /// <summary>Gets or sets the own General MIDI program of the keyboard, 0 to 127.</summary>
    public int OwnProgram
    {
        get => ownProgram;
        set
        {
            int next = Math.Clamp(value, 0, 127);
            if (next == ownProgram) return;
            ownProgram = next;
            MarkSound();
        }
    }

    /// <summary>Gets the value of the pitch wheel, -1 to 1.</summary>
    public double Bend { get; private set; }

    /// <summary>Gets or sets the semitones the wheel bends at its ends: 1 to 24.</summary>
    public double WheelRange { get; set; } = 2;

    /// <summary>Gets a value indicating whether the bar of the whole range is shown.</summary>
    public bool IsFull => overview.Visibility == Visibility.Visible;

    /// <summary>Gets the transpose in semitones.</summary>
    public int Transpose => transpose;

    /// <summary>Gets the first pitch shown.</summary>
    public int First => keys.First;

    /// <summary>Gets the last pitch shown.</summary>
    public int Last => keys.Last;

    /// <summary>Gets the range label ("C3 – C5").</summary>
    public string RangeText => range.Text;

    /// <summary>Gets the list of the instruments.</summary>
    internal InstrumentList Instruments => instruments;

    /// <summary>Gets the rows of the open list of General MIDI sounds; none while it is closed.</summary>
    internal IReadOnlyList<MenuItem> SoundRows => soundRows;

    /// <summary>Gets the line that says what plays.</summary>
    public string PlayingText => plays.Text;

    /// <summary>Gets the line about a sound that does not play as it should, or an empty text.</summary>
    public string SaysText => says.Visibility == Visibility.Visible ? says.Text : string.Empty;

    /// <summary>The panel is shown.</summary>
    public void Opened()
    {
        Hook();
        takes.StartPumping();
        ShowTarget();
        ShowNow();
        refresh.Start();
        if (takes.IsNew && takes.Settings.KeepAtOnce && IsReviewing) KeepAtOnce();   // it ended while the panel was closed
        takes.IsNew = false;
    }

    /// <summary>A key sounds in the plugin of the song: that is said once to a person, not over a take.</summary>
    public void TellPluginShared()
    {
        if (host.PluginShareTold?.Invoke() != false || takes.IsOn || IsReviewing) return;
        Say(MessageKind.Info, PluginKeysChoice.Notice, PluginKeysChoice.NoticeAction, () => host.SetPluginKeys?.Invoke(Ample.Storage.Projects.ProjectPluginKeys.Own));
        host.RememberPluginShare?.Invoke();
    }

    /// <summary>The panel is closed: its keys are let go. The recorder of the Studio goes on, and a take waits in it until the panel is shown again.</summary>
    public void Closed()
    {
        refresh.Stop();
        listen.Stop();
        ReleaseAll();
        LetGoOfHeld();
        if (Bend != 0 && !Send(Message(LivePorts.Screen, LiveMidiKind.Bend, 0, 8192))) LiveBends.Set(1, 0);
        Bend = 0;
        if (ownTakes && takes.IsOn) takes.Stop();
        Unhook();
        if (ownTakes) takes.StopPumping();
    }

    /// <summary>Gets a value indicating whether a key is sounding.</summary>
    /// <param name="pitch">The pitch.</param>
    /// <returns>True when lit.</returns>
    public bool IsSounding(int pitch) => keys.IsLit(pitch);

    /// <summary>Plays a key, as a press on the keys does.</summary>
    /// <param name="pitch">The pitch.</param>
    /// <param name="noteVelocity">The velocity.</param>
    public void NoteOn(int pitch, int noteVelocity) => Strike(pitch, noteVelocity, LivePorts.Screen);

    private void Strike(int pitch, int noteVelocity, string port)
    {
        if (pitch is < 0 or > 127) return;
        int sound = SoundOf(pitch);
        if (sounding.Remove(pitch, out (int Pitch, string Port) before)) Silence(before.Pitch, before.Port);   // the same key again
        sounding[pitch] = (sound, port);
        if (holding.Remove(sound, out string? from)) Silence(sound, from);   // a held note struck again starts anew
        keys.Light(pitch, true);
        if (!Send(Message(port, LiveMidiKind.NoteOn, sound, Math.Clamp(noteVelocity, 1, 127)))) Sound(sound, noteVelocity);
    }

    /// <summary>Lets go of a key (with Hold on, its note keeps sounding until Hold is let go).</summary>
    /// <param name="pitch">The pitch.</param>
    public void NoteOff(int pitch)
    {
        keys.Light(pitch, false);
        if (!sounding.Remove(pitch, out (int Pitch, string Port) sound)) return;
        if (hold.IsChecked == true)
        {
            holding[sound.Pitch] = sound.Port;
            return;
        }

        Silence(sound.Pitch, sound.Port);
    }

    /// <summary>The pitch a key sounds: transposed, and on the scale when the keys are locked to it.</summary>
    /// <param name="pitch">The key.</param>
    /// <returns>The pitch, 0 to 127.</returns>
    public int SoundOf(int pitch) => Math.Clamp(VirtualKeys.SnapToScale(pitch + transpose, lockBox.IsChecked == true ? scale : null), 0, 127);

    /// <summary>Lights a key that a MIDI device plays (it sounds through MIDI in already).</summary>
    /// <param name="pitch">The pitch.</param>
    /// <param name="on">Whether it is down.</param>
    public void MidiLight(int pitch, bool on)
    {
        if (pitch is >= 0 and <= 127) keys.Light(pitch, on);
    }

    /// <summary>Shows where the wheel of a MIDI device is.</summary>
    /// <param name="semitones">The bend in semitones.</param>
    public void ShowMidiWheel(double semitones) => wheel.Show(semitones / Math.Max(1, WheelRange));

    /// <summary>Moves the transpose by semitones (-24 to 24).</summary>
    /// <param name="by">The semitones.</param>
    public void TransposeBy(int by)
    {
        transpose = Math.Clamp(transpose + by, -24, 24);
        transposeLabel.Text = (transpose > 0 ? "+" : string.Empty) + transpose.ToString(CultureInfo.InvariantCulture) + " st";
    }

    /// <summary>Marks a scale on the keys.</summary>
    /// <param name="name">A name of <see cref="VirtualKeys.Scales"/>, or "off".</param>
    /// <param name="rootClass">The root, 0 for C.</param>
    public void UseScale(string name, int rootClass)
    {
        (scaleName, root) = (name, Math.Clamp(rootClass, 0, 11));
        scale = VirtualKeys.ScaleSet(root, scaleName);
        keys.SetScale(scale, root);
        scaleButton.Label = scale is null ? "Scale: Off" : "Scale: " + VirtualKeys.Roots[root] + " " + scaleName;
    }

    /// <summary>Shows other keys.</summary>
    /// <param name="first">The first pitch.</param>
    /// <param name="last">The last pitch.</param>
    /// <param name="byHand">Whether they were chosen by hand (the size of the panel then does not change them).</param>
    public void SetRange(int first, int last, bool byHand)
    {
        (int a, int b) = VirtualKeys.SnapRange(first, last);
        foreach (int pitch in sounding.Keys.ToList()) NoteOff(pitch);
        custom = byHand;
        keys.SetRange(a, b);
        overview.Show(a, b);
        range.Text = VirtualKeys.PitchName(a) + " – " + VirtualKeys.PitchName(b);
        ShowLetters();
    }

    /// <summary>Gets the first pitch shown: the letters of the computer keyboard begin at the first C from there, also in the rest of the window.</summary>
    internal int FirstPitch => keys.First;

    /// <summary>Gets the letters on the keys.</summary>
    internal IReadOnlyDictionary<int, KeyCap> Letters => keys.Caps;

    /// <summary>Writes the letters of the computer keyboard on the keys they play, while they play: this panel has the focus, or they play in the whole window.</summary>
    internal void ShowLetters() => keys.Caps = IsKeyboardFocusWithin || host.LettersPlay?.Invoke() == true
        ? LettersOf(StudioBehaviour.Of("typing.layout"), keys.First, keys.Last, MainWindow.LetterAt) : new Dictionary<int, KeyCap>();

    /// <summary>The letters on the keys of a range.</summary>
    /// <param name="layout">The layout (<see cref="TypingLayout"/>).</param>
    /// <param name="first">The first pitch.</param>
    /// <param name="last">The last pitch.</param>
    /// <param name="letterAt">The letter this keyboard has at a place: its scan code and the letter of a qwerty keyboard.</param>
    /// <returns>The letters by pitch.</returns>
    internal static IReadOnlyDictionary<int, KeyCap> LettersOf(string? layout, int first, int last, Func<int, char, char> letterAt) => TypingLayout.Keys(layout)
        .Select(k => (Pitch: TypingLayout.Pitch(k.Scan, layout, first), Cap: new KeyCap(letterAt(k.Scan, k.Letter), k.High)))
        .Where(k => k.Pitch is { } pitch && pitch <= last).ToDictionary(k => k.Pitch!.Value, k => k.Cap);

    /// <summary>One octave down or up, with the same number of keys.</summary>
    /// <param name="by">-1 or 1.</param>
    public void Octave(int by)
    {
        int span = keys.Last - keys.First;
        int octave = (int)Math.Floor(keys.First / 12.0) - 1 + by;
        int first = Math.Clamp((Math.Clamp(octave, -1, 8) + 1) * 12, 0, 127 - span);
        SetRange(first, first + span, custom);
    }

    /// <summary>Fewer (bigger) or more (smaller) keys around the same middle.</summary>
    /// <param name="more">True for more keys.</param>
    public void Zoom(bool more)
    {
        (int a, int b) = VirtualKeys.ZoomRange(keys.First, keys.Last, more);
        SetRange(a, b, true);
    }

    /// <inheritdoc/>
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPreviewKeyDown(e);
        // the computer keyboard plays only here, never while a value is typed or chosen, and never with a modifier (shortcuts stay shortcuts)
        if (e.Handled || Keyboard.Modifiers != ModifierKeys.None || NeedsLetters(e.OriginalSource)) return;
        int scan = MainWindow.ScanOf(e.Key);
        if (TypingLayout.OctaveStep(scan) is not 0 and var step)
        {
            e.Handled = true;
            Octave(step);
            return;
        }

        if (TypingLayout.Pitch(scan, StudioBehaviour.Of("typing.layout"), keys.First) is not { } pitch) return;
        e.Handled = true;
        if (!down.TryAdd(e.Key, pitch)) return;   // the key repeats while it is held
        Strike(pitch, 100, LivePorts.Computer);
    }

    /// <inheritdoc/>
    protected override void OnPreviewKeyUp(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPreviewKeyUp(e);
        if (!down.Remove(e.Key, out int pitch)) return;
        e.Handled = true;
        NoteOff(pitch);
    }

    internal void ShowTarget()
    {
        SongDocument? doc = host.Song();
        (string what, string source, bool live) = Playing(doc);
        instrument.Label = what;
        plays.Text = "Plays: " + what;
        ShowInstruments(doc);
        way.Text = source;
        way.SetResourceReference(TextBlock.ForegroundProperty, live ? "Muted" : "Warning");
        way.ToolTip = source;
        KeysDrums? kit = host.Drums?.Invoke();
        keys.Voices = kit?.Keys?.Names;
        LookAtDrums(kit?.Block);
        string about = string.Join(' ', new[] { host.Says?.Invoke() ?? string.Empty, DrumWords.NoKey(kit?.Keys) }.Where(s => s.Length > 0));
        if (says.Text != about) says.Text = about;
        says.Visibility = about.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        LiveEffectsReport? report = host.EffectsReport?.Invoke();
        string words = report?.Summary ?? string.Empty;
        notHeardButton.Visibility = words.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (words.Length > 0 && notHeardButton.Label != words) notHeardButton.Label = words;
        notHeardButton.ToolTip = report?.Tip;
        if (effects is not null && host.Effects is { } chosen)
        {
            effects.ToolTip = report?.Tip;
            effects.SelectedIndex = Math.Max(0, LiveEffectChoices.Labels.ToList().FindIndex(l => l.Value == chosen()));
        }

        if (pluginRow is not null && pluginKeys is not null)
        {
            pluginRow.Visibility = host.PlaysPlugin?.Invoke() == true ? Visibility.Visible : Visibility.Collapsed;
            pluginKeys.SelectedIndex = Math.Max(0, PluginKeysChoice.Labels.ToList().FindIndex(l => l.Value == host.PluginKeys?.Invoke()));
        }

        if (host.MidiIsOn is { } isOn) midi.IsChecked = isOn();
    }

    /// <summary>Gets the voice on each key, or null when no drum-voice block plays.</summary>
    internal IReadOnlyList<string?>? Voices => keys.Voices;

    // a drum block that is chosen shows its drums, from the first pad on; another sound gives the view back. Never under a hand that plays, in a take, or over a view that was chosen
    private void LookAtDrums(string? block)
    {
        if (block == drums) return;
        bool first = drums is null, last = block is null;
        drums = block;
        (int First, int Last)? back = last ? beforeDrums : null;
        if (last) beforeDrums = null;
        if (custom || sounding.Count > 0 || takes.IsOn) return;
        int octaves = Math.Max(1, (keys.Last - keys.First) / 12);
        if (first && !last && keys.First != Ample.Audio.Live.DrumKeys.FirstPad)
        {
            beforeDrums = (keys.First, keys.Last);
            (int a, int b) = VirtualKeys.WithOctaves(Ample.Audio.Live.DrumKeys.FirstPad, octaves);
            SetRange(a, b, false);
        }
        else if (back is { } was && keys.First == Ample.Audio.Live.DrumKeys.FirstPad)
        {
            (int a, int b) = VirtualKeys.WithOctaves(was.First, octaves);
            SetRange(a, b, false);
        }
    }

    /// <summary>Gets a value indicating whether the choice "Plugins on the keys" is offered.</summary>
    internal bool OffersPluginKeys => pluginRow?.Visibility == Visibility.Visible;

    /// <summary>Gets a value indicating whether the count-in is in the strip.</summary>
    internal bool ShowsCountIn => countInGroup.Visibility == Visibility.Visible;

    /// <summary>Gets a value indicating whether the row of the instrument is shown.</summary>
    internal bool ShowsInstrument => instrumentRow.Visibility == Visibility.Visible;

    // the keys always keep their place; what is above them scrolls when it is higher than what is left
    private void Fit()
    {
        if (ActualHeight <= 0) return;   // not on the screen yet
        bool low = IsReviewing && ActualHeight < (ActualWidth < NarrowWidth ? LowNarrow : LowHeight);
        instrumentRow.Visibility = low ? Visibility.Collapsed : Visibility.Visible;
        overview.Visibility = ActualHeight >= FullHeight && !low ? Visibility.Visible : Visibility.Collapsed;
        countInGroup.Visibility = ActualWidth < NarrowWidth ? Visibility.Collapsed : Visibility.Visible;
        double below = KeysHeight + 20 + (IsFull ? overview.ActualHeight + 4 : 0);
        instrument.MaxWidth = Math.Max(80, ActualWidth - right.ActualWidth - 104);   // the word before it, the margins and the scroll bar
        PlanLines(low || (ActualWidth < NarrowWidth && ActualHeight < PlanHeight));
        // the notes of a take are never cut: the keys give way
        top.MaxHeight = WholeRows(Math.Max(Math.Max(48, ActualHeight - below), Math.Min(LeastReview(), Math.Max(48, ActualHeight - 48))));
    }

    // a row of controls or a line of text is shown whole or not at all: one that does not fit is reached by scrolling
    private double WholeRows(double most)
    {
        if (top.Content is not FrameworkElement content || content.ActualHeight <= most) return most;
        List<(double From, double To)> rows = [.. Heights(content, content)];
        double cut = most;
        while (rows.Where(r => r.From < cut - 0.5 && r.To > cut + 0.5).Select(r => (double?)r.From).Min() is { } from) cut = from;   // a part beside it can begin higher
        return cut >= 24 ? cut : most;
    }

    private static IEnumerable<(double From, double To)> Heights(DependencyObject at, FrameworkElement content)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(at, i);
            if (child is UIElement { Visibility: not Visibility.Visible }) continue;
            if (child is ButtonBase or ComboBox or TextBoxBase or TextBlock { Text.Length: > 0 })
            {
                FrameworkElement control = (FrameworkElement)child;
                double from = control.TranslatePoint(default, content).Y;
                if (control.ActualHeight > 0) yield return (from, from + control.ActualHeight);
                continue;
            }

            foreach ((double, double) height in Heights(child, content)) yield return height;
        }
    }

    private static ToggleButton Switch(string text, string tip)
    {
        ToggleButton button = new() { Content = text, ToolTip = tip, Padding = new Thickness(8, 1, 8, 1), MinHeight = 24 };
        AutomationProperties.SetName(button, text);
        return button;
    }

    // a group stays together when the row wraps
    private static StackPanel Group(params UIElement[] parts)
    {
        StackPanel group = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 16, 4) };
        foreach (UIElement part in parts)
        {
            if (part is FrameworkElement element) (element.VerticalAlignment, element.Margin) = (VerticalAlignment.Center, new Thickness(0, 0, 4, 0));
            group.Children.Add(part);
        }

        return group;
    }

    private static Button Act(string text, string name, string tip, Action act)
    {
        Button button = NeonParts.Small(text, name, tip);
        button.MinHeight = 24;
        button.Click += (_, _) => act();
        return button;
    }

    private static LiveMidiMessage Message(string port, LiveMidiKind kind, int number, int value) => new(port, kind, 1, number, value, Stopwatch.GetTimestamp());

    // a box or a list that needs the letters itself
    private static bool NeedsLetters(object source) => source is TextBoxBase or ComboBox or ComboBoxItem or MenuItem;

    private StackPanel InstrumentRow()
    {
        AutomationProperties.SetName(range, "Keyboard range");
        AutomationProperties.SetName(transposeLabel, "Transpose");
        AutomationProperties.SetName(way, "How the keys play");
        (transposeLabel.MinWidth, transposeLabel.TextAlignment) = (34, TextAlignment.Center);
        // a part of its own: it stands beside the instrument, or whole on the next line
        (way.MaxWidth, way.TextWrapping, way.TextTrimming, way.Margin) = (320, TextWrapping.Wrap, TextTrimming.None, new Thickness(0, 0, 16, 4));
        hold.Click += (_, _) =>
        {
            if (hold.IsChecked != true) LetGoOfHeld();
        };
        midi.Click += (_, _) => midi.IsChecked = host.MidiIn?.Invoke(midi.IsChecked == true) ?? false;
        midi.Visibility = host.MidiIn is null ? Visibility.Collapsed : Visibility.Visible;

        WrapPanel groups = new();
        StackPanel chosen = Group(NeonParts.Label("Instrument", "Muted", 11), instrument);
        chosen.Margin = new Thickness(0, 0, 4, 4);
        groups.Children.Add(chosen);
        groups.Children.Add(way);
        (notHeardButton.VerticalAlignment, notHeardButton.Margin) = (VerticalAlignment.Center, new Thickness(0, 0, 16, 4));
        groups.Children.Add(notHeardButton);
        groups.Children.Add(Group(
            NeonParts.Label("Octave", "Muted", 11), Act("◀", "Octave down", "One octave down", () => Octave(-1)), range, Act("▶", "Octave up", "One octave up", () => Octave(1))));
        groups.Children.Add(Group(
            NeonParts.Label("Transpose", "Muted", 11), Act("-", "Transpose down", "One semitone down", () => TransposeBy(-1)), transposeLabel,
            Act("+", "Transpose up", "One semitone up", () => TransposeBy(1))));
        groups.Children.Add(Group(scaleButton, hold, midi));

        Button more = Act("…", "More", "More choices for the keys", () => { });
        more.Click += (_, _) => MoreMenu(more).IsOpen = true;
        Button off = Act("All notes off", "All notes off", "End everything that sounds (panic)", Panic);
        right = Group(more, off);
        right.Margin = new Thickness(8, 0, 0, 4);
        right.VerticalAlignment = VerticalAlignment.Top;
        DockPanel row = new();
        DockPanel.SetDock(right, Dock.Right);
        row.Children.Add(right);
        row.Children.Add(groups);
        (says.TextWrapping, says.TextTrimming, says.Visibility) = (TextWrapping.Wrap, TextTrimming.None, Visibility.Collapsed);
        AutomationProperties.SetName(says, "About the sound");
        StackPanel both = new();
        both.Children.Add(row);
        both.Children.Add(says);
        return both;
    }

    /// <summary>Gets the sound sets in the menu of the instrument, or null when the Studio has none.</summary>
    internal SoundSetPanel? Sets => sets;

    /// <summary>Makes the menu of the instrument ready to be shown.</summary>
    internal void BeginInstruments()
    {
        asked = null;   // a module can be saved again without a change of the song
        sets?.Begin();
        ShowTarget();
    }

    private StackPanel InstrumentChoices()
    {
        StackPanel choices = new() { MinWidth = 280 };
        instruments.Margin = new Thickness(0, 0, 0, 8);
        choices.Children.Add(instruments);
        if (host.Sets is { } setHost)
        {
            sets = new SoundSetPanel(setHost, () =>
            {
                instrument.Shut();
                instrument.Focus();
                ShowTarget();
            });
            sets.Margin = new Thickness(0, 0, 0, 8);
            choices.Children.Add(sets);
        }

        if (effects is not null) choices.Children.Add(new FieldRow("While playing", effects, "What the keys go through after their instrument. The song and an export always have every effect."));
        if (pluginRow is not null) choices.Children.Add(pluginRow);
        TextBlock letters = NeonParts.Label("The letters of the computer keyboard play while this panel has the focus.", "Muted", 11);
        (letters.TextWrapping, letters.TextTrimming, letters.MaxWidth, letters.HorizontalAlignment) = (TextWrapping.Wrap, TextTrimming.None, 420, HorizontalAlignment.Left);
        choices.Children.Add(letters);
        return choices;
    }

    private void ShowInstruments(SongDocument? doc)
    {
        IReadOnlyList<BlockNode> blocks = LiveSounds.InstrumentsOf(doc?.Parsed);
        if (!ReferenceEquals(askedIn, doc)) (askedIn, cannot) = (doc, []);
        if (!ReferenceEquals(asked, doc?.Parsed))
        {
            asked = doc?.Parsed;
            if (doc is not null && asked is not null) _ = AskWhyNotAsync(asked, blocks, doc.Session.ProjectRoot);
        }

        instruments.Show(
            [.. blocks.Select(b => new KeysInstrument(b.Name, b.Type, cannot.GetValueOrDefault(b.Name)))],
            LiveSounds.PlayerOf(doc?.Parsed, doc?.ChosenBlock)?.Name,
            GmPrograms.NameOf(ownProgram),
            host.Sets?.State.IsOn != true);
    }

    // the rows are there at once; one turns grey when the answer comes. The answer goes to the window's thread by itself, whatever thread waited for it
    private async Task AskWhyNotAsync(AmpleDocument song, IReadOnlyList<BlockNode> blocks, string root)
    {
        Dictionary<string, string> found = await Task.Run(() =>
        {
            Dictionary<string, string> reasons = new(StringComparer.Ordinal);
            foreach (BlockNode block in blocks)
            {
                try
                {
                    if (host.WhyNot(block, root) is { } why) reasons[block.Name] = why;
                }
#pragma warning disable CA1031 // one block that cannot be asked about must not take the answers of the others with it
                catch (Exception)
#pragma warning restore CA1031
                {
                    // not known: the block can be chosen, and what goes wrong is said then
                }
            }

            return reasons;
        }).ConfigureAwait(false);
        await Dispatcher.BeginInvoke(() =>
        {
            if (!ReferenceEquals(asked, song)) return;   // another song, or this one was changed: that one is asked too
            cannot = found;
            ShowTarget();
        });
    }

    // the block is chosen on the board, as a click there does: what the keys play, Properties and the encoders all follow that one choice
    private void ChooseInstrument(string? block)
    {
        SongDocument? doc = host.Song();
        if (block is not null && LiveSounds.InstrumentsOf(doc?.Parsed).All(b => b.Name != block))
        {
            ShowTarget();   // it went meanwhile
            return;
        }

        instrument.Shut();
        instrument.Focus();
        host.Sets?.State.Close();   // one answer to what the keys play: a block of the song ends the set (plan rule 1)
        doc?.SelectBlock(block);
        ShowTarget();
        if (block is null) PickSound(instrument);
    }

    private StackPanel ScaleChoices()
    {
        ComboBox name = new() { MinWidth = 140 }, roots = new() { MinWidth = 60 };
        name.Items.Add("Off");
        foreach ((string scaleWord, _) in VirtualKeys.Scales) name.Items.Add(scaleWord);
        foreach (string note in VirtualKeys.Roots) roots.Items.Add(note);
        (name.SelectedIndex, roots.SelectedIndex) = (0, 0);
        void Use(object sender, SelectionChangedEventArgs e) =>
            UseScale(name.SelectedIndex <= 0 ? "off" : VirtualKeys.Scales[name.SelectedIndex - 1].Name, roots.SelectedIndex);
        name.SelectionChanged += Use;
        roots.SelectionChanged += Use;
        lockBox.SetResourceReference(ForegroundProperty, "Text");
        AutomationProperties.SetName(lockBox, "Lock keys to the scale");
        StackPanel choices = new();
        choices.Children.Add(new FieldRow("Scale", name));
        choices.Children.Add(new FieldRow("Root", roots));
        choices.Children.Add(new FieldRow("Keys", lockBox));
        return choices;
    }

    private ContextMenu MoreMenu(UIElement anchor)
    {
        ContextMenu menu = new() { PlacementTarget = anchor, Placement = PlacementMode.Bottom };
        void Add(string text, bool? on, Action act)
        {
            MenuItem item = new() { Header = text, IsCheckable = on is not null, IsChecked = on == true };
            item.Click += (_, _) => act();
            menu.Items.Add(item);
        }

        Add("Velocity from where a key is hit", !fixedVelocity, () => fixedVelocity = false);
        Add("Fixed velocity 100", fixedVelocity, () => fixedVelocity = true);
        menu.Items.Add(new Separator());
        Add("More keys", null, () => Zoom(true));
        Add("Fewer keys", null, () => Zoom(false));
        if (host.Open is not { } open) return menu;
        menu.Items.Add(new Separator());
        Add("MIDI Devices", null, () => open("midi-devices"));
        Add("MIDI Mappings", null, () => open("midi-mappings"));
        Add("Sound packs", null, () => open("sound-packs"));
        return menu;
    }

    private void WireKeys()
    {
        keys.Pressed += (pitch, fraction) => NoteOn(pitch, VirtualKeys.VelocityAt(fraction, fixedVelocity));
        keys.Released += NoteOff;
        keys.PreviewMouseWheel += (_, e) =>
        {
            if (Keyboard.Modifiers != ModifierKeys.Control) return;
            e.Handled = true;
            Zoom(e.Delta < 0);
        };
        keys.SizeChanged += (_, _) =>
        {
            if (custom) return;
            (int a, int b) = VirtualKeys.WithOctaves(keys.First, VirtualKeys.OctavesFor(keys.ActualWidth));
            if (a != keys.First || b != keys.Last) SetRange(a, b, false);
        };
        overview.RangeRequested += (a, b) => SetRange(a, b, custom);
        overview.ZoomRequested += (a, b) => SetRange(a, b, true);
        wheel.Bent += Bent;
        wheel.ToolTip = "Pitch wheel: drag up or down, it springs back. Right click: how far it bends";
        wheel.ContextMenu = new ContextMenu();
        wheel.ContextMenu.Opened += (_, _) => FillWheelMenu(wheel.ContextMenu);
        FillWheelMenu(wheel.ContextMenu);
        IsKeyboardFocusWithinChanged += (_, e) =>
        {
            if (e.NewValue is false) ReleaseAll();   // a key held while the focus goes elsewhere must not hang
        };
    }

    private void FillWheelMenu(ContextMenu menu)
    {
        menu.Items.Clear();
        foreach (int semitones in new[] { 1, 2, 7, 12, 24 })
        {
            MenuItem item = new() { Header = $"±{semitones} semitone{(semitones == 1 ? string.Empty : "s")}", IsCheckable = true, IsChecked = WheelRange == semitones };
            item.Click += (_, _) => WheelRange = semitones;
            menu.Items.Add(item);
        }
    }

    private void Bent(double value)
    {
        Bend = value;
        int wheelAt = 8192 + (int)Math.Round(value * (value > 0 ? 8191 : 8192));
        if (Send(Message(LivePorts.Screen, LiveMidiKind.Bend, 0, wheelAt))) return;
        LiveBends.Set(1, value * WheelRange);   // the screen's wheel is channel 1: the live notes of Fuse and the Delay Llama bend
    }

    // to the router, which plays it and tells the recorder; without one only the recorder hears it, and the panel plays it
    private bool Send(LiveMidiMessage message)
    {
        if (host.Router is { } route)
        {
            route(message);
            return true;
        }

        takes.Hear(new RoutedMidi(message, LiveTarget.Melody, host.Song()?.ChosenBlock));
        return false;
    }

    // a note without a router: 0 lets go
    private void Sound(int pitch, int noteVelocity)
    {
        bool live = FuseChainHost.Shared is { Plan: not null } chain && chain.PlayNote(pitch, noteVelocity);
        RealtimeInstruments.Play(pitch, noteVelocity);   // an open Delay Llama, as MIDI in does
        if (!live && noteVelocity > 0) _ = host.OwnSound is { } own ? own(pitch, noteVelocity) : OwnSoundAsync(pitch, noteVelocity);
    }

    private void Silence(int sound, string port)
    {
        if (!Send(Message(port, LiveMidiKind.NoteOff, sound, 0))) Sound(sound, 0);
    }

    private void LetGoOfHeld()
    {
        foreach ((int sound, string port) in holding.ToList()) Silence(sound, port);
        holding.Clear();
    }

    private void Panic()
    {
        hold.IsChecked = false;
        listen.Stop();
        ReleaseAll();
        LetGoOfHeld();
        host.AllNotesOff?.Invoke();
    }

    private void ReleaseAll()
    {
        keys.ReleaseHeld();
        down.Clear();
        foreach (int pitch in sounding.Keys.ToList()) NoteOff(pitch);
    }

    // what the keys play, how, and whether that is what was chosen
    private (string What, string Source, bool Live) Playing(SongDocument? doc)
    {
        if (host.Sets?.State is { IsOn: true, Label: { } setLabel } && host.LiveSound?.Invoke() is { } fromSet)
        {
            return (setLabel, fromSet.Instead.Length > 0 ? fromSet.Instead : "plays live", fromSet.Instead.Length == 0);   // "harm - SongName"
        }

        if (host.LiveSound?.Invoke() is { Sound.Length: > 0 } sounds) return (sounds.Sound, sounds.Instead.Length > 0 ? sounds.Instead : "plays live", sounds.Instead.Length == 0);
        if (host.LiveSound?.Invoke() is { Instead.Length: > 0 } silent) return (doc?.ChosenBlock ?? "No sound", silent.Instead, false);
        if (FuseChainHost.Shared is { Plan: not null }) return (doc?.ChosenBlock ?? "Fuse", "plays live in Fuse", true);
        GmVoice voice = OwnVoice(doc);
        string name = voice.Drum ? "drum kit" : GmPrograms.NameOf(voice.Program);
        return (name, voice.File == GmVoice.DefaultFile ? "General MIDI" : System.IO.Path.GetFileName(voice.File), true);
    }

    // the sound without a router: the General MIDI voice of the chosen block, else the own instrument (as the piano roll previews its keys)
    private GmVoice OwnVoice(SongDocument? doc) =>
        GmVoice.For(doc?.Parsed, doc?.ChosenBlock) ?? new GmVoice(GmVoice.DefaultFile, 0, ownProgram, false);

    private async Task OwnSoundAsync(int pitch, int noteVelocity)
    {
        long mine = ++previewTicket;
        SongDocument? doc = host.Song();
        if (doc is null)
        {
            NotePreview.Shared.Play(pitch, noteVelocity);
            return;
        }

        GmVoice voice = OwnVoice(doc);
        GmNoteSounds sounds = doc.NoteSounds;
        if (sounds.Known(voice, pitch) is { } ready)
        {
            NotePreview.Shared.PlaySound(ready, pitch, noteVelocity);
            return;
        }

        Task<byte[]?> render = sounds.RenderAsync(voice, pitch);
        if (await Task.WhenAny(render, Task.Delay(400)) != render)
        {
            if (mine == previewTicket) NotePreview.Shared.Play(pitch, noteVelocity);   // the soundfont is still loading: the tone now, the real sound next time
            return;
        }

        byte[]? wav = await render;
        if (mine != previewTicket) return;
        if (wav is null) NotePreview.Shared.Play(pitch, noteVelocity);
        else NotePreview.Shared.PlaySound(wav, pitch, noteVelocity);
    }

    private void PickSound(UIElement anchor)
    {
        soundRows.Clear();
        ContextMenu menu = new() { PlacementTarget = anchor, Placement = PlacementMode.Bottom };
        for (int family = 0; family < GmPrograms.Families.Count; family++)
        {
            MenuItem group = new() { Header = GmPrograms.Families[family] };
            for (int program = family * 8; program < (family * 8) + 8 && program < GmPrograms.Names.Count; program++)
            {
                int chosen = program;
                MenuItem item = new() { Header = GmPrograms.Names[program], IsCheckable = true, IsChecked = program == ownProgram };
                item.Click += (_, _) => ChooseProgram(chosen);
                group.Items.Add(item);
                soundRows.Add(item);
            }

            menu.Items.Add(group);
        }

        menu.Closed += (_, _) => soundRows.Clear();
        ThingMenu.Open(menu, "plain");
    }

    // the open list of sounds follows a button of a device: the family opens and the sound is marked
    private void MarkSound()
    {
        if (ownProgram >= soundRows.Count) return;
        for (int i = 0; i < soundRows.Count; i++) soundRows[i].IsChecked = i == ownProgram;
        MenuItem now = soundRows[ownProgram];
        if (now.Parent is not MenuItem group) return;
        foreach (MenuItem other in soundRows.Select(r => r.Parent).OfType<MenuItem>().Distinct().Where(g => g != group)) other.IsSubmenuOpen = false;
        group.BringIntoView();
        group.IsSubmenuOpen = true;
        now.BringIntoView();
    }

    private void ChooseProgram(int program)
    {
        ownProgram = Math.Clamp(program, 0, 127);
        host.OwnProgramChanged?.Invoke(ownProgram);
        ShowTarget();
    }

    private void FillNotHeard()
    {
        notHeard.Children.Clear();
        foreach (string about in host.EffectsReport?.Invoke().Lines ?? [])
        {
            TextBlock line = NeonParts.Label(about, "Text", 12);
            (line.TextWrapping, line.TextTrimming, line.MaxWidth) = (TextWrapping.Wrap, TextTrimming.None, 420);
            notHeard.Children.Add(line);
        }
    }
}
