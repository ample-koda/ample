using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The Delay Llama window of a <c>delay-llama</c> block (plan/native-studio-gaps.md S1, web studio/panels/delay-llama.js): a vowel pad (left to right a e i o u,
/// bottom to top a closed to an open mouth) with the modes View, Rec and Set, the knobs of the voice, and a strip with the block as built. Sing builds the block
/// (what was built before comes from the cache) and plays it from the place chosen on the strip. Set writes vowel and mouth as one change; Rec counts in, plays
/// the block and writes the pad moves as two curves as one change. The Play mode and the keys need a live voice (the live mode): they are not here yet.
/// </summary>
public sealed partial class LlamaWindow : Window
{
    private static readonly string[] Hints =
    [
        "View: the dot shows the vowel and the mouth of the block. It only looks; it changes nothing.",
        "Play: hold the pad to sing the note below with that vowel and mouth, live. Nothing is written. The keys under the pad sing too.",
        "Rec: press Record (it counts in three beats and the block plays), hold the pad and move: left to right is the vowel, up and down the mouth. When it stops your "
            + "moves are written into the block as curves (one change: Ctrl+Z or Undo recording brings the old values back). You hear the block as it was built; "
            + "Sing again to hear the new curves.",
        "Set: click or drag for a fixed vowel and mouth in the block (a curve is left alone).",
    ];

    private readonly SongDocument doc;
    private readonly PadView pad;
    private readonly StripView strip;
    private readonly Button sing;
    private readonly Button undoRecording;
    private readonly Controls.PathTextBlock status = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock hint = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), MaxWidth = 380 };
    private readonly ToggleButton[] modeButtons;
    private readonly ProgressBar buildBar = new() { Width = 70, Height = 6, Margin = new Thickness(8, 0, 0, 0), Visibility = Visibility.Collapsed };
    private readonly Dictionary<string, (Slider Slider, TextBlock Value, string Unit)> knobs = new(StringComparer.Ordinal);
    private readonly Playback.TakePlayer player = new("llama");
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(30) };
    private Stream? stream;
    private CancellationTokenSource? cancel;
    private readonly WaveformRead waveformRead = new();
    private DispatcherTimer? countIn;
    private bool recording;
    private DateTime recordStart;
    private double recordFrom;
    private readonly List<PadPoint> points = [];
    private (string? Vowel, string? Mouth)? before;
    private long version;

    /// <summary>Opens the window of a delay-llama block of a song.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="block">The block.</param>
    public LlamaWindow(SongDocument doc, string block)
    {
        this.doc = doc ?? throw new ArgumentNullException(nameof(doc));
        Block = block;
        Title = "Delay Llama - " + block;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.CanMinimize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Back");
        pad = new PadView(this) { Width = 380, Height = 220 };
        strip = new StripView(from => { if (player.Loaded && !recording) player.Position = TimeSpan.FromSeconds(from); }) { Height = 76, Margin = new Thickness(0, 12, 0, 0) };
        sing = new Button { Content = "▶ Sing", Padding = new Thickness(12, 3, 12, 3), MinWidth = 90 };
        System.Windows.Automation.AutomationProperties.SetName(sing, "Sing");
        sing.Click += (_, _) => SingClicked();
        undoRecording = new Button { Content = "↶ Undo recording", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(8, 0, 0, 0), Visibility = Visibility.Collapsed };
        undoRecording.ToolTip = "Bring back the vowel and mouth the block had before this recording";
        undoRecording.Click += (_, _) => UndoRecording();
        string[] labels = ["View", "Play", "● Rec", "Set"];
        string[] ids = Modes;
        modeButtons = [.. ids.Select((id, i) =>
        {
            ToggleButton b = new() { Content = labels[i], Tag = id, Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(0, 0, 4, 0), ToolTip = Hints[i] };
            System.Windows.Automation.AutomationProperties.SetName(b, "Pad mode " + id);
            b.Click += (_, _) => SetMode(id);
            return b;
        })];
        ComboBox note = new() { Margin = new Thickness(8, 0, 0, 0), MinWidth = 64 };
        for (int p = 45; p < 85; p++) note.Items.Add(new ComboBoxItem { Content = MelodyText.NameOf(p), Tag = p });
        note.SelectedIndex = playNote - 45;
        note.SelectionChanged += (_, _) => { if ((note.SelectedItem as ComboBoxItem)?.Tag is int p) playNote = p; };
        System.Windows.Automation.AutomationProperties.SetName(note, "Note to sing");
        note.ToolTip = "The note the Play mode sings";

        StackPanel bar = Row(sing, buildBar, undoRecording, status);
        StackPanel modes = Row([.. modeButtons, note]);
        modes.Margin = new Thickness(0, 10, 0, 6);
        TextBlock padLabel = new() { Text = "Vowel and mouth", Margin = new Thickness(0, 0, 0, 4), FontWeight = FontWeights.SemiBold };
        foreach (TextBlock t in new[] { status, hint, padLabel }) t.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        StackPanel left = new();
        left.Children.Add(bar);
        left.Children.Add(modes);
        left.Children.Add(padLabel);
        left.Children.Add(pad);
        left.Children.Add(Keys());
        left.Children.Add(hint);

        WrapPanel knobPanel = new() { Width = 300, Margin = new Thickness(18, 0, 0, 0) };
        foreach ((string name, string label, double min, double max, string unit, double fallback) in LlamaPad.Knobs) knobPanel.Children.Add(Knob(name, label, min, max, unit, fallback));

        StackPanel top = new() { Orientation = Orientation.Horizontal };
        if (!string.Equals(Value("character")?.Trim('"'), "off", StringComparison.Ordinal)) top.Children.Add(stage);   // S2: the llama on its stage (character off hides it)
        top.Children.Add(left);
        top.Children.Add(knobPanel);
        StackPanel body = new() { Margin = new Thickness(14) };
        body.Children.Add(top);
        body.Children.Add(strip);
        Content = body;
        System.Windows.Automation.AutomationProperties.SetName(this, "Delay Llama of " + block);
        timer.Tick += (_, _) => Tick();
        doc.Checked += Reload;
        Closed += (_, _) =>
        {
            doc.Checked -= Reload;
            if (live is { } voice)
            {
                voice.AllNotesOff();
                voice.End();
                Playback.StudioAudioOutput.Shared.Remove(voice);   // the live voice leaves the output with its window
                Playback.RealtimeInstruments.Unregister(voice);
                live = null;
            }
            waveformRead.Cancel();
            Stop();
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Z && Keyboard.Modifiers == ModifierKeys.Control) { doc.Undo(); e.Handled = true; }
            else if (e.Key == Key.Y && Keyboard.Modifiers == ModifierKeys.Control) { doc.Redo(); e.Handled = true; }
            else if (e.Key == Key.Escape) { Close(); e.Handled = true; }
        };
        SetMode("view");
        Reload([]);
    }

    /// <summary>Gets the block.</summary>
    public string Block { get; }

    /// <summary>Gets the mode of the pad: view, rec or set.</summary>
    public string Mode { get; private set; } = "view";

    /// <summary>Gets the vowel and the mouth the pad shows (0 to 1).</summary>
    public (double Vowel, double Mouth) Place { get; private set; } = (0.5, 0.6);

    /// <summary>Gets where Sing starts in the take of the block (seconds) and where it is now.</summary>
    public (double From, double At) StripPlace => (strip.From, strip.At);

    /// <summary>Gets the recorded points that are shown as a trail on the pad.</summary>
    internal IReadOnlyList<PadPoint> Trail => points;

    internal bool Recording => recording;

    private BlockNode? Node => doc.Parsed?.Blocks.FirstOrDefault(b => b.Name == Block);

    private string? Value(string name) => Node?.Parameters.FirstOrDefault(p => p.Name == name)?.Value;

    private double Tempo => doc.Parsed?.Project?.Tempo is { } t && t > 0 ? t : 120;

    // the beat (quarter note) of the song at a number of seconds, through its later tempos
    private double BeatAt(double seconds) => SongPlaces.QuartersAt(doc.Parsed?.Project, SongPlaces.BarsAt(doc.Parsed?.Project, seconds));

    private void Reload(IReadOnlyList<Diagnostic> problems)
    {
        if (!recording && !pad.Dragging) Place = (LlamaPad.VowelOf(Value("vowel")), LlamaPad.MouthOf(Value("mouth")));
        foreach ((string name, (Slider slider, TextBlock value, string unit)) in knobs)
        {
            if (slider.IsMouseCaptureWithin) continue;
            string? written = Value(name);
            double fallback = LlamaPad.Knobs.First(k => k.Name == name).Default;
            bool curve = LlamaPad.IsCurve(written);
            slider.IsEnabled = !curve;
            slider.Value = Math.Clamp(LlamaPad.KnobValue(written, fallback), slider.Minimum, slider.Maximum);
            value.Text = curve ? "curve" : LlamaPad.KnobText(slider.Value, unit);
        }

        if (Node is null) Say(Block + " is no longer in the song.");
        sung = LlamaSinger.Notes(doc.Parsed, Block);
        if (!player.Loaded) stage.State = new LlamaState(null, Place.Vowel, Place.Mouth);
        live?.Apply(LiveSettings());
        pad.InvalidateVisual();
    }

    // ---- the live voice (S3): the Play mode and the keys sing at once, nothing is built ----

    private static readonly string[] Modes = ["view", "play", "rec", "set"];
    private Playback.LlamaVoice? live;
    private int playNote = 57;
    private int? padNote;

    /// <summary>Gets whether the live voice is on the output (a note of the pad or the keys started it).</summary>
    internal bool LiveOn => live is not null;

    private Playback.LlamaSettings LiveSettings() =>
        Playback.LlamaSettings.From(Value, Node is { } node ? AmpleVersions.OfBlock(node, AmpleVersions.Of(doc.Parsed?.Project)) : AmpleVersions.Current)
            with
        { Vowel = Place.Vowel, Mouth = Place.Mouth };

    private Playback.LlamaVoice? Live()
    {
        if (live is not null) return live;
        (int rate, int channels) = Playback.StudioAudioOutput.Shared.ProbeFormat();
        Playback.LlamaVoice voice = new(rate, channels, LiveSettings());
        if (Playback.StudioAudioOutput.Shared.Add(voice)) Playback.RealtimeInstruments.Register(voice);   // W36: a MIDI keyboard plays it too
        else
        {
            Say("No sound device could be opened for the live voice.");
            return null;
        }

        live = voice;
        return live;
    }

    internal void LiveNoteOn(int pitch)
    {
        if (Live() is not { } voice) return;
        voice.Apply(LiveSettings());
        voice.NoteOn(pitch, 100, 0);
        stage.State = new LlamaState(pitch, Place.Vowel, Place.Mouth, 0.85);
    }

    internal void LiveNoteOff(int pitch)
    {
        live?.NoteOff(pitch, 0);
        stage.State = new LlamaState(null, Place.Vowel, Place.Mouth);
    }

    // two octaves of keys under the pad (C3 to B4): press to sing with the vowel and the mouth of the pad
    private WrapPanel Keys()
    {
        WrapPanel keys = new() { Margin = new Thickness(0, 6, 0, 0), MaxWidth = 380 };
        System.Windows.Automation.AutomationProperties.SetName(keys, "Keys: sing a note with the vowel and the mouth of the pad");
        for (int p = 48; p < 72; p++)
        {
            int pitch = p;
            bool black = (p % 12) is 1 or 3 or 6 or 8 or 10;
            Button key = new() { Content = MelodyText.NameOf(p), Width = 30, Height = 26, FontSize = 9, Margin = new Thickness(0, 0, 1, 1), Padding = new Thickness(0) };
            key.Background = new SolidColorBrush(black ? StudioTheme.Rgb(0x25, 0x25, 0x26) : StudioTheme.Rgb(0x3F, 0x3F, 0x46));
            System.Windows.Automation.AutomationProperties.SetName(key, "Key " + MelodyText.NameOf(p));
            key.PreviewMouseLeftButtonDown += (_, _) => LiveNoteOn(pitch);
            key.PreviewMouseLeftButtonUp += (_, _) => LiveNoteOff(pitch);
            key.MouseLeave += (_, e) => { if (e.LeftButton == MouseButtonState.Pressed) LiveNoteOff(pitch); };
            keys.Children.Add(key);
        }

        return keys;
    }

    private void SetMode(string mode)
    {
        if (recording || countIn is not null) return;
        Mode = mode;
        foreach (ToggleButton b in modeButtons) b.IsChecked = (string)b.Tag == mode;
        hint.Text = Hints[Array.IndexOf(Modes, mode)];
        if (cancel is null && !player.Loaded) sing.Content = mode == "rec" ? "● Record" : "▶ Sing";
        pad.Cursor = mode == "view" ? Cursors.Arrow : Cursors.Cross;
    }

    internal void Say(string line) => status.Text = line;

    /// <summary>Chooses a mode of the pad as its button does (a picture run).</summary>
    /// <param name="mode">view, rec or set.</param>
    internal void SetModeForPicture(string mode) => SetMode(mode);

    // ---- the pad ----

    internal void PadPressed(double vowel, double mouth)
    {
        Place = (vowel, mouth);
        if (recording) points.Add(new PadPoint((DateTime.UtcNow - recordStart).TotalSeconds, vowel, mouth));
        stage.State = new LlamaState(62, vowel, mouth, 0.85);   // the llama shows the place under the pointer
        if (Mode != "play") return;
        if (padNote is null)
        {
            padNote = playNote;
            LiveNoteOn(playNote);   // Play: the live voice sings the chosen note while the pad is held
        }
        else
        {
            live?.SetParameter("vowel", vowel * 100);
            live?.SetParameter("mouth", mouth * 100);
        }
    }

    internal void PadReleased(double vowel, double mouth)
    {
        Place = (vowel, mouth);
        if (padNote is { } held)
        {
            padNote = null;
            LiveNoteOff(held);
        }

        if (Mode != "set") return;
        IReadOnlyList<(string Name, string Value)> values = LlamaPad.SetValues(vowel, mouth, Value("vowel"), Value("mouth"));
        if (values.Count == 0) { Say("Vowel and mouth are curves: Set leaves them alone."); return; }
        doc.SetParameters(Block, values, $"{Block}: " + string.Join(", ", values.Select(v => v.Name + " " + v.Value)) + ".");
        Say("Set " + string.Join(" and ", values.Select(v => v.Name + " " + v.Value)) + ".");
    }

    // ---- the knobs ----

    private StackPanel Knob(string name, string label, double min, double max, string unit, double fallback)
    {
        Slider slider = new()
        {
            Minimum = min,
            Maximum = max,
            Width = 120,
            Value = fallback,
            SmallChange = 1,
            LargeChange = Math.Max(1, (max - min) / 10),
            IsSnapToTickEnabled = true,
            TickFrequency = 1,
        };
        TextBlock value = new() { MinWidth = 50, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
        TextBlock title = new() { Text = label, Width = 60, VerticalAlignment = VerticalAlignment.Center };
        title.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        value.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        System.Windows.Automation.AutomationProperties.SetName(slider, label);
        slider.ValueChanged += (_, _) =>
        {
            value.Text = LlamaPad.KnobText(slider.Value, unit);
            live?.SetParameter(name, slider.Value);   // heard at once on the live voice, before it is written
        };
        void Commit()
        {
            string text = LlamaPad.KnobText(slider.Value, unit);
            if (LlamaPad.IsCurve(Value(name)) || string.Equals(Value(name)?.Trim(), text, StringComparison.Ordinal)) return;
            doc.SetParameter(Block, name, text);   // one change when the knob is let go (a key press on it is one change too)
        }

        slider.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, _) => Commit()));
        slider.PreviewMouseLeftButtonUp += (_, _) => Dispatcher.BeginInvoke(Commit, DispatcherPriority.Input);
        slider.KeyUp += (_, _) => Commit();
        SongLearn.For(doc, Block)?.Invoke(slider, name, null, new LearnValue(
            () => (slider.Value - min) / (max - min), place => slider.Value = min + (place * (max - min)), Commit)
        {
            Text = () => value.Text,
            Range = new MidiLive.ParameterRange(min, max, unit, 0, false),
        });
        knobs[name] = (slider, value, unit);
        StackPanel row = Row(title, slider, value);
        row.Margin = new Thickness(0, 0, 0, 8);
        return row;
    }

    // ---- Sing and Rec ----

    private void SingClicked()
    {
        if (countIn is not null)
        {
            countIn.Stop();   // pressed again during the count: nothing is recorded
            countIn = null;
            pad.Count = null;
            SetMode(Mode);
            Say("The recording was not started.");
            return;
        }

        if (cancel is not null || player.Loaded)
        {
            Stop();
            return;
        }

        if (Mode == "rec") CountIn();
        else _ = SingAsync(record: false);
    }

    private void CountIn()
    {
        int n = 3;
        pad.Count = n;
        sing.Content = "Get ready…";
        countIn = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60 / Tempo) };
        countIn.Tick += (_, _) =>
        {
            n--;
            if (n > 0) { pad.Count = n; return; }
            countIn?.Stop();
            countIn = null;
            pad.Count = null;
            _ = SingAsync(record: true);
        };
        countIn.Start();
    }

    private async Task SingAsync(bool record)
    {
        long mine = ++version;
        waveformRead.Cancel();
        CancellationTokenSource token = new();
        cancel = token;
        sing.Content = "■ Stop";
        buildBar.Visibility = Visibility.Visible;
        buildBar.IsIndeterminate = true;
        Say("Building " + Block + " (what was built before comes from the cache)…");
        StudioSession session = doc.Session;
        string path = doc.Path, text = doc.Text, block = Block;
        try
        {
            (WaveSource? sound, string message) = await Task.Run(() => session.BuildBlockAsync(path, text, block, token.Token), token.Token);
            if (mine != version) return;
            if (sound is null) { Say(message); Stopped(); return; }
            Stream opened = await Task.Run(() => session.OpenBlockSound(sound, token.Token), token.Token);
            if (mine != version) { opened.Dispose(); return; }
            stream?.Dispose();
            stream = opened;
            player.DeviceId = NotePreview.Shared.DeviceId;
            player.Play(opened, TimeSpan.FromSeconds(strip.From));
            strip.Length = player.Length.TotalSeconds;
            timer.Start();
            WaveSource shown = sound;
            // the waveform belongs to the block, not to the playing: Stop leaves it coming; a new Sing or closing the window gives it up
            _ = waveformRead.ReadFineAsync(stop => session.FinePeaksFor(shown, stop), strip.Show);
            if (record) StartRecording();
            else Say("Singing " + block + ". Space or Stop ends it.");
        }
        catch (OperationCanceledException)
        {
            // Stop, or the window closed
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException or AmpleException or InvalidDataException
            or System.Runtime.InteropServices.COMException or ArgumentException or FormatException)
        {
            if (mine == version) { Say("Could not sing: " + ex.Message); Stopped(); }
        }
        finally
        {
            if (ReferenceEquals(cancel, token)) cancel = null;
            token.Dispose();
            if (mine == version) { buildBar.Visibility = Visibility.Collapsed; buildBar.IsIndeterminate = false; }
        }
    }

    private void StartRecording()
    {
        recording = true;
        points.Clear();
        recordStart = DateTime.UtcNow;
        recordFrom = strip.From;
        before = (Value("vowel"), Value("mouth"));
        undoRecording.Visibility = Visibility.Collapsed;
        pad.InvalidateVisual();
        StartClipLive();
        Say(clipLive ? "● REC: the clip is sung live: hold the pad and move." : "● REC: hold the pad and move.");
    }

    private void Tick()
    {
        if (!player.Loaded) { timer.Stop(); return; }
        double at = player.Position.TotalSeconds;
        stage.Seconds = at;
        stage.State = recording || pad.Dragging ? new LlamaState(62, Place.Vowel, Place.Mouth, 0.85) : LlamaSinger.StateAt(sung, BeatAt(at), Value("vowel"), Value("mouth"));
        strip.At = at;
        if (recording)
        {
            FollowClip(BeatAt(at));
            if (pad.Dragging) PadPressed(Place.Vowel, Place.Mouth);   // the place is sampled while the pad is held, also when the pointer does not move
            TimeSpan t = DateTime.UtcNow - recordStart;
            Say($"● REC {(int)t.TotalMinutes}:{t.Seconds:00}" + (pad.Dragging ? string.Empty : " · hold the pad and move"));
            pad.InvalidateVisual();
        }

        if (!player.Playing && at >= player.Length.TotalSeconds - 0.05) Stop();
    }

    /// <summary>Stops singing or recording; a recording is written as curves.</summary>
    public void Stop()
    {
        version++;
        cancel?.Cancel();
        cancel = null;
        countIn?.Stop();
        countIn = null;
        pad.Count = null;
        timer.Stop();
        player.Stop();
        stream?.Dispose();
        stream = null;
        if (recording) EndRecording();
        Stopped();
    }

    private readonly StageView stage = new() { Width = 170, Height = 270, Margin = new Thickness(0, 0, 16, 0) };
    private IReadOnlyList<SungNote> sung = [];

    /// <summary>The llama of the window: it shows the vowel and the mouth of the pad, and sings the notes of the clip while the block plays.</summary>
    internal sealed class StageView : FrameworkElement
    {
        private LlamaState state = new(null);

        public StageView() => System.Windows.Automation.AutomationProperties.SetName(this, "The llama");

        public LlamaState State
        {
            get => state;
            set
            {
                if (state == value) return;
                state = value;
                InvalidateVisual();
            }
        }

        public double Seconds { get; set; } = 0.3;

        protected override void OnRender(DrawingContext dc) => LlamaArt.Draw(dc, new Rect(0, 0, ActualWidth, ActualHeight), state, "trans", Seconds);
    }

    private void Stopped()
    {
        buildBar.Visibility = Visibility.Collapsed;
        buildBar.IsIndeterminate = false;
        strip.At = strip.From;
        stage.State = new LlamaState(null, Place.Vowel, Place.Mouth);
        sing.Content = Mode == "rec" ? "● Record" : "▶ Sing";
    }

    private void EndRecording()
    {
        recording = false;
        EndClipLive();
        pad.InvalidateVisual();
        WriteRecording();
    }

    /// <summary>Writes the recorded points as vowel and mouth curves (one change), or says that nothing was recorded.</summary>
    internal void WriteRecording()
    {
        List<PadPoint> kept = [.. points.Where(p => p.Seconds >= 0)];
        if (kept.Count < 2)
        {
            Say("Nothing was recorded: hold the pad and move it while the block sings. Press Record to try again.");
            return;
        }

        double BarOf(double seconds) => SongPlaces.BarsAt(doc.Parsed?.Project, recordFrom + seconds);
        (string Name, string Value)[] values =
        [
            ("vowel", LlamaPad.CurveText(kept, true, BarOf)),
            ("mouth", LlamaPad.CurveText(kept, false, BarOf)),
        ];
        doc.SetParameters(Block, values, $"Recorded {Math.Round(kept[^1].Seconds)} s of vowel and mouth on {Block}.");
        undoRecording.Visibility = Visibility.Visible;
        Say($"Recorded {Math.Round(kept[^1].Seconds)} s: vowel and mouth are now curves in this block.");
    }

    private void UndoRecording()
    {
        if (before is not { } old) return;
        doc.SetParameters(Block, [("vowel", old.Vowel ?? "50"), ("mouth", old.Mouth ?? "60")], $"{Block}: the vowel and mouth from before the recording.");
        before = null;
        undoRecording.Visibility = Visibility.Collapsed;
        Say("The old vowel and mouth are back.");
    }

    /// <summary>For a picture and a test: records a few points as if the pad was held while the block sang from a place (nothing is played).</summary>
    /// <param name="from">Where the recording starts in the take (seconds).</param>
    /// <param name="recorded">The points.</param>
    internal void RecordForPicture(double from, IEnumerable<PadPoint> recorded)
    {
        recordFrom = from;
        before = (Value("vowel"), Value("mouth"));
        points.Clear();
        points.AddRange(recorded);
        if (points.Count > 0) Place = (points[^1].Vowel, points[^1].Mouth);
        SetMode("rec");
        pad.InvalidateVisual();
    }

    private static StackPanel Row(params UIElement[] children)
    {
        StackPanel row = new() { Orientation = Orientation.Horizontal };
        foreach (UIElement c in children) row.Children.Add(c);
        return row;
    }

    private static T Frozen<T>(T f)
        where T : Freezable
    {
        f.Freeze();
        return f;
    }

    /// <summary>The vowel pad: a e i o u from left to right, the mouth from closed (bottom) to open (top), a dot, the trail of a recording and the count-in.</summary>
    internal sealed class PadView : FrameworkElement
    {
        private static readonly Brush Back = Frozen(new LinearGradientBrush(StudioTheme.Rgb(0x25, 0x25, 0x26), StudioTheme.Rgb(0x2D, 0x2D, 0x30), 90));
        private static readonly Brush Text = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x9D, 0x9D, 0x9D)));
        private static readonly Brush Dot = Frozen(new SolidColorBrush(StudioTheme.Rgb(0xF1, 0xF1, 0xF1)));
        private static readonly Brush TrailBrush = Frozen(new SolidColorBrush(StudioTheme.Argb(0x90, 0xFF, 0x4F, 0xD8)));
        private static readonly Brush CountBrush = Frozen(new SolidColorBrush(StudioTheme.Argb(0xD0, 0xF1, 0xF1, 0xF1)));
        private static readonly Pen Edge = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x3F, 0x3F, 0x46)), 1));
        private static readonly Pen Rec = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0xE8, 0x50, 0x5B)), 2));
        private static readonly Pen Grid = Frozen(new Pen(new SolidColorBrush(StudioTheme.Argb(0x40, 0x9D, 0x9D, 0x9D)), 1));
        private static readonly Typeface Face = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        private readonly LlamaWindow owner;
        private int? count;

        public PadView(LlamaWindow owner)
        {
            this.owner = owner;
            Focusable = true;
            System.Windows.Automation.AutomationProperties.SetName(this, "Vowel (left to right a e i o u) and mouth (bottom closed, top open)");
        }

        public bool Dragging { get; private set; }

        public int? Count
        {
            get => count;
            set
            {
                count = value;
                InvalidateVisual();
            }
        }

        protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new DrawnViewPeer(this, "LlamaPad");

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight, dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            Rect box = new(0, 0, w, h);
            dc.DrawRoundedRectangle(Back, owner.Recording ? Rec : Edge, box, 10, 10);
            string[] vowels = ["a", "e", "i", "o", "u"];
            for (int i = 0; i < 5; i++)
            {
                double x = 8 + (i / 4.0 * (w - 16));
                dc.DrawLine(Grid, new Point(x, 18), new Point(x, h - 4));
                FormattedText t = new(vowels[i], CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 12, Text, dpi);
                dc.DrawText(t, new Point(Math.Clamp(x - (t.Width / 2), 2, Math.Max(2, w - t.Width - 2)), 2));
            }

            dc.DrawText(new FormattedText("mouth ↑", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 10, Text, dpi), new Point(6, h - 18));
            foreach (PadPoint p in owner.Trail.TakeLast(400)) dc.DrawEllipse(TrailBrush, null, At(p.Vowel, p.Mouth), 3, 3);
            dc.DrawEllipse(Dot, null, At(owner.Place.Vowel, owner.Place.Mouth), 8, 8);
            if (count is { } n)
            {
                FormattedText t = new(n.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 64, CountBrush, dpi);
                dc.DrawText(t, new Point((w - t.Width) / 2, (h - t.Height) / 2));
            }
        }

        private Point At(double vowel, double mouth) => new(8 + (vowel * (ActualWidth - 16)), 8 + ((1 - mouth) * (ActualHeight - 16)));

        private (double Vowel, double Mouth) PlaceOf(Point p) =>
            (Math.Clamp((p.X - 8) / Math.Max(1, ActualWidth - 16), 0, 1), Math.Clamp(1 - ((p.Y - 8) / Math.Max(1, ActualHeight - 16)), 0, 1));

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            Focus();
            if (owner.Mode == "view") return;
            Dragging = true;
            CaptureMouse();
            (double v, double m) = PlaceOf(e.GetPosition(this));
            owner.PadPressed(v, m);
            InvalidateVisual();
            e.Handled = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!Dragging) return;
            (double v, double m) = PlaceOf(e.GetPosition(this));
            owner.PadPressed(v, m);
            InvalidateVisual();
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (!Dragging) return;
            Dragging = false;
            ReleaseMouseCapture();
            (double v, double m) = PlaceOf(e.GetPosition(this));
            owner.PadReleased(v, m);
            InvalidateVisual();
        }
    }

    /// <summary>
    /// The block as built: its waveform, the place Sing starts from (dim) and the playhead; a click or a drag moves the place. Shared by the llama and the cat window.
    /// </summary>
    internal sealed class StripView : FrameworkElement
    {
        private static readonly Brush Back = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x25, 0x25, 0x26)));
        private static readonly Brush Wave = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x37, 0x94, 0xFF)));
        private static readonly Brush Head = Frozen(new SolidColorBrush(StudioTheme.Rgb(0xF1, 0xF1, 0xF1)));
        private static readonly Brush FromBrush = Frozen(new SolidColorBrush(StudioTheme.Argb(0x48, 0xF1, 0xF1, 0xF1)));
        private static readonly Brush Hint = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x9D, 0x9D, 0x9D)));
        private static readonly Typeface Face = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        private readonly Action<double> moved;
        private WavePeaks? peaks;
        private double at;
        private bool dragging;

        /// <param name="moved">Told the new place (seconds) when it is moved, so the playing sound goes on from there.</param>
        public StripView(Action<double> moved)
        {
            this.moved = moved;
            System.Windows.Automation.AutomationProperties.SetName(this, "The block as built: click or drag to start singing from another place");
            ToolTip = "Click or drag to start singing from another place";
        }

        public double From { get; private set; }

        public double Length { get; set; }

        public double At
        {
            get => at;
            set
            {
                at = value;
                InvalidateVisual();
            }
        }

        private double Seconds => peaks?.Seconds is > 0 and var s ? s : Length > 0 ? Length : 8;

        /// <param name="shown">The waveform, or null when there is none to show (the read failed): an older one is not left standing.</param>
        public void Show(WavePeaks? shown)
        {
            peaks = shown;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight, mid = h / 2;
            dc.DrawRectangle(Back, null, new Rect(0, 0, w, h));
            if (peaks is { Columns: > 0 } p)
            {
                for (int x = 0; x < (int)w; x++)
                {
                    int i = Math.Min(p.Columns - 1, (int)(x / w * p.Columns));
                    double top = mid - (p.Max[i] * (mid - 4)), bottom = mid - (p.Min[i] * (mid - 4));
                    dc.DrawRectangle(Wave, null, new Rect(x, top, 1, Math.Max(1, bottom - top)));
                }
            }
            else
            {
                double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
                dc.DrawText(new FormattedText("No waveform", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 12, Hint, dpi), new Point(10, mid - 8));
            }

            double x0 = From / Seconds * w, x1 = at / Seconds * w;
            dc.DrawRectangle(FromBrush, null, new Rect(x0, 0, 1, h));
            dc.DrawRectangle(Head, null, new Rect(x1 - 1, 0, 2, h));
            dc.DrawGeometry(Head, null, new PathGeometry([new PathFigure(new Point(x1 - 6, 0), [new LineSegment(new Point(x1 + 6, 0), true), new LineSegment(new Point(x1, 8), true)], true)]));
        }

        private double SecondsAt(Point p) => Math.Clamp(p.X / Math.Max(1, ActualWidth), 0, 1) * Seconds;

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            dragging = true;
            CaptureMouse();
            At = SecondsAt(e.GetPosition(this));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragging) At = SecondsAt(e.GetPosition(this));
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (!dragging) return;
            dragging = false;
            ReleaseMouseCapture();
            From = SecondsAt(e.GetPosition(this));
            moved(From);   // the playing sound goes on from the new place
            At = From;
        }
    }
}
