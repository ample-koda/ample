using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using Ample.Audio.Engine;
using Ample.Audio.Voice;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The drum voice editor of the native Studio (NT9 d), in the style of the other editor windows: one group per voice section of a drum-voice block, with its preset,
/// its layers, its pitch, sliders for its times, cutoff, drive and level, a waveform and Play. Text stays the source: every control writes one option of one voice
/// through <see cref="SongDocument.SetParameter"/> (the one section edit, one undo step). Extract and Embed move the voices to and from a .ampledrum file.
/// </summary>
public sealed class DrumVoiceWindow : Window
{
    private const int Rate = 44100;
    private readonly SongDocument song;
    private readonly string block;
    private readonly StackPanel voicesPanel = new();
    private readonly AudioPlayer player = new();
    private readonly Button extractButton;
    private readonly Button embedButton;
    private MemoryStream? playing;
    private long seed = 1;

    // the step row of every voice (16 steps): only to try the voice, never written into the song; four on the beat to start with
    private readonly Dictionary<string, bool[]> patterns = new(StringComparer.Ordinal);

    /// <summary>Initializes a new instance of the <see cref="DrumVoiceWindow"/> class.</summary>
    /// <param name="song">The song.</param>
    /// <param name="block">The drum-voice block.</param>
    public DrumVoiceWindow(SongDocument song, string block)
    {
        this.song = song ?? throw new ArgumentNullException(nameof(song));
        this.block = block;
        Title = "Drum voices: " + block;
        Width = 760;
        Height = 720;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        AutomationProperties.SetName(this, "Drum voices of " + block);
        WrapPanel bar = new() { Margin = new Thickness(12, 10, 12, 4) };
        extractButton = Act("Extract to a file", "Writes the voices to a new .ampledrum file and lets the block read it.", () => { song.ExtractDrumVoices(block); Refresh(); });
        embedButton = Act("Embed in the song", "Copies the voices of the block's file into the song.", () => { song.EmbedDrumVoices(block); Refresh(); });
        bar.Children.Add(extractButton);
        bar.Children.Add(embedButton);
        bar.Children.Add(Act("Randomize a little", "Moves the times and the cutoff of every voice up to 10 % (seeded).", Randomize));
        DockPanel root = new();
        DockPanel.SetDock(bar, Dock.Top);
        root.Children.Add(bar);
        root.Children.Add(new ScrollViewer { Content = voicesPanel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(12, 0, 12, 12) });
        Content = root;
        Activated += (_, _) => Refresh();
        // the model of the song is made again a moment after an edit: draw the cards again from it (they showed the old text until the window was activated)
        Action<IReadOnlyList<Ample.Language.Diagnostic>> checkedAgain = _ => Dispatcher.BeginInvoke(new Action(Refresh));
        song.Checked += checkedAgain;
        Closed += (_, _) =>
        {
            song.Checked -= checkedAgain;
            player.Dispose();
            playing?.Dispose();
        };
        Refresh();
    }

    private static Button Act(string text, string tip, Action run)
    {
        Button button = new() { Content = text, ToolTip = tip, Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(10, 3, 10, 3) };
        AutomationProperties.SetName(button, text);
        button.Click += (_, _) => run();
        return button;
    }

    private BlockNode? Node => song.Parsed?.Blocks.FirstOrDefault(b => b.Name == block && b.Type == "drum-voice");

    private List<SectionNode> Voices => Node is { } node ? [.. node.Sections.Where(s => s.Kind == "voice" && s.Label is not null)] : [];

    private void Write(string voice, string option, string value)
    {
        song.SetParameter(block, "voice." + voice + "." + option, value);   // the path of the section: voice.<name>
        Refresh();
    }

    private void Randomize()
    {
        List<(string, DrumVoiceSpec)> voices = [];
        foreach (SectionNode s in Voices)
        {
            try
            {
                voices.Add((s.Label!, DrumVoiceRenderer.Of(s)));
            }
            catch (Ample.Core.Abstractions.AmpleException)
            {
                // a voice with a bad value is left as it is
            }
        }

        if (voices.Count == 0) return;
        song.SetParameters(block, DrumVoiceEditing.Randomize(voices, seed++));
        Refresh();
    }

