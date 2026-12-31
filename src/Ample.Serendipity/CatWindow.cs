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
using Ample.Serendipity.Plugins;

namespace Ample.Serendipity;

/// <summary>
/// The window of the built-in cat (a <c>miauw</c> block), made like the Delay Llama window: the cat on its stage (it sings the notes while the block plays), Sing
/// (builds the block, what was built before comes from the cache, and plays it from the place chosen on the strip), the voice, the presets, a pad for meow and
/// resonance, the knobs of the sound, and the strip with the block as built. Every change is one change of the text (Undo works).
/// </summary>
public sealed class CatWindow : Window
{
    private static readonly string[] Knobs = ["attack", "decay", "bend", "vibrato", "vibratoDelay", "speed", "chorus", "noise", "glide", "gain"];

    private readonly SongDocument doc;
    private readonly CatStage stage = new() { Width = 190, Height = 270, Margin = new Thickness(0, 0, 16, 0) };
    private readonly MouthPad pad;
    private readonly LlamaWindow.StripView strip;
    private readonly Button sing = new() { Content = "▶ Sing", Padding = new Thickness(12, 3, 12, 3), MinWidth = 90 };
    private readonly ProgressBar buildBar = new() { Width = 70, Height = 6, Margin = new Thickness(8, 0, 0, 0), Visibility = Visibility.Collapsed };
    private readonly Controls.PathTextBlock status = new()
    {
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(10, 0, 0, 0),
        TextTrimming = TextTrimming.CharacterEllipsis,
        MaxWidth = 260,
    };
    private readonly ComboBox preset = new() { MinWidth = 150 };
    private readonly ComboBox voice = new() { MinWidth = 100 };
    private readonly ComboBox says = new() { MinWidth = 100 };
    private readonly CheckBox poly = new() { Content = "Several notes at once", VerticalAlignment = VerticalAlignment.Center };
    private readonly Dictionary<string, (Slider Slider, TextBlock Value)> knobs = new(StringComparer.Ordinal);
    private readonly Playback.TakePlayer player = new("cat");
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(30) };
    private Stream? stream;
    private CancellationTokenSource? cancel;
    private readonly WaveformRead waveformRead = new();
    private long version;
    private bool filling;
    private IReadOnlyList<SungNote> sung = [];

    /// <summary>Initializes a new instance of the <see cref="CatWindow"/> class.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="block">The miauw block.</param>
    public CatWindow(SongDocument doc, string block)
    {
        this.doc = doc ?? throw new ArgumentNullException(nameof(doc));
        Block = block;
        Title = "Miauw - " + block;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.CanMinimize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Back");
        pad = new MouthPad(this) { Width = 380, Height = 200 };
        strip = new LlamaWindow.StripView(from => { if (player.Loaded) player.Position = TimeSpan.FromSeconds(from); }) { Height = 76, Margin = new Thickness(0, 12, 0, 0) };
        System.Windows.Automation.AutomationProperties.SetName(sing, "Sing");
        sing.Click += (_, _) => { if (cancel is not null || player.Loaded) Stop(); else _ = SingAsync(); };

        InstalledPlugin cat = MiauwPlugin.Description;
        PluginParam Param(string id) => cat.Params.First(p => p.Id == id);
        foreach (string name in Param("voice").Labels ?? []) voice.Items.Add(name);
        foreach (string name in Param("say").Labels ?? []) says.Items.Add(name);
        preset.ItemsSource = new[] { "(none)" }.Concat(cat.Presets.Keys).ToList();
        System.Windows.Automation.AutomationProperties.SetName(preset, "Preset");
        System.Windows.Automation.AutomationProperties.SetName(voice, "Voice");
        System.Windows.Automation.AutomationProperties.SetName(says, "Says");
        preset.ToolTip = "A preset writes its values into the block (one change); (none) takes the cat's lines away";
        says.ToolTip = "A name the cat says instead of meowing";
        preset.SelectionChanged += (_, _) =>
        {
            if (!filling && Node is { } node && preset.SelectedItem is string chosen && MiauwPlugin.PresetChanges(node, chosen) is { Count: > 0 } changes) doc.SetParameters(Block, changes);
        };
        voice.SelectionChanged += (_, _) => { if (!filling && voice.SelectedIndex >= 0) Write("voice", voice.SelectedIndex); };
        says.SelectionChanged += (_, _) => { if (!filling && says.SelectedIndex >= 0) Write("say", says.SelectedIndex); };
        poly.Click += (_, _) => Write("poly", poly.IsChecked == true ? 1 : 0);

        StackPanel bar = Row(sing, buildBar, status);
        StackPanel who = Row(Label("Voice"), voice, Label("Says", 14), says);
        who.Margin = new Thickness(0, 10, 0, 0);
        StackPanel presets = Row(Label("Preset"), preset);
        presets.Margin = new Thickness(0, 8, 0, 10);
        TextBlock padLabel = new() { Text = "Meow and resonance", Margin = new Thickness(0, 0, 0, 4), FontWeight = FontWeights.SemiBold };
        TextBlock hint = new()
        {
            Text = "Click or drag: left to right how strongly the mouth moves (meow), bottom to top how sharp the vowels are (resonance). Written when you let go.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 0),
            MaxWidth = 380
        };
        foreach (TextBlock t in new[] { status, hint, padLabel }) t.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        StackPanel left = new();
        foreach (UIElement e in new UIElement[] { bar, who, presets, padLabel, pad, hint }) left.Children.Add(e);

        StackPanel right = new() { Width = 300, Margin = new Thickness(18, 0, 0, 0) };
        foreach (string id in Knobs) right.Children.Add(Knob(Param(id)));
        poly.SetResourceReference(ForegroundProperty, "Text");
        right.Children.Add(poly);

        StackPanel top = new() { Orientation = Orientation.Horizontal };
        top.Children.Add(stage);
        top.Children.Add(left);
        top.Children.Add(right);
        StackPanel body = new() { Margin = new Thickness(14) };
        body.Children.Add(top);
        body.Children.Add(strip);
        Content = body;
        System.Windows.Automation.AutomationProperties.SetName(this, "Miauw of " + block);
        timer.Tick += (_, _) => Tick();
        doc.Checked += Reload;
        Closed += (_, _) =>
        {
            doc.Checked -= Reload;
            waveformRead.Cancel();
            Stop();
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Z && Keyboard.Modifiers == ModifierKeys.Control) { doc.Undo(); e.Handled = true; }
            else if (e.Key == Key.Y && Keyboard.Modifiers == ModifierKeys.Control) { doc.Redo(); e.Handled = true; }
            else if (e.Key == Key.Escape) { Close(); e.Handled = true; }
        };
        Reload([]);
    }

    /// <summary>Gets the block.</summary>
    public string Block { get; }

    /// <summary>Gets meow and resonance as the pad shows them (0 to 1).</summary>
    public (double Meow, double Resonance) Place { get; private set; } = (0.7, 0.65);

    private BlockNode? Node => doc.Parsed?.Blocks.FirstOrDefault(b => b.Name == Block && b.Type == MiauwPlugin.BlockType);

    private double Tempo => doc.Parsed?.Project?.Tempo is { } t && t > 0 ? t : 120;

    /// <summary>Writes the pad's place as meow and resonance (one change).</summary>
    internal void PadReleased(double meow, double resonance)
    {
        Place = (meow, resonance);
        PluginParam m = MiauwPlugin.Description.Params.First(p => p.Id == "meow"), r = MiauwPlugin.Description.Params.First(p => p.Id == "resonance");
        doc.SetParameters(Block, [("meow", Text(m, meow)), ("resonance", Text(r, resonance))]);
    }

    /// <summary>Moves the dot while the pad is held (nothing is written yet).</summary>
    internal void PadMoved(double meow, double resonance)
    {
        Place = (meow, resonance);
        stage.State = new LlamaState(66, 0.5, meow, 0.8);
    }

    private void Reload(IReadOnlyList<Diagnostic> problems)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(() => Reload(problems)); return; }
        if (Node is not { } node) { Close(); return; }
        InstalledPlugin cat = MiauwPlugin.Description;
        Dictionary<string, double> values;
        try
        {
            values = Ample.Plugins.Standard.PluginValues.Resolve(cat, name => node.Parameters.LastOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') ?? string.Empty);
        }
        catch (AmpleException error)
        {
            Say(error.Message);
            return;
        }

        filling = true;
        voice.SelectedIndex = (int)values["voice"];
        says.SelectedIndex = (int)values["say"];
        poly.IsChecked = values["poly"] >= 0.5;
        preset.SelectedItem = MiauwPlugin.PresetOf(node);
        foreach ((string id, (Slider slider, TextBlock shown)) in knobs)
        {
            slider.Value = values[id];
            shown.Text = Shown(cat.Params.First(p => p.Id == id), values[id]);
        }

        filling = false;
        Place = (values["meow"], values["resonance"]);
        pad.InvalidateVisual();
        sung = LlamaSinger.Notes(doc.Parsed, Block);
        if (!player.Loaded) stage.State = new LlamaState(null);
    }

    private void Write(string id, double value) => doc.SetParameter(Block, id, Text(MiauwPlugin.Description.Params.First(p => p.Id == id), value));

    private static string Text(PluginParam p, double value)
    {
        int decimals = p.Step >= 1 ? 0 : p.Max - p.Min >= 20 ? 1 : 2;
        double snapped = p.Step is { } step ? p.Min + (Math.Round((value - p.Min) / step) * step) : Math.Round(value, decimals + (p.Max - p.Min < 1.5 ? 1 : 0));
        return PluginSchema.Text(p.ToSchema(), Math.Clamp(snapped, p.Min, p.Max));
    }

    private static string Shown(PluginParam p, double value) =>
        value.ToString(p.Step >= 1 ? "0" : "0.###", CultureInfo.InvariantCulture) + (p.Unit is { Length: > 0 } unit ? " " + unit : string.Empty);

    private StackPanel Knob(PluginParam p)
    {
        Slider slider = new() { Minimum = p.Min, Maximum = p.Max, Width = 120, SmallChange = p.Step ?? ((p.Max - p.Min) / 100), LargeChange = (p.Max - p.Min) / 10 };
        if (p.Step is { } step) { slider.TickFrequency = step; slider.IsSnapToTickEnabled = true; }
        TextBlock value = new() { MinWidth = 50, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
        TextBlock title = new() { Text = p.Name, Width = 92, VerticalAlignment = VerticalAlignment.Center, ToolTip = p.Doc };
        title.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        value.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        System.Windows.Automation.AutomationProperties.SetName(slider, p.Name);
        slider.ValueChanged += (_, _) => value.Text = Shown(p, slider.Value);
        void Commit()
        {
            if (filling || Node is not { } node) return;
            string text = Text(p, slider.Value);
            if (string.Equals(node.Parameters.LastOrDefault(x => x.Name == p.Id)?.Value.Trim().Trim('"'), text, StringComparison.Ordinal)) return;
            doc.SetParameter(Block, p.Id, text);   // one change when the knob is let go
        }

        slider.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, _) => Commit()));
        slider.PreviewMouseLeftButtonUp += (_, _) => Dispatcher.BeginInvoke(Commit, DispatcherPriority.Input);
        slider.KeyUp += (_, _) => Commit();
        SongLearn.For(doc, Block)?.Invoke(slider, p.Id, (_, text) => slider.Value = SectionRows.Number(text) ?? slider.Value);
        knobs[p.Id] = (slider, value);
        StackPanel row = Row(title, slider, value);
        row.Margin = new Thickness(0, 0, 0, 8);
        return row;
    }

    private static TextBlock Label(string text, double left = 0)
    {
        TextBlock t = new() { Text = text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(left, 0, 6, 0) };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        return t;
    }

    private static StackPanel Row(params UIElement[] children)
    {
        StackPanel row = new() { Orientation = Orientation.Horizontal };
        foreach (UIElement c in children) row.Children.Add(c);
        return row;
    }

    private void Say(string line) => status.Text = line;

    // ---- Sing ----

    private async Task SingAsync()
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
            Say("Singing " + block + ". Stop ends it.");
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

    private void Tick()
    {
        if (!player.Loaded) { timer.Stop(); return; }
        double at = player.Position.TotalSeconds;
        stage.Seconds = at;
        stage.State = LlamaSinger.StateAt(sung, at * Tempo / 60, null, null);
        strip.At = at;
        if (!player.Playing && at >= player.Length.TotalSeconds - 0.05) Stop();
    }

    /// <summary>Stops singing.</summary>
    public void Stop()
    {
        version++;
        cancel?.Cancel();
        cancel = null;
        timer.Stop();
        player.Stop();
        stream?.Dispose();
        stream = null;
        Stopped();
    }

    private void Stopped()
    {
        buildBar.Visibility = Visibility.Collapsed;
        buildBar.IsIndeterminate = false;
        strip.At = strip.From;
        stage.State = new LlamaState(null);
        sing.Content = "▶ Sing";
    }

    private static T Frozen<T>(T f)
        where T : Freezable
    {
        f.Freeze();
        return f;
    }

    /// <summary>The cat on its stage: a warm glow, and the cat that sings the notes while the block plays.</summary>
    internal sealed class CatStage : FrameworkElement
    {
        private static readonly Brush Glow = Frozen(new RadialGradientBrush(StudioTheme.Argb(0x70, 0xFF, 0x9A, 0x3C), StudioTheme.Argb(0x00, 0xFF, 0x4F, 0xD8)));
        private LlamaState state = new(null);

        public CatStage() => System.Windows.Automation.AutomationProperties.SetName(this, "The cat");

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

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            dc.DrawEllipse(Glow, null, new Point(w / 2, h * 0.55), w * 0.55, h * 0.48);
            PluginAvatar cat = MiauwPlugin.Avatar;
            double scale = Math.Min(w / cat.Width, h / cat.Height) * 0.92;
            Rect box = new((w - (cat.Width * scale)) / 2, h - (cat.Height * scale) - 6, cat.Width * scale, cat.Height * scale);
            cat.Draw(dc, box, state, Seconds);
        }
    }

    /// <summary>The pad of the mouth: meow from left (still) to right (strong), resonance from bottom (soft) to top (sharp vowels); a dot where the block is.</summary>
    internal sealed class MouthPad : FrameworkElement
    {
        private static readonly Brush Back = Frozen(new LinearGradientBrush(StudioTheme.Rgb(0x25, 0x25, 0x26), StudioTheme.Rgb(0x2D, 0x2D, 0x30), 90));
        private static readonly Brush TextBrush = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x9D, 0x9D, 0x9D)));
        private static readonly Brush Dot = Frozen(new SolidColorBrush(StudioTheme.Rgb(0xF1, 0xF1, 0xF1)));
        private static readonly Pen Edge = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x3F, 0x3F, 0x46)), 1));
        private static readonly Pen Grid = Frozen(new Pen(new SolidColorBrush(StudioTheme.Argb(0x40, 0x9D, 0x9D, 0x9D)), 1));
        private static readonly Typeface Face = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        private readonly CatWindow owner;
        private bool dragging;

        public MouthPad(CatWindow owner)
        {
            this.owner = owner;
            Focusable = true;
            System.Windows.Automation.AutomationProperties.SetName(this, "Meow (left to right) and resonance (bottom to top)");
        }

        protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new DrawnViewPeer(this, "CatPad");

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight, dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            dc.DrawRoundedRectangle(Back, Edge, new Rect(0, 0, w, h), 10, 10);
            for (int i = 0; i <= 4; i++)
            {
                double x = 8 + (i / 4.0 * (w - 16)), y = 8 + (i / 4.0 * (h - 16));
                dc.DrawLine(Grid, new Point(x, 18), new Point(x, h - 4));
                dc.DrawLine(Grid, new Point(4, y), new Point(w - 4, y));
            }

            void Say(string text, double x, double y) => dc.DrawText(new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 11, TextBrush, dpi), new Point(x, y));
            Say("still", 8, 2);
            FormattedText strong = new("meow →", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 11, TextBrush, dpi);
            dc.DrawText(strong, new Point(w - strong.Width - 8, 2));
            Say("resonance ↑", 8, h - 18);
            dc.DrawEllipse(Dot, null, At(owner.Place.Meow, owner.Place.Resonance), 8, 8);
        }

        private Point At(double meow, double resonance) => new(8 + (meow * (ActualWidth - 16)), 8 + ((1 - resonance) * (ActualHeight - 16)));

        private (double Meow, double Resonance) PlaceOf(Point p) =>
            (Math.Clamp((p.X - 8) / Math.Max(1, ActualWidth - 16), 0, 1), Math.Clamp(1 - ((p.Y - 8) / Math.Max(1, ActualHeight - 16)), 0, 1));

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            Focus();
            dragging = true;
            CaptureMouse();
            (double m, double r) = PlaceOf(e.GetPosition(this));
            owner.PadMoved(m, r);
            InvalidateVisual();
            e.Handled = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!dragging) return;
            (double m, double r) = PlaceOf(e.GetPosition(this));
            owner.PadMoved(m, r);
            InvalidateVisual();
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (!dragging) return;
            dragging = false;
            ReleaseMouseCapture();
            (double m, double r) = PlaceOf(e.GetPosition(this));
            owner.PadReleased(m, r);
            InvalidateVisual();
        }
    }
}
