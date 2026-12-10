using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity;

/// <summary>
/// The on-screen keyboard (todo K1, "Klavier"; the twin of the web's keyboard dock, <c>web/app/keys-dock.js</c>): a resizable floating panel with "Playing: what ·
/// which sound", Sound (the own instrument), record (●), MIDI in, minimise, maximise and close; the octave buttons with the range, zoom, the velocity mode, a pitch
/// wheel, the keys with a name at each C, and the bar of the whole range. It plays the live instruments of the Fuse chain (and an open Delay Llama) when Fuse plays;
/// otherwise the General MIDI sound of the chosen block, or the own instrument. Recording writes the notes into the chosen clip as one change. The computer keyboard
/// plays only while this panel has the focus.
/// </summary>
public sealed class KeyboardWindow : Window
{
    private readonly Func<SongDocument?> song;
    private readonly KeysSurface keys = new();
    private readonly KeysOverview overview = new() { Margin = new Thickness(28, 4, 0, 0) };
    private readonly BendWheel wheel = new();
    private readonly TextBlock playing = NeonParts.Label("Playing: -", "Text", 12);
    private readonly TextBlock range = NeonParts.Label(string.Empty, "Text", 11.5);
    private readonly TextBlock note = NeonParts.Label(string.Empty, "Muted", 11);
    private readonly ComboBox velocity = new() { Margin = new Thickness(6, 0, 0, 0), MinWidth = 110 };
    private readonly ToggleButton record = new() { Content = "●", Padding = new Thickness(7, 1, 7, 1), Margin = new Thickness(0, 0, 4, 0) };
    private readonly ToggleButton midi = new() { Content = "MIDI in", Padding = new Thickness(7, 1, 7, 1), Margin = new Thickness(0, 0, 4, 0) };
    private readonly Grid body = new();
    private readonly HashSet<Key> down = [];
    private readonly List<(double Seconds, int Pitch, int Velocity)> take = [];
    private readonly Stopwatch clock = new();
    private readonly DispatcherTimer refresh = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private int ownProgram;
    private bool custom;
    private double normalHeight;
    private long previewTicket;
    private readonly WrapPanel extras = new() { Margin = new Thickness(8, 0, 8, 6), Visibility = Visibility.Collapsed };
    private readonly DockPanel reviewRow = new() { Margin = new Thickness(8, 0, 8, 6), Visibility = Visibility.Collapsed };
    private readonly TakeStrip review = new();
    private readonly TextBlock transposeLabel = NeonParts.Label("0 st", "Text", 11.5);
    private readonly ToggleButton hold = new() { Content = "Hold", Padding = new Thickness(7, 1, 7, 1), Margin = new Thickness(0, 0, 8, 0) };
    private readonly ToggleButton lockButton = new() { Content = "Lock", Padding = new Thickness(7, 1, 7, 1), Margin = new Thickness(0, 0, 8, 0) };
    private readonly Dictionary<int, int> sounding = [];   // a pressed key and the pitch it sounds (transposed, on the scale)
    private readonly HashSet<int> holding = [];   // pitches Hold keeps sounding after their key was let go
    private IReadOnlyList<ToolNote> reviewed = [];
    private bool[]? scale;
    private int root;
    private int transpose;
    private double grid = 0.25;
    private bool big;