    /// <summary>Builds the groups again from the song text (after an edit, and when the window comes to the front).</summary>
    public void Refresh()
    {
        voicesPanel.Children.Clear();
        if (Node is not { } node)
        {
            voicesPanel.Children.Add(new TextBlock { Text = $"{block} is not a drum-voice block of the song any more." });
            return;
        }

        // the same rule as the web editor (DrumVoiceFile.Actions): Extract with voices and no file, Embed with a file, and why Embed is off
        (bool canExtract, bool canEmbed, string? embedOff) = DrumVoiceFile.Actions(Voices.Count, node.Parameters.LastOrDefault(p => p.Name == "file")?.Value.Trim());
        extractButton.IsEnabled = canExtract;
        embedButton.IsEnabled = canEmbed;
        embedButton.ToolTip = canEmbed ? "Copies the voices of the block's file into the song." : "Voices already in the song";
        _ = embedOff;

        if (node.Parameters.FirstOrDefault(p => p.Name == "file") is { } file)
        {
            voicesPanel.Children.Add(new TextBlock { Text = $"The block reads {file.Value}; voices written in the song win over the file's.", Margin = new Thickness(0, 0, 0, 8) });
        }

        foreach (SectionNode voice in Voices) voicesPanel.Children.Add(VoiceGroup(voice));
        if (voicesPanel.Children.Count == 0) voicesPanel.Children.Add(new TextBlock { Text = "No voices yet: write voice kick { preset 808-kick } in the block." });
    }