    /// <summary>Initializes a new instance of the <see cref="KeyboardWindow"/> class.</summary>
    /// <param name="song">Gives the song that is shown (the block chosen on its board is what the keys play), or null.</param>
    public KeyboardWindow(Func<SongDocument?> song)
    {
        this.song = song ?? throw new ArgumentNullException(nameof(song));
        Title = "Keyboard";
        Width = 660;
        Height = 260;
        MinWidth = 420;
        MinHeight = 90;
        ShowInTaskbar = false;
        WindowStyle = WindowStyle.ToolWindow;
        ResizeMode = ResizeMode.CanResizeWithGrip;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        AutomationProperties.SetName(this, "Keyboard");

        DockPanel head = new() { Margin = new Thickness(8, 6, 8, 4) };
        StackPanel buttons = new() { Orientation = Orientation.Horizontal };
        Button sound = NeonParts.Small("♪ Sound", "Sound", "The own sound of the keyboard: a General MIDI instrument (piano by default)");
        sound.Click += (_, _) => PickSound(sound);
        AutomationProperties.SetName(record, "Record");
        record.ToolTip = "Record what you play; ● again writes it into the chosen clip (one change, Undo takes it back)";
        record.Click += (_, _) => Record(record.IsChecked == true);
        AutomationProperties.SetName(midi, "MIDI in");
        midi.ToolTip = "Play with a MIDI keyboard (the MIDI in of the toolbar)";
        midi.Click += (_, _) => midi.IsChecked = MidiIn?.Invoke(midi.IsChecked == true) ?? false;
        Button minimise = NeonParts.Small("–", "Minimise the keyboard", "Only the head of the keyboard");
        minimise.Click += (_, _) => Minimise(body.Visibility == Visibility.Visible);
        Button maximise = NeonParts.Small("⤢", "Maximise the keyboard", "A bigger keyboard with more octaves");
        maximise.Click += (_, _) => Big(!big);
        Button close = NeonParts.Small("×", "Close the keyboard", "Close the keyboard");
        close.Click += (_, _) => Close();
        foreach (UIElement b in new UIElement[] { sound, record, midi, minimise, maximise, close }) buttons.Children.Add(b);
        DockPanel.SetDock(buttons, Dock.Right);
        head.Children.Add(buttons);
        AutomationProperties.SetName(playing, "Playing");
        head.Children.Add(playing);

        StackPanel bar = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 8, 6) };
        Button lower = NeonParts.Small("◀", "Keyboard octave down", "Octave down");
        lower.Click += (_, _) => Octave(-1);
        Button higher = NeonParts.Small("▶", "Keyboard octave up", "Octave up");
        higher.Click += (_, _) => Octave(1);
        Button fewer = NeonParts.Small("-", "Fewer keys", "Fewer keys: bigger keys");
        fewer.Click += (_, _) => Zoom(false);
        Button more = NeonParts.Small("+", "More keys", "More keys: smaller keys");
        more.Click += (_, _) => Zoom(true);
        range.Margin = new Thickness(2, 0, 6, 0);
        AutomationProperties.SetName(range, "Keyboard range");
        velocity.Items.Add("Touch height");
        velocity.Items.Add("Fixed 100");
        velocity.SelectedIndex = 0;
        velocity.ToolTip = "Velocity: Touch height takes it from where the key is hit (low is loud)";
        AutomationProperties.SetName(velocity, "Keyboard velocity");
        foreach (UIElement b in new UIElement[] { lower, range, higher, fewer, more, velocity }) bar.Children.Add(b);
        note.Margin = new Thickness(10, 0, 0, 0);
        bar.Children.Add(note);
        BuildExtras();
        BuildReview();

        body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.Margin = new Thickness(8, 0, 8, 10);
        DockPanel row = new();
        DockPanel.SetDock(wheel, Dock.Left);
        row.Children.Add(wheel);
        row.Children.Add(keys);
        body.Children.Add(row);
        Grid.SetRow(overview, 1);
        body.Children.Add(overview);

        DockPanel root = new();
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(bar, Dock.Top);
        root.Children.Add(head);
        root.Children.Add(bar);
        DockPanel.SetDock(extras, Dock.Top);
        DockPanel.SetDock(reviewRow, Dock.Top);
        root.Children.Add(extras);
        root.Children.Add(reviewRow);
        root.Children.Add(body);
        Content = root;

        keys.Pressed += (pitch, fraction) => NoteOn(pitch, VirtualKeys.VelocityAt(fraction, velocity.SelectedIndex == 1));
        keys.Released += NoteOff;
        overview.RangeRequested += (a, b) => SetRange(a, b, custom);
        wheel.Bent += value =>
        {
            Bend = value;
            LiveBends.Set(1, value * WheelRange);   // the screen's wheel is channel 1: the live notes of Fuse and the Delay Llama bend
        };
        (int first, int last) = VirtualKeys.RangeFor(3, 2);
        SetRange(first, last, false);
        keys.SizeChanged += (_, _) =>
        {
            if (custom) return;
            (int a, int b) = VirtualKeys.WithOctaves(keys.First, VirtualKeys.OctavesFor(keys.ActualWidth));
            if (a != keys.First || b != keys.Last) SetRange(a, b, false);
        };
        refresh.Tick += (_, _) => ShowTarget();
        Loaded += (_, _) =>
        {
            ShowTarget();
            refresh.Start();
        };
        Deactivated += (_, _) => ReleaseAll();   // a key held while the focus goes elsewhere must not hang
        Closed += (_, _) =>
        {
            refresh.Stop();
            ReleaseAll();
            LetGoOfHeld();
            if (Bend != 0) LiveBends.Set(1, 0);
            if (record.IsChecked == true) Record(false);
        };
    }

    /// <summary>Gets or sets what MIDI in does: switches the MIDI input of the Studio on or off and tells whether it is on.</summary>
    public Func<bool, bool>? MidiIn { get; set; }

    /// <summary>Gets the value of the pitch wheel, -1 to 1 (the live instruments do not bend yet: plan/agent-findings/os-2026-11-27.md).</summary>
    public double Bend { get; private set; }

    /// <summary>Gets or sets what plays a key when Fuse does not (a test gives a silent one); null for the General MIDI sound.</summary>
    public Func<int, int, Task>? OwnSound { get; set; }

    /// <summary>Gets or sets what the MIDI channel choice does: listen to one channel (1 to 16) of the MIDI input, or all (0).</summary>
    public Action<int>? MidiChannel { get; set; }

    /// <summary>Gets the semitones the wheel bends at its ends (2 or 12, the Wheel choice).</summary>
    public double WheelRange { get; private set; } = 2;

    /// <summary>Gets a value indicating whether the bigger keyboard with the extras is shown.</summary>
    public bool IsBig => big;

    /// <summary>Gets the transpose in semitones.</summary>
    public int Transpose => transpose;

    /// <summary>Gets the first pitch shown.</summary>
    public int First => keys.First;

    /// <summary>Gets the last pitch shown.</summary>
    public int Last => keys.Last;

    /// <summary>Gets the range label ("C3 – C5").</summary>
    public string RangeText => range.Text;

    /// <summary>Gets the line that says what plays.</summary>
    public string PlayingText => playing.Text;

    /// <summary>Gets a value indicating whether a key is sounding.</summary>
    /// <param name="pitch">The pitch.</param>
    /// <returns>True when lit.</returns>
    public bool IsSounding(int pitch) => keys.IsLit(pitch);

    /// <summary>Plays a key, as a press on the keys does.</summary>
    /// <param name="pitch">The pitch.</param>
    /// <param name="noteVelocity">The velocity.</param>
    public void NoteOn(int pitch, int noteVelocity)
    {
        if (pitch is < 0 or > 127) return;
        int sound = SoundOf(pitch);
        if (sounding.Remove(pitch, out int before)) Silence(before);   // the same key again
        sounding[pitch] = sound;
        if (holding.Remove(sound)) Silence(sound);   // a held note struck again starts anew
        keys.Light(pitch, true);
        if (record.IsChecked == true)
        {
            if (!clock.IsRunning) clock.Restart();   // the take starts with its first note
            take.Add((clock.Elapsed.TotalSeconds, sound, noteVelocity));
        }

        bool live = FuseChainHost.Shared is { Plan: not null } host && host.PlayNote(sound, noteVelocity);
        RealtimeInstruments.Play(sound, noteVelocity);   // an open Delay Llama, as MIDI in does
        if (!live) _ = OwnSound is { } own ? own(sound, noteVelocity) : OwnSoundAsync(sound, noteVelocity);
    }

    /// <summary>Lets go of a key (with Hold on, its note keeps sounding until Hold is let go).</summary>
    /// <param name="pitch">The pitch.</param>
    public void NoteOff(int pitch)
    {
        keys.Light(pitch, false);
        if (!sounding.Remove(pitch, out int sound)) return;
        if (hold.IsChecked == true)
        {
            holding.Add(sound);
            return;
        }

        Silence(sound);
    }

    /// <summary>The pitch a key sounds: transposed, and on the scale when the scale lock is on.</summary>
    /// <param name="pitch">The key.</param>
    /// <returns>The pitch, 0 to 127.</returns>
    public int SoundOf(int pitch) => Math.Clamp(VirtualKeys.SnapToScale(pitch + transpose, lockButton.IsChecked == true ? scale : null), 0, 127);

    /// <summary>Lights a key that a MIDI keyboard plays (it sounds through MIDI in already).</summary>
    /// <param name="pitch">The pitch.</param>
    /// <param name="on">Whether it is down.</param>
    public void MidiLight(int pitch, bool on)
    {
        if (pitch is >= 0 and <= 127) keys.Light(pitch, on);
    }

    /// <summary>Shows where a MIDI keyboard's wheel is.</summary>
    /// <param name="semitones">The bend in semitones.</param>
    public void ShowMidiWheel(double semitones) => wheel.Show(semitones / Math.Max(1, WheelRange));

    /// <summary>The bigger keyboard with the extras (scale lock, hold, transpose, channel, wheel range, quantize), or the plain one.</summary>
    /// <param name="on">True for the bigger one.</param>
    public void Big(bool on)
    {
        if (on == big) return;
        big = on;
        extras.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (SizeToContent == SizeToContent.Manual && body.Visibility == Visibility.Visible) Height = Math.Max(MinHeight, Height + (on ? 110 : -110));
    }

    /// <summary>Moves the transpose by semitones (-24 to 24).</summary>
    /// <param name="by">The semitones.</param>
    public void TransposeBy(int by)
    {
        transpose = Math.Clamp(transpose + by, -24, 24);
        transposeLabel.Text = (transpose > 0 ? "+" : string.Empty) + transpose.ToString(System.Globalization.CultureInfo.InvariantCulture) + " st";
    }

    private void Silence(int sound)
    {
        if (record.IsChecked == true && clock.IsRunning) take.Add((clock.Elapsed.TotalSeconds, sound, 0));
        FuseChainHost.Shared?.PlayNote(sound, 0);
        RealtimeInstruments.Play(sound, 0);
    }

    private void LetGoOfHeld()
    {
        foreach (int sound in holding.ToList()) Silence(sound);
        holding.Clear();
    }

    private static StackPanel Choice(string label, string tip, IEnumerable<string> items, int selected, Action<int> chosen)
    {
        ComboBox box = new() { MinWidth = 70, Margin = new Thickness(4, 0, 10, 0), ToolTip = tip };
        foreach (string item in items) box.Items.Add(item);
        box.SelectedIndex = Math.Clamp(selected, 0, Math.Max(0, box.Items.Count - 1));
        AutomationProperties.SetName(box, label);
        box.SelectionChanged += (_, _) => chosen(box.SelectedIndex);
        StackPanel row = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
        row.Children.Add(NeonParts.Label(label, "Muted", 11));
        row.Children.Add(box);
        return row;
    }

    // the extras of the bigger keyboard (the web's maximised dock)
    private void BuildExtras()
    {
        AutomationProperties.SetName(hold, "Hold");
        hold.ToolTip = "Keep the notes sounding after you let go of the keys";
        hold.Click += (_, _) =>
        {
            if (hold.IsChecked != true) LetGoOfHeld();
        };
        extras.Children.Add(hold);
        Button down = NeonParts.Small("-", "Transpose down", "Transpose down a semitone");
        down.Click += (_, _) => TransposeBy(-1);
        Button up = NeonParts.Small("+", "Transpose up", "Transpose up a semitone");
        up.Click += (_, _) => TransposeBy(1);
        AutomationProperties.SetName(transposeLabel, "Transpose");
        transposeLabel.Margin = new Thickness(2, 0, 6, 0);
        StackPanel transposer = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 10, 0) };
        transposer.Children.Add(down);
        transposer.Children.Add(transposeLabel);
        transposer.Children.Add(up);
        extras.Children.Add(transposer);
        string current = "off";
        void ApplyScale()
        {
            scale = VirtualKeys.ScaleSet(root, current);
            keys.SetScale(scale, root);
        }

        extras.Children.Add(Choice("Scale", "Mark the notes of a scale on the keys", ["Off", .. VirtualKeys.Scales.Select(s => s.Name)], 0, i =>
        {
            current = i <= 0 ? "off" : VirtualKeys.Scales[i - 1].Name;
            ApplyScale();
        }));
        extras.Children.Add(Choice("Root", "The root of the scale", VirtualKeys.Roots, 0, i =>
        {
            root = Math.Max(0, i);
            ApplyScale();
        }));
        AutomationProperties.SetName(lockButton, "Scale lock");
        lockButton.ToolTip = "Scale lock: a key outside the scale plays the nearest note of the scale";
        extras.Children.Add(lockButton);
        IEnumerable<string> channels = ["All", .. Enumerable.Range(1, 16).Select(c => c.ToString(System.Globalization.CultureInfo.InvariantCulture))];
        extras.Children.Add(Choice("MIDI channel", "Listen to one channel of the MIDI input, or all", channels, 0, i => MidiChannel?.Invoke(Math.Max(0, i))));
        extras.Children.Add(Choice("Wheel", "How far the pitch wheel bends, in semitones", ["±2", "±12"], 0, i => WheelRange = i == 1 ? 12 : 2));
        extras.Children.Add(Choice(
            "Quantize", "The grid a take is put on when it is kept", VirtualKeys.Grids.Select(g => g.Name), 2, i => grid = VirtualKeys.Grids[Math.Clamp(i, 0, VirtualKeys.Grids.Count - 1)].Beats));
    }

    // the review of a take: choose the bars to keep (the web's take review strip)
    private void BuildReview()
    {
        Button keep = NeonParts.Small("Keep", "Keep the take", "Write the chosen bars into the chosen clip (one change, Undo takes it back)");
        keep.Click += (_, _) => KeepReviewed();
        Button discard = NeonParts.Small("Discard", "Discard the take", "Forget this take");
        discard.Click += (_, _) =>
        {
            reviewed = [];
            reviewRow.Visibility = Visibility.Collapsed;
            note.Text = "The take was discarded.";
        };
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 0, 0, 0) };
        buttons.Children.Add(keep);
        buttons.Children.Add(discard);
        DockPanel.SetDock(buttons, Dock.Right);
        reviewRow.Children.Add(buttons);
        reviewRow.Children.Add(review);
    }

    /// <summary>Keeps the chosen bars of the reviewed take in the chosen clip.</summary>
    /// <returns>The clip, or empty when nothing was kept.</returns>
    public string KeepReviewed()
    {
        reviewRow.Visibility = Visibility.Collapsed;
        if (reviewed.Count == 0 || song() is not { } doc) return string.Empty;
        (IReadOnlyList<ToolNote> chosen, _) = VirtualKeys.SelectBars(reviewed, review.From, review.To, doc.Parsed?.Project?.BeatsPerBar ?? 4);
        reviewed = [];
        if (chosen.Count == 0)
        {
            note.Text = "Nothing was played in those bars.";
            return string.Empty;
        }

        string clip = doc.WritePlayedNotes(chosen);
        note.Text = $"{chosen.Count} notes went into {clip}.";
        return clip;
    }

    /// <summary>Shows other keys.</summary>
    /// <param name="first">The first pitch.</param>
    /// <param name="last">The last pitch.</param>
    /// <param name="byHand">Whether they were chosen by hand (the size of the panel then does not change them).</param>
    public void SetRange(int first, int last, bool byHand)
    {
        (int a, int b) = VirtualKeys.SnapRange(first, last);
        foreach (int pitch in Enumerable.Range(keys.First, Math.Max(0, keys.Last - keys.First + 1)).Where(keys.IsLit).ToList()) NoteOff(pitch);
        custom = byHand;
        keys.SetRange(a, b);
        overview.Show(a, b);
        range.Text = VirtualKeys.PitchName(a) + " – " + VirtualKeys.PitchName(b);
    }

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
        // the computer keyboard plays only here, while this panel has the focus, and never in the velocity list or with a modifier (shortcuts stay shortcuts)
        if (e.Handled || Keyboard.Modifiers != ModifierKeys.None || velocity.IsKeyboardFocusWithin || ComputerPitch(e.Key) is not { } pitch) return;
        e.Handled = true;
        if (!down.Add(e.Key)) return;   // the key repeats while it is held
        NoteOn(pitch, 100);
    }

    /// <inheritdoc/>
    protected override void OnPreviewKeyUp(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPreviewKeyUp(e);
        if (!down.Remove(e.Key) || ComputerPitch(e.Key) is not { } pitch) return;
        e.Handled = true;
        NoteOff(pitch);
    }

    private int? ComputerPitch(Key key) => key is >= Key.A and <= Key.Z ? VirtualKeys.ComputerKeyPitch((char)('A' + (key - Key.A)), keys.First) : null;

    private void ReleaseAll()
    {
        keys.ReleaseHeld();
        down.Clear();
        foreach (int pitch in Enumerable.Range(0, 128).Where(keys.IsLit).ToList()) NoteOff(pitch);
    }

    private void Minimise(bool small)
    {
        if (small)
        {
            normalHeight = ActualHeight;
            body.Visibility = Visibility.Collapsed;
            SizeToContent = SizeToContent.Height;
        }
        else
        {
            SizeToContent = SizeToContent.Manual;
            body.Visibility = Visibility.Visible;
            Height = Math.Max(MinHeight, normalHeight);
        }
    }

    private void Record(bool on)
    {
        if (on)
        {
            take.Clear();
            clock.Reset();
            note.Text = "Recording: the take starts with your first note.";
            return;
        }

        double end = clock.Elapsed.TotalSeconds;
        clock.Reset();
        record.IsChecked = false;
        if (song() is not { } doc)
        {
            note.Text = "Open a song to keep what you play.";
            return;
        }

        IReadOnlyList<ToolNote> notes = VirtualKeys.Quantize(VirtualKeys.TakeNotes(take, doc.Parsed?.Project?.Tempo ?? 120, end), grid);
        take.Clear();
        if (notes.Count == 0)
        {
            note.Text = "Nothing was played.";
            return;
        }

        reviewed = notes;
        review.Show(notes, doc.Parsed?.Project?.BeatsPerBar ?? 4);
        reviewRow.Visibility = Visibility.Visible;
        note.Text = "Drag over the bars to keep, then Keep.";
    }

    // the sound when Fuse is not playing: the General MIDI voice of the chosen block, else the own instrument (as the piano roll previews its keys)
    private GmVoice OwnVoice(SongDocument? doc) =>
        GmVoice.For(doc?.Parsed, doc?.ChosenBlock) ?? new GmVoice(GmVoice.DefaultFile, 0, ownProgram, false);

    private async Task OwnSoundAsync(int pitch, int noteVelocity)
    {
        long mine = ++previewTicket;
        SongDocument? doc = song();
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

    private void ShowTarget()
    {
        SongDocument? doc = song();
        bool live = FuseChainHost.Shared is { Plan: not null };
        string what, source;
        if (live)
        {
            what = doc?.ChosenBlock is { } block ? block + " (the Fuse chain)" : "the Fuse chain";
            source = "Fuse live";
        }
        else
        {
            GmVoice voice = OwnVoice(doc);
            what = voice.Drum ? "drum kit" : GmPrograms.NameOf(voice.Program);
            source = voice.File == GmVoice.DefaultFile ? "General MIDI pack" : System.IO.Path.GetFileName(voice.File);
        }

        string text = $"Playing: {what} · {source}";
        if (playing.Text != text) playing.Text = text;
    }

    private void PickSound(Button anchor)
    {
        ContextMenu menu = new() { PlacementTarget = anchor, Placement = PlacementMode.Bottom };
        MenuItem piano = new() { Header = "Piano (the default)" };
        piano.Click += (_, _) => ChooseProgram(0);
        menu.Items.Add(piano);
        menu.Items.Add(new Separator());
        for (int family = 0; family < GmPrograms.Families.Count; family++)
        {
            MenuItem group = new() { Header = GmPrograms.Families[family] };
            for (int program = family * 8; program < (family * 8) + 8 && program < GmPrograms.Names.Count; program++)
            {
                int chosen = program;
                MenuItem item = new() { Header = GmPrograms.Names[program], IsCheckable = true, IsChecked = program == ownProgram };
                item.Click += (_, _) => ChooseProgram(chosen);
                group.Items.Add(item);
            }

            menu.Items.Add(group);
        }

        menu.IsOpen = true;
    }

    private void ChooseProgram(int program)
    {
        ownProgram = Math.Clamp(program, 0, 127);
        note.Text = GmVoice.For(song()?.Parsed, song()?.ChosenBlock) is null
            ? "The own sound is " + GmPrograms.NameOf(ownProgram) + "."
            : "The chosen block has a General MIDI voice of its own; the own sound plays when nothing General MIDI is chosen.";
        ShowTarget();
    }
}