    private GroupBox VoiceGroup(SectionNode section)
    {
        string name = section.Label!;
        StackPanel body = new();
        GroupBox group = new() { Header = "voice " + name, Content = body, Margin = new Thickness(0, 0, 0, 10), Padding = new Thickness(8) };
        AutomationProperties.SetName(group, "Voice " + name);
        DrumVoiceSpec spec;
        try
        {
            spec = DrumVoiceRenderer.Of(section);
        }
        catch (Ample.Core.Abstractions.AmpleException ex)
        {
            body.Children.Add(new TextBlock { Text = ex.Message, TextWrapping = TextWrapping.Wrap });
            return group;
        }

        string? presetName = section.Parameters.LastOrDefault(p => p.Name == "preset")?.Value.Trim();
        WrapPanel top = new();
        ComboBox presets = new() { ItemsSource = Ample.Audio.Voice.DrumVoice.Presets.Keys.ToList(), SelectedItem = presetName, MinWidth = 140, Margin = new Thickness(0, 0, 8, 6) };
        AutomationProperties.SetName(presets, $"Preset of {name}");
        presets.SelectionChanged += (_, _) => { if (presets.SelectedItem is string chosen && chosen != presetName) Write(name, "preset", chosen); };
        top.Children.Add(presets);
        top.Children.Add(Act("Play", "Plays one hit (the same voice the build makes).", () => Play(spec)));
        DrumVoiceSpec preset = presetName is not null && Ample.Audio.Voice.DrumVoice.Presets.TryGetValue(presetName, out DrumVoiceSpec? p) ? p : new DrumVoiceSpec();
        (string Option, string Label, double Level, double PresetLevel)[] layers =
        [
            ("tone", "Tone", spec.ToneLevel, preset.ToneLevel), ("noise", "Noise", spec.NoiseLevel, preset.NoiseLevel), ("click", "Click", spec.ClickLevel, preset.ClickLevel),
        ];
        foreach ((string option, string label, double level, double presetLevel) in layers)
        {
            CheckBox layer = new() { Content = label, IsChecked = level > 0, Margin = new Thickness(0, 4, 10, 6) };
            AutomationProperties.SetName(layer, $"{label} of {name}");
            layer.Click += (_, _) => Write(name, option, layer.IsChecked == true ? Math.Round(100 * (presetLevel > 0 ? presetLevel : 1)).ToString(CultureInfo.InvariantCulture) + " %" : "0 %");
            top.Children.Add(layer);
        }

        body.Children.Add(top);
        body.Children.Add(Row("Pitch", PitchBoxes(name, spec)));
        body.Children.Add(Dim(Slide(name, "pitch-decay", "Pitch fall (ms)", spec.PitchDecayMs, 1, 2000, "ms"), spec.ToneLevel));
        body.Children.Add(Dim(Slide(name, "tone-decay", "Tone decay (ms)", spec.ToneDecayMs, 5, 4000, "ms"), spec.ToneLevel));
        body.Children.Add(Dim(Slide(name, "noise-decay", "Noise decay (ms)", spec.NoiseDecayMs, 5, 4000, "ms"), spec.NoiseLevel));
        // the cutoff and the end of its sweep are one option, "cutoff 8000Hz..300Hz"; without an end the cutoff does not move
        double sweepEnd = spec.NoiseCutoffEnd ?? spec.NoiseCutoff;
        string CutoffText(double from, double to) => spec.NoiseCutoffEnd is null && Math.Abs(from - to) < 1e-9 ? Fmt(from) + " Hz" : Fmt(from) + "Hz.." + Fmt(to) + "Hz";
        body.Children.Add(Dim(SlideTo("Noise cutoff (Hz)", name, spec.NoiseCutoff, 100, 20000, v => Write(name, "cutoff", CutoffText(v, sweepEnd))), spec.NoiseLevel));
        body.Children.Add(Dim(SlideTo("Cutoff sweep end (Hz)", name, sweepEnd, 100, 20000, v => Write(name, "cutoff", Fmt(spec.NoiseCutoff) + "Hz.." + Fmt(v) + "Hz")), spec.NoiseLevel));
        body.Children.Add(Dim(Slide(name, "cutoff-decay", "Cutoff sweep time (ms)", spec.NoiseCutoffDecayMs, 1, 4000, "ms"), spec.NoiseLevel));
        body.Children.Add(Slide(name, "decay", "Decay (ms)", spec.DecayMs, 5, 4000, "ms"));
        body.Children.Add(Slide(name, "drive", "Drive (%)", spec.Drive, 0, 100, "%"));
        body.Children.Add(Slide(name, "level", "Level (dB)", spec.LevelDb, -30, 12, "dB"));
        body.Children.Add(NestedCards(name, section));
        body.Children.Add(StepRow(name, spec));
        double[] hit = Ample.Audio.Voice.DrumVoice.Render(spec, 127, Rate, 1);
        body.Children.Add(Wave(hit));
        body.Children.Add(Spectrum(hit, name));
        return group;
    }

    // a slider of a layer that is off is dimmed, still editable (it sounds once the layer is on again; the same as the web editor)
    private static DockPanel Dim(DockPanel row, double layerLevel)
    {
        if (layerLevel > 0) return row;
        row.Opacity = 0.5;
        row.ToolTip = "Its layer is off: the value is kept, it sounds when the layer is on.";
        return row;
    }

    // the pitch as two number boxes, start and end in Hz (as the web editor); Enter or leaving a box writes "start..end"
    private WrapPanel PitchBoxes(string voice, DrumVoiceSpec spec)
    {
        TextBox start = new() { Text = Fmt(spec.PitchStart), Width = 70, Margin = new Thickness(0, 0, 4, 6) };
        TextBox end = new() { Text = Fmt(spec.PitchEnd), Width = 70, Margin = new Thickness(4, 0, 4, 6) };
        AutomationProperties.SetName(start, $"Start pitch of {voice} (Hz)");
        AutomationProperties.SetName(end, $"End pitch of {voice} (Hz)");
        string written = PitchText(start.Text, end.Text) ?? string.Empty;
        void Commit()
        {
            if (PitchText(start.Text, end.Text) is { } text && text != written) Write(voice, "pitch", text);
        }

        foreach (TextBox box in new[] { start, end })
        {
            box.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) Commit(); };
            box.LostKeyboardFocus += (_, _) => Commit();
        }

        WrapPanel row = new();
        row.Children.Add(start);
        row.Children.Add(new TextBlock { Text = "..", VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(end);
        row.Children.Add(new TextBlock { Text = "Hz", VerticalAlignment = VerticalAlignment.Center });
        return row;
    }

    /// <summary>The pitch option from the two boxes, "120Hz..48Hz", or null when a box holds no number from 1 to 20000.</summary>
    /// <param name="start">The text of the start box.</param>
    /// <param name="end">The text of the end box.</param>
    /// <returns>The option text, or null.</returns>
    internal static string? PitchText(string start, string end)
    {
        static double? Hz(string text) =>
            double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && v >= 1 && v <= 20000 ? v : null;
        return Hz(start) is double a && Hz(end) is double b ? $"{Fmt(a)}Hz..{Fmt(b)}Hz" : null;
    }

    private static string Fmt(double value) => Math.Round(value, 1).ToString(CultureInfo.InvariantCulture);

    // the label and the value on one line, the slider under them: it keeps its width in a narrow window
    private static DockPanel SliderRow(string label, Slider slider, TextBlock shown)
    {
        DockPanel row = new() { Margin = new Thickness(0, 0, 0, 4) };
        DockPanel top = new();
        DockPanel.SetDock(shown, Dock.Right);
        shown.Width = double.NaN;
        shown.Margin = new Thickness(12, 0, 0, 0);
        top.Children.Add(shown);
        top.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
        DockPanel.SetDock(top, Dock.Top);
        slider.MinWidth = 40;
        row.Children.Add(top);
        row.Children.Add(slider);
        return row;
    }

    private static DockPanel Row(string label, FrameworkElement control)
    {
        DockPanel row = new() { Margin = new Thickness(0, 0, 0, 4) };
        TextBlock text = new() { Text = label, Width = 130, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(text, Dock.Left);
        row.Children.Add(text);
        row.Children.Add(control);
        return row;
    }

    private void WritePath(string path, string value)
    {
        song.SetParameter(block, path, value);
        Refresh();
    }

    // the mode cards and the metal card of a voice, each with its sliders and a remove button, and the buttons that add one (the same rules as the synth editor's sections)
    private StackPanel NestedCards(string voice, SectionNode section)
    {
        StackPanel cards = new();
        foreach (SectionNode nested in section.Sections.Where(s => s.Kind is "mode" or "metal"))
        {
            StackPanel inner = new();
            string title = nested.Kind == "mode" ? "mode " + nested.Label : "metal";
            Button removeCard = new() { Content = "Remove", ToolTip = "Takes the section out of the voice.", Padding = new Thickness(6, 0, 6, 0), Margin = new Thickness(12, 0, 0, 0) };
            AutomationProperties.SetName(removeCard, "Remove " + title);
            removeCard.Click += (_, _) => { song.RemoveDrumVoiceSection(block, voice, nested.Path); Refresh(); };
            StackPanel header = new() { Orientation = Orientation.Horizontal };
            header.Children.Add(new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center });
            header.Children.Add(removeCard);
            GroupBox card = new() { Header = header, Content = inner, Margin = new Thickness(0, 4, 0, 4), Padding = new Thickness(6) };
            AutomationProperties.SetName(card, $"{title} of {voice}");
            double Value(string option, double fallback) =>
                nested.Parameters.LastOrDefault(p => p.Name == option) is { } p
                && System.Text.RegularExpressions.Regex.Match(p.Value.Trim(), @"^-?\d+(\.\d+)?") is { Success: true } number
                && double.TryParse(number.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : fallback;
            void Add(string option, string label, double fallback, double min, double max, string unit) =>
                inner.Children.Add(SlideTo(label, voice + " " + title, Value(option, fallback), min, max, v => WritePath(nested.Path + "." + option, Fmt(v) + " " + unit)));
            if (nested.Kind == "mode")
            {
                Add("ratio", "Ratio", 1, 0.1, 16, string.Empty);
                Add("level", "Level (%)", 50, 0, 100, "%");
                Add("decay", "Decay (ms)", 300, 0, 4000, "ms");
            }
            else
            {
                Add("base", "Base (Hz)", 350, 20, 20000, "Hz");
                Add("level", "Level (%)", 100, 0, 100, "%");
                Add("decay", "Decay (ms)", 100, 0, 4000, "ms");
                Add("highpass", "Highpass (Hz)", 7000, 20, 20000, "Hz");
                Add("bandpass", "Bandpass (Hz)", 10000, 20, 20000, "Hz");
                Add("bandpass-resonance", "Bandpass resonance (%)", 30, 0, 100, "%");
                Add("punch", "Punch (%)", 0, 0, 500, "%");
            }

            cards.Children.Add(card);
        }

        WrapPanel add = new();
        Button mode = Act("+ mode", "Adds a mode: a sine at a multiple of the tone pitch.", () => { song.AddDrumVoiceSection(block, voice, "mode"); Refresh(); });
        mode.IsEnabled = section.Sections.Count(s => s.Kind == "mode") < Ample.Audio.Voice.DrumVoice.MaxModes;
        AutomationProperties.SetName(mode, "Add mode to " + voice);
        Button metal = Act("+ metal", "Adds the metal layer: detuned squares through a highpass and a bandpass.", () => { song.AddDrumVoiceSection(block, voice, "metal"); Refresh(); });
        metal.IsEnabled = section.Sections.All(s => s.Kind != "metal");
        AutomationProperties.SetName(metal, "Add metal to " + voice);
        add.Children.Add(mode);
        add.Children.Add(metal);
        cards.Children.Add(add);
        return cards;
    }

    // a slider that calls what it is given when it is let go
    private static DockPanel SlideTo(string label, string voice, double value, double min, double max, Action<double> write)
    {
        Slider slider = new() { Minimum = min, Maximum = max, Value = Math.Clamp(value, min, max), MinWidth = 70 };
        TextBlock shown = new() { Text = Fmt(value), Width = 60, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(slider, $"{label} of {voice}");
        slider.ValueChanged += (_, _) => shown.Text = Fmt(slider.Value);
        void Commit() { if (Math.Abs(slider.Value - value) > 1e-9) write(slider.Value); }
        slider.LostMouseCapture += (_, _) => Commit();
        slider.KeyUp += (_, _) => Commit();
        return SliderRow(label, slider, shown);
    }

    // a slider writes its option when it is let go (a drag is one change, not one per pixel)
    private DockPanel Slide(string voice, string option, string label, double value, double min, double max, string unit)
    {
        Slider slider = new() { Minimum = min, Maximum = max, Value = Math.Clamp(value, min, max), MinWidth = 70 };
        TextBlock shown = new() { Text = Fmt(value), Width = 60, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(slider, $"{label} of {voice}");
        slider.ValueChanged += (_, _) => shown.Text = Fmt(slider.Value);
        void Commit() { if (Math.Abs(slider.Value - value) > 1e-9) Write(voice, option, Fmt(slider.Value) + " " + unit); }
        slider.LostMouseCapture += (_, _) => Commit();
        slider.KeyUp += (_, _) => Commit();
        return SliderRow(label, slider, shown);
    }

    // a plot drawn on a 600 x height surface and stretched to the width of its frame (the traces used to end before the right edge)
    private static Grid Stretched(Canvas drawing, double height)
    {
        Viewbox box = new() { Stretch = Stretch.Fill, Child = drawing, Height = height };
        Grid grid = new() { Height = height };
        grid.Children.Add(box);
        return grid;
    }

    private static Border Wave(double[] samples)
    {
        Polyline line = new() { Stroke = Brushes.LightSkyBlue, StrokeThickness = 1 };
        int step = Math.Max(1, samples.Length / 600);
        for (int x = 0; x < 600 && x * step < samples.Length; x++) line.Points.Add(new Point(x, 40 - (38 * samples[x * step])));
        Canvas canvas = new() { Width = 600, Height = 80, Children = { line } };
        return new Border { Child = Stretched(canvas, 80), Margin = new Thickness(0, 6, 0, 0), BorderThickness = new Thickness(1), BorderBrush = Brushes.DimGray };
    }

    // NT9: sixteen steps (sixteenths at the song's tempo) and Play pattern, to hear the voice in a groove (twin of the web step row)
    private WrapPanel StepRow(string voice, DrumVoiceSpec spec)
    {
        if (!patterns.TryGetValue(voice, out bool[]? steps)) patterns[voice] = steps = [.. Enumerable.Range(0, 16).Select(i => i % 4 == 0)];
        WrapPanel row = new() { Margin = new Thickness(0, 6, 0, 0) };
        AutomationProperties.SetName(row, "Step row of " + voice);
        for (int i = 0; i < steps.Length; i++)
        {
            int at = i;
            // a wider gap after every fourth step: the beats of the bar
            ToggleButton step = new() { Content = (i + 1).ToString(CultureInfo.InvariantCulture), IsChecked = steps[i], MinWidth = 28, Margin = new Thickness(0, 0, (i + 1) % 4 == 0 ? 10 : 3, 3) };
            AutomationProperties.SetName(step, $"Step {i + 1} of {voice}");
            step.Click += (_, _) => steps[at] = step.IsChecked == true;
            row.Children.Add(step);
        }

        row.Children.Add(Act("Play pattern", "Plays the voice on the steps that are on (sixteenths at the song tempo); the steps are not saved in the song.", () =>
            PlaySamples(Ample.Audio.Voice.DrumVoice.Pattern(Ample.Audio.Voice.DrumVoice.Render(spec, 127, Rate, 1), steps, song.Parsed?.Project?.Tempo ?? 120, Rate))));
        return row;
    }

    /// <summary>The frequency at a place across the spectrum, 0..1: 20 Hz to 16 kHz on a log scale (the same as the web editor).</summary>
    /// <param name="across">The place, 0..1.</param>
    /// <returns>The frequency in Hz.</returns>
    internal static double SpectrumHz(double across) => 20 * Math.Pow(16000.0 / 20, across);

    /// <summary>The place across the spectrum of a frequency, 0..1 (the ticks).</summary>
    /// <param name="hz">The frequency.</param>
    /// <returns>The place.</returns>
    internal static double SpectrumAcross(double hz) => Math.Log(hz / 20) / Math.Log(16000.0 / 20);

    /// <summary>
    /// The spectrum of one hit (NT9, the same picture as the web editor): a Hann window over the first 4096 frames, 20 Hz to 16 kHz across on a log scale, the level
    /// from 0 dB (top) to -90 dB (bottom).
    /// </summary>
    /// <param name="hit">The hit.</param>
    /// <returns>The points (x 0..600, y 0..90, higher level higher up), for the drawing and for tests.</returns>
    internal static IReadOnlyList<Point> SpectrumPoints(double[] hit)
    {
        const int N = 4096;
        double[] re = new double[N], im = new double[N];
        for (int i = 0; i < N && i < hit.Length; i++) re[i] = hit[i] * (0.5 - (0.5 * Math.Cos(2 * Math.PI * i / N)));
        Fft.Transform(re, im, false);
        List<Point> points = new(600);
        for (int x = 0; x < 600; x++)
        {
            // between two bins the level is interpolated: low down the log scale spreads one bin over many pixels, which drew steps
            double at = Math.Clamp(SpectrumHz(x / 599.0) * N / Rate, 1, (N / 2) - 2), t = at - Math.Floor(at);
            int bin = (int)Math.Floor(at);
            double low = Math.Sqrt((re[bin] * re[bin]) + (im[bin] * im[bin])), high = Math.Sqrt((re[bin + 1] * re[bin + 1]) + (im[bin + 1] * im[bin + 1]));
            double level = ((1 - t) * low) + (t * high);
            double db = 20 * Math.Log10((level / 64) + 1e-9);
            points.Add(new Point(x, Math.Clamp(0 - db, 0, 90)));
        }

        return points;
    }

    // the bottom labels sit inside the 90 px plot with room for the descenders of a 12 px line ("Agjpqy"): 90 - 18
    internal const double LabelTop = 72;

    internal static Border Spectrum(double[] hit, string voice)
    {
        IReadOnlyList<Point> points = SpectrumPoints(hit);
        Polyline line = new() { Stroke = Brushes.LightGreen, StrokeThickness = 1 };
        // a faint fill down to the floor (-90 dB): a quiet part lies on the floor and does not look cut off
        Polygon fill = new() { Fill = new SolidColorBrush(Color.FromArgb(0x30, 0x90, 0xEE, 0x90)) };
        fill.Points.Add(new Point(0, 90));
        foreach (Point p in points)
        {
            line.Points.Add(p);
            fill.Points.Add(p);
        }

        fill.Points.Add(new Point(599, 90));
        Line floor = new() { X1 = 0, X2 = 600, Y1 = 89.5, Y2 = 89.5, Stroke = Brushes.DimGray, StrokeThickness = 0.5 };
        Canvas canvas = new() { Width = 600, Height = 90, Children = { fill, floor } };
        // faint lines at the ticks, as in the web editor
        foreach (double hz in new[] { 100.0, 1000, 10000 })
        {
            double x = 600 * SpectrumAcross(hz);
            canvas.Children.Add(new Line { X1 = x, X2 = x, Y1 = 0, Y2 = 90, Stroke = Brushes.Gray, StrokeThickness = 0.6, Opacity = 0.5 });
        }

        canvas.Children.Add(line);
        Grid plot = Stretched(canvas, 90);
        // the axis: 100 Hz, 1 kHz and 10 kHz across, 0 dB and -90 dB at the left; placed again when the frame changes width
        Canvas labels = new() { IsHitTestVisible = false };
        (double Hz, string Text)[] ticks = [(100, "100 Hz"), (1000, "1 kHz"), (10000, "10 kHz")];
        List<(TextBlock Label, double Across)> placed = [];
        foreach ((double hz, string text) in ticks)
        {
            TextBlock label = new() { Text = text, FontSize = 12, Opacity = 0.9 };
            labels.Children.Add(label);
            placed.Add((label, SpectrumAcross(hz)));
        }

        TextBlock top = new() { Text = "0 dB", FontSize = 12, Opacity = 0.9 }, bottom = new() { Text = "-90 dB", FontSize = 12, Opacity = 0.9 };
        Canvas.SetLeft(top, 3);
        Canvas.SetTop(top, 1);
        Canvas.SetLeft(bottom, 3);
        Canvas.SetTop(bottom, LabelTop);
        labels.Children.Add(top);
        labels.Children.Add(bottom);
        plot.Children.Add(labels);
        plot.SizeChanged += (_, e) =>
        {
            foreach ((TextBlock label, double across) in placed)
            {
                Canvas.SetLeft(label, (e.NewSize.Width * across) + 2);
                Canvas.SetTop(label, LabelTop);
            }
        };
        Border frame = new() { Child = plot, Margin = new Thickness(0, 4, 0, 0), BorderThickness = new Thickness(1), BorderBrush = Brushes.DimGray };
        frame.ToolTip = "Spectrum, 20 Hz to 16 kHz, 0 to -90 dB";
        AutomationProperties.SetName(frame, "Spectrum of " + voice);
        return frame;
    }

    private void Play(DrumVoiceSpec spec) => PlaySamples(Ample.Audio.Voice.DrumVoice.Render(spec, 127, Rate, 1));

    private void PlaySamples(double[] samples16)
    {
        short[] samples = [.. samples16.Select(x => FixedAudio.Clip((int)Math.Round(Math.Clamp(x, -1, 1) * 32767)))];
        playing?.Dispose();
        playing = new MemoryStream(Wav.Encode(samples, Rate));
        player.Play(playing, TimeSpan.Zero);
    }
}
