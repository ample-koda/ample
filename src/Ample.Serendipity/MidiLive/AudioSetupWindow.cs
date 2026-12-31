using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Ample.Audio.Streaming;
using Ample.Serendipity.Controls;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.MidiLive;

/// <summary>What the Audio Setup window works on.</summary>
/// <param name="Settings">The settings; its choices are the rows of the settings window (<see cref="SettingsCatalog"/>), so both show the same values.</param>
/// <param name="Apply">Called after a change: hands the settings to the output and saves them.</param>
/// <param name="Output">The output.</param>
/// <param name="Live">The live sounds, or null.</param>
public sealed record AudioSetupHost(StudioSettings Settings, Action Apply, StudioAudioOutput Output, LiveInstruments? Live = null)
{
    /// <summary>Gets what plays and records the clicks; null for the devices of the machine.</summary>
    public ILoopbackMachine? Loopback { get; init; }

    /// <summary>Gets a value indicating whether the Studio has Perform, whose decks the headphone cue is for.</summary>
    public bool HasPerform { get; init; } = Experimental.Perform;

    /// <summary>Gets the output devices (id and name); null for those of the machine. Called off the window's thread.</summary>
    public Func<IReadOnlyList<(string Id, string Name)>>? Devices { get; init; }

    /// <summary>Gets the id of the device the output really is (the default one worked out); null asks the machine. Called off the window's thread.</summary>
    public Func<string>? Master { get; init; }

    /// <summary>Gets the rate of the chosen device; null asks the machine. Called off the window's thread.</summary>
    public Func<int>? Rate { get; init; }
}

/// <summary>
/// The audio output of the Studio (the design contract of M25, section 8), as the way from a key to the sound: effects, buffer, output, each with what it costs and how
/// that is known, and under them the settings of the chosen step. The round trip, measured with a cable, stands beside them: it is no part of the total.
/// </summary>
public sealed class AudioSetupWindow : Window
{
    private static readonly TimeSpan UndoTime = TimeSpan.FromSeconds(8);

    private readonly AudioSetupHost host;
    private readonly ComboBox device = new() { MinWidth = 240, MaxWidth = 420 };
    private readonly SegmentedChoice mode;
    private readonly SegmentedChoice buffer;
    private readonly TextBlock bufferNormal = NeonParts.Label("Normal mode has buffers of 40 ms", "Muted");
    private const string RateUnknown = "Of the device, known while it plays";
    private readonly TextBlock rate = NeonParts.Label(RateUnknown);
    private readonly SegmentedChoice effects;
    private readonly SegmentedChoice pluginDelay;
    private readonly ComboBox cue = new() { MinWidth = 240, MaxWidth = 420 };
    private readonly ComboBox input = new() { MinWidth = 240, MaxWidth = 420 };
    private readonly InlineMessage deviceSays = new(), cueSays = new(), modeSays = new(), guideSays = new(), done = new();
    private readonly TextBlock title = NeonParts.Label(string.Empty, "Text", 18, bold: true), about = NeonParts.Label(string.Empty, "Muted", 11);
    private readonly SegmentedChoice presets = new("Settings in one go", [.. Presets.Select(p => new Segment(p.Name, p.Tip))], -1);
    private readonly SignalPath path = new(PathPart.Buffer);
    private readonly ShareBar share = new() { Margin = new Thickness(0, 6, 0, 0) };
    private readonly StackPanel[] details = [new(), new(), new(), new()];   // by PathPart
    private readonly TextBlock modeText = NeonParts.Label(string.Empty, "Muted", 11);
    private readonly TextBlock effectsNow = NeonParts.Label(string.Empty), bufferNow = NeonParts.Label(string.Empty), outputNow = NeonParts.Label(string.Empty);
    private readonly TextBlock dropouts = NeonParts.Label(string.Empty);
    private readonly TextBlock threadNow = NeonParts.Label("-");
    private readonly TextBlock last = NeonParts.Label(string.Empty, "Muted", 11);
    private readonly TextBlock waiting = NeonParts.Label("-");
    private readonly StateButton measure = new("Measure with a cable…", StateGlyph.None) { IsPrimary = true };
    private readonly StackPanel guidePanel = new() { Margin = new Thickness(0, 4, 0, 4), Visibility = Visibility.Collapsed };
    private readonly TextBlock guideHead = NeonParts.Label(string.Empty, "Text", 12, bold: true), guideText = NeonParts.Label(string.Empty);
    private readonly ProgressBar guideBar = new() { Height = 4, Maximum = LoopbackTest.Clicks, Margin = new Thickness(0, 4, 0, 4) };
    private readonly StateButton guideNext = new(string.Empty, StateGlyph.None) { IsPrimary = true, Margin = new Thickness(0, 0, 4, 0) };
    private readonly Button guideStop = NeonParts.Small(string.Empty, string.Empty, string.Empty);
    private readonly LoopbackGuide guide;
    private FieldRow? inputRow;
    private readonly DispatcherTimer refresh = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly SettingItem deviceItem = Row("Output device");
    private SettingItem? cueItem;   // null in a Studio without Perform: its settings have no such row
    private readonly SettingItem modeItem = Row("Live buffers"), bufferItem = Row("Live buffer size"), effectsItem = Row("Effects while playing"), delayItem = Row("Plugin delay on the keys");
    private IReadOnlyList<(string Id, string Name)> devices = [];
    private PlaybackChoices? before;   // what Undo of a preset puts back
    private string presetSaid = string.Empty;
    private bool known;   // the devices were listed once
    private string master = string.Empty;
    private GuideStep shownStep;
    private bool filling;
    private bool closed;
    private int ticks;

    /// <summary>Initializes a new instance of the <see cref="AudioSetupWindow"/> class.</summary>
    /// <param name="host">What it works on.</param>
    public AudioSetupWindow(AudioSetupHost host)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        guide = new LoopbackGuide(host.Loopback ?? new LoopbackMachine(host.Output));
        Title = "Audio Setup";
        (Width, Height, MinWidth, MinHeight) = (620, 560, 480, 360);
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        AutomationProperties.SetName(this, Title);

        mode = new SegmentedChoice("Mode", [.. LiveLatencyChoices.Labels.Select(l => new Segment(l.Label, ModeWords(l.Value)))], -1);
        effects = new SegmentedChoice("Effects while playing", [.. LiveEffectChoices.Labels.Select(l => new Segment(l.Label))], -1);
        pluginDelay = new SegmentedChoice("Plugin delay", [.. PluginDelayChoices.Labels.Select(l => new Segment(l.Label))], -1);
        buffer = new SegmentedChoice("Buffer", [.. bufferItem.Choices!().Select(c => new Segment(c.Label, BufferTip))], -1);
        device.SelectionChanged += (_, _) => Chosen(deviceItem, device.SelectedIndex, DeviceIds());
        cue.SelectionChanged += (_, _) => ChooseCue();
        input.SelectionChanged += (_, _) => ChooseInput();
        mode.Chosen += at => Chosen(modeItem, at, Values(modeItem));
        buffer.Chosen += at => Chosen(bufferItem, at, Values(bufferItem));
        effects.Chosen += at => Chosen(effectsItem, at, Values(effectsItem));
        pluginDelay.Chosen += at => Chosen(delayItem, at, Values(delayItem));
        presets.Chosen += at => UsePreset(Presets[at]);
        path.Changed += Open;
        device.DropDownOpened += (_, _) => _ = ListDevicesAsync();   // fire-and-forget-ok: it only fills the list and catches what the machine throws

        BuildEffects();
        BuildBuffer();
        BuildOutput();
        BuildGuide();
        Grid inside = new();
        foreach (StackPanel part in details) inside.Children.Add(part);
        Border under = new() { Child = inside, Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 10, 0, 8), MinHeight = 232 };   // the window keeps its shape
        under.SetResourceReference(Border.BackgroundProperty, "Panel");
        StackPanel body = new() { Margin = new Thickness(12) };
        body.Children.Add(Head());
        body.Children.Add(about);
        body.Children.Add(path);
        body.Children.Add(share);
        body.Children.Add(under);
        body.Children.Add(Foot());
        path.Margin = new Thickness(0, 10, 0, 0);
        foreach (TextBlock text in new[] { title, about, last, guideText, dropouts, waiting, modeText, bufferNormal, effectsNow, bufferNow, outputNow, threadNow })
        {
            (text.TextWrapping, text.TextTrimming) = (TextWrapping.Wrap, TextTrimming.None);
        }

        Content = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        ShowDetails();

        PreviewKeyDown += Escaped;
        refresh.Tick += (_, _) => Tick();
        Loaded += (_, _) =>
        {
            refresh.Start();
            _ = ListDevicesAsync();   // fire-and-forget-ok: it only fills the list and catches what the machine throws
        };
        Closed += (_, _) =>
        {
            closed = true;
            refresh.Stop();
            guide.Stop();   // no click after the window is gone
        };
        Refresh();
    }

    /// <summary>Gets the guide of the measurement.</summary>
    public LoopbackGuide Guide => guide;

    /// <summary>Gets the steps and what they show.</summary>
    public SignalPath Path => path;

    /// <summary>Opens the settings of a step.</summary>
    /// <param name="part">The step.</param>
    public void ShowStep(PathPart part)
    {
        path.Choose(part);
        Open(part);
    }

    /// <summary>Gets the head: the total from key to sound.</summary>
    public string Total => title.Text;

    /// <summary>Gets the figures: what, how much, how it is known.</summary>
    public IReadOnlyList<(string Label, string Value, string How)> Figures { get; private set; } = [];

    /// <summary>Gets the line of the audio thread.</summary>
    public string AudioThread => threadNow.Text;

    /// <summary>Gets the dropouts line.</summary>
    public string Dropouts => dropouts.Text;

    /// <summary>Gets what is said about the device, the mode and the last act, empty when nothing is.</summary>
    public (string Device, string Mode, string Done) Says => (deviceSays.Text, modeSays.Text, done.Text);

    /// <summary>What the automatic fallback says, or null when there was none.</summary>
    /// <param name="report">The report of the output.</param>
    /// <returns>The text.</returns>
    public static string? FallbackText(OutputLatencyReport report)
    {
        if (report.StepsBack == 0) return null;
        string share = report.Share switch { OutputShare.Safe => "normal", OutputShare.Exclusive => "exclusive", _ => "small" };   // the names of the modes
        string uses = string.Create(CultureInfo.InvariantCulture, $"Uses {share} buffers of {report.PeriodMs:0.#} ms");
        return report.AfterDropouts ? uses + " after dropouts." : "The device refused what was asked. " + uses + ". Choose a bigger buffer or another mode.";
    }

    /// <summary>Shows the settings and the output as they are now.</summary>
    public void Refresh()
    {
        PlaybackSettings playback = host.Settings.Playback;
        filling = true;
        try
        {
            mode.SelectedIndex = Values(modeItem).IndexOf(playback.LiveLatency);
            effects.SelectedIndex = Values(effectsItem).IndexOf(playback.LiveEffects);
            pluginDelay.SelectedIndex = Values(delayItem).IndexOf(playback.PluginDelay);
            buffer.SelectedIndex = Values(bufferItem).IndexOf((string)bufferItem.Get(host.Settings));
            bool normal = playback.LiveLatency == LiveLatencyChoices.Safe;
            buffer.Visibility = normal ? Visibility.Collapsed : Visibility.Visible;
            bufferNormal.Visibility = normal ? Visibility.Visible : Visibility.Collapsed;
            modeText.Text = ModeWords(playback.LiveLatency);
            presets.SelectedIndex = Array.FindIndex(Presets, p => p.IsOn(PlaybackChoices.Of(playback)));
            ShowDevice(playback.OutputDeviceId);
            ShowCue(playback.CueDeviceId);
        }
        finally
        {
            filling = false;
        }

        LiveEffectsReport heard = host.Live?.EffectsOf(LiveTarget.Melody) ?? new LiveEffectsReport(string.Empty, playback.LiveEffects, [], 0, 0);
        effects.ToolTip = heard.Tip;
        ShowOutput();
        ShowGuide();
    }

    /// <summary>The line for AMPLE Metrics, or null while nothing is played live: there are no numbers then.</summary>
    /// <returns>The line.</returns>
    public string? MetricsLine()
    {
        if (host.Output.Now is not { Live: true } open) return null;
        PlaybackSettings p = host.Settings.Playback;
        return AudioMetrics.Line(open, NowFigures(open.Latency), p.LastLoopback, p.LiveLatency, DateTimeOffset.UtcNow, PluginLiveCounts.Now);
    }

    /// <summary>Lists the devices again, off the window's thread.</summary>
    /// <returns>Done when they are shown.</returns>
    public async Task ListDevicesAsync()
    {
        (IReadOnlyList<(string, string)> Found, string Master, int Rate) now = await Task.Run(() => (
            (host.Devices ?? AudioDevices.List)(),
            (host.Master ?? MasterOf)(),
            host.Rate?.Invoke() ?? (host.Output.SampleRate is > 0 and var open ? open : host.Output.ProbeFormat().Rate))).ConfigureAwait(true);
        if (closed) return;
        (devices, master) = (now.Found, now.Master);
        known = true;
        rate.Text = devices.Count == 0 ? RateUnknown : now.Rate.ToString(CultureInfo.InvariantCulture) + " Hz (of the device)";
        Refresh();
    }

    private const string BufferTip = "The smallest buffer that is asked for; the device can take a bigger one";

    private static string ModeWords(string value) => value switch
    {
        LiveLatencyChoices.Exclusive => "The smallest buffers. Other programs have no sound on this device.",
        LiveLatencyChoices.Safe => "The buffers of plain playback, 40 ms. For a PC that is too slow for the others.",
        _ => "Recommended. Other programs keep their sound.",
    };

    /// <summary>The choices a preset makes, and that Undo puts back.</summary>
    private sealed record PlaybackChoices(string Mode, int Buffer, string Effects, string Delay)
    {
        public static PlaybackChoices Of(PlaybackSettings p) => new(p.LiveLatency, p.LiveBufferMs, p.LiveEffects, p.PluginDelay);

        public void PutIn(PlaybackSettings p) => (p.LiveLatency, p.LiveBufferMs, p.LiveEffects, p.PluginDelay) = (Mode, Buffer, Effects, Delay);
    }

    private sealed record Preset(string Name, string Tip, string Said, PlaybackChoices Choices)
    {
        // normal mode has one size, so the size that is kept for the other modes does not count
        public bool IsOn(PlaybackChoices now) => now == Choices || (now.Mode == LiveLatencyChoices.Safe && now with { Buffer = Choices.Buffer } == Choices);
    }

    private static readonly Preset[] Presets =
    [
        new("Fastest", "Exclusive, the smallest buffers, no effects, short plugin delay. The output stays.", "Fastest is on. Other programs have no sound on this device.",
            new(LiveLatencyChoices.Exclusive, 0, LiveEffectChoices.Off, PluginDelayChoices.Short)),
        new("Recommended", "Small buffers, the smallest size, fast effects only. The output stays.", "Recommended settings are on.", PlaybackChoices.Of(new PlaybackSettings())),
        new("Safe", "Normal buffers of 40 ms with every effect. The output stays.", "Safe is on. Buffers of 40 ms, with every effect.",
            new(LiveLatencyChoices.Safe, 0, LiveEffectChoices.All, PluginDelayChoices.Normal)),
    ];

    private static SettingItem Row(string title) => SettingsCatalog.Items.Single(i => i.Title == title);

    private const double LabelWidth = 124;   // "Waits in the device" is the longest: every control starts at one line

    private static FieldRow Line(string label, UIElement control, string? tip = null)
    {
        FieldRow row = new(label, control, tip);
        ((FrameworkElement)row.Children[0]).MinWidth = LabelWidth;
        return row;
    }

    private string MasterOf()
    {
        if (host.Output.OpenDeviceId is { Length: > 0 } open) return open;
        try
        {
            using NAudio.CoreAudioApi.MMDevice given = AudioDevices.Open(host.Settings.Playback.OutputDeviceId);
            return given.ID;
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
            return string.Empty;
        }
    }

    // the same names and ids as the settings row; a cue that is gone keeps its line
    private List<string> CueIds()
    {
        List<string> ids = [string.Empty, .. devices.Select(d => d.Id)];
        string chosen = host.Settings.Playback.CueDeviceId;
        if (!ids.Contains(chosen)) ids.Add(chosen);
        return ids;
    }

    private void ShowCue(string id)
    {
        if (cueItem is null || cue.IsDropDownOpen) return;
        List<string> ids = CueIds();
        string[] names = [.. ids.Select(i => i.Length == 0 ? "Off" : devices.FirstOrDefault(d => d.Id == i).Name ?? NotListed)];
        if (!cue.Items.Cast<string>().SequenceEqual(names))
        {
            cue.Items.Clear();
            foreach (string name in names) cue.Items.Add(name);
        }

        cue.SelectedIndex = ids.IndexOf(id);
        if (id.Length > 0 && string.Equals(id, master, StringComparison.OrdinalIgnoreCase)) Say(cueSays, MessageKind.Warning, SameDevice);
        else if (cueSays.Kind == MessageKind.Warning) cueSays.Clear();
    }

    private const string SameDevice = "The headphone cue is on the output itself, so the audience would hear it. Choose another device.";

    // the device of the output is refused: the choice of before stays
    private void ChooseCue()
    {
        if (filling || cueItem is null || cue.SelectedIndex < 0) return;
        List<string> ids = CueIds();
        string wanted = ids[Math.Min(cue.SelectedIndex, ids.Count - 1)];
        cueSays.Clear();
        if (wanted.Length > 0 && string.Equals(wanted, master, StringComparison.OrdinalIgnoreCase))
        {
            cueSays.Show(MessageKind.Error, SameDevice, until: UndoTime);
            Refresh();
            return;
        }

        Chosen(cueItem, cue.SelectedIndex, ids);
    }

    private void ChooseInput()
    {
        if (!filling && input.SelectedIndex >= 0 && input.SelectedIndex < guide.Inputs.Count) guide.UseInput(guide.Inputs[input.SelectedIndex].Id);
    }

    private static List<string> Values(SettingItem item) => [.. item.Choices!().Select(c => c.Value)];

    private static string At(DateTimeOffset time) => time.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture);

    // the default, the devices of now and, when the chosen one is not there, a line for it
    private List<string> DeviceIds()
    {
        List<string> ids = [AudioDevices.Default, .. devices.Select(d => d.Id)];
        if (Unlisted() is { } other) ids.Add(other);
        return ids;
    }

    // the chosen device that has no line of its own: it is gone, or the list is not there yet
    private string? Unlisted() => host.Settings.Playback.OutputDeviceId is { Length: > 0 } id && !devices.Any(d => d.Id == id) ? id : null;

    private string? Gone() => known ? Unlisted() : null;

    private string NotListed => known ? "Chosen device (not connected)" : "Chosen device";

    private void ShowDevice(string id)
    {
        string first = known && devices.Count == 0 ? "No audio output" : "Default device of Windows";
        string[] names = [first, .. devices.Select(d => d.Name), .. Unlisted() is null ? Array.Empty<string>() : [NotListed]];
        if (!device.IsDropDownOpen && !device.Items.Cast<string>().SequenceEqual(names))
        {
            device.Items.Clear();
            foreach (string name in names) device.Items.Add(name);
        }

        if (!device.IsDropDownOpen) device.SelectedIndex = DeviceIds().IndexOf(id);
        if (!known) return;
        if (devices.Count == 0) Say(deviceSays, MessageKind.Error, "No audio output. Connect one or switch one on in the sound settings of Windows.");
        else if (Gone() is not null) Say(deviceSays, MessageKind.Warning, "The chosen output is not connected. The default device of Windows plays until it is back.");
        else if (host.Output.DeviceWaits) Say(deviceSays, MessageKind.Info, "What plays now goes on where it started. The new output is used after it stops.");
        else deviceSays.Clear();
    }

    // the same text again is no news: a screen reader would read it twice a second
    private static void Say(InlineMessage at, MessageKind kind, string text, string? action = null, Action? run = null)
    {
        if (at.Text != text) at.Show(kind, text, action, run);
    }

    private IReadOnlyList<LatencyFigure> NowFigures(OutputLatencyReport? report)
    {
        double? Delay(LiveTarget target) => host.Live is { } live && live.SoundOf(target).Length > 0 ? live.DelayOf(target) : null;
        return LatencyFigure.Of(report, Delay(LiveTarget.Melody), Delay(LiveTarget.Drums));
    }

    private void ShowOutput()
    {
        OpenOutput? open = host.Output.Now;   // read once: every part of the window shows the same moment
        OutputLatencyReport? report = open is { Live: true } ? open.Latency : null;
        IReadOnlyList<LatencyFigure> figures = NowFigures(report);
        Figures = [.. figures.Select(f => (f.Label, f.Value, f.How))];
        ShowTotal(figures);
        waiting.Text = report is { } r ? string.Create(CultureInfo.InvariantCulture, $"{r.QueueMs:0.0} ms, estimated") : "-";
        dropouts.Text = report is not { } now ? "- (counted while you play live)"
            : now.Since is { } since ? string.Create(CultureInfo.InvariantCulture, $"{now.Missed} since {At(since)}") : now.Missed.ToString(CultureInfo.InvariantCulture);
        threadNow.Text = open is { Thread: not AudioThreadState.None } ? AudioThreadRaise.Words(open.Thread) : "-";
        string? fallback = report is { } back ? FallbackText(back) : null;
        if (fallback is not null) Say(modeSays, MessageKind.Warning, fallback, report!.Value.AfterDropouts ? "Try the chosen buffers again" : null, BackToSmall);
        else if (open is { BuffersWait: true }) Say(modeSays, MessageKind.Info, "What plays now keeps its buffers. The buffers for live playing come when it stops.");
        else modeSays.Clear();
        LoopbackComparison? compared = host.Settings.Playback.LastLoopback is { } note ? LoopbackComparison.Of(note, open) : null;
        ShowLast(compared);
        ShowSteps(figures, fallback is null ? null : report!.Value.AfterDropouts ? "After dropouts" : "Refused", open, compared);
    }

    // one number at the head: that of the keys, or of the pads when only they have a sound
    private void ShowTotal(IReadOnlyList<LatencyFigure> figures)
    {
        LatencyFigure? keys = figures.FirstOrDefault(f => f.Id == "total-keys"), pads = figures.FirstOrDefault(f => f.Id == "total-pads");
        LatencyFigure total = keys ?? pads!;
        string from = keys is null ? "From pad to sound" : "From key to sound";
        title.Text = total.Ms is null ? from : from + ": " + Brief(total);
        string both = keys is not null && pads is not null ? "On the pads: " + Brief(pads) + ". " : string.Empty;
        about.Text = total.Ms is null ? "Play a key to see the numbers."
            : both + char.ToUpperInvariant(total.How[0]) + total.How[1..] + ". The way from the keyboard to the PC is not in it.";
    }

    private void ShowSteps(IReadOnlyList<LatencyFigure> figures, string? stepBack, OpenOutput? open, LoopbackComparison? compared)
    {
        LatencyFigure Of(string id) => figures.First(f => f.Id == id);
        LatencyFigure[] delays = [.. figures.Where(f => f.Id.StartsWith("effects", StringComparison.Ordinal))];
        LatencyFigure wait = Of("buffer"), output = Of("output");
        PlaybackSettings p = host.Settings.Playback;
        effectsNow.Text = string.Join('\n', delays.Select(f => f.Ms is null ? Full(f) : $"{Full(f)} ({(f.Id == "effects-pads" ? "pads" : "keys")})"));
        bufferNow.Text = Full(wait);
        outputNow.Text = Full(output);
        path.Show(PathPart.Effects, new(
            Brief(delays[0]), delays[0].Word, delays[0].How,
            p.LiveEffects switch { LiveEffectChoices.All => "All effects", LiveEffectChoices.Off => "None", _ => "Fast only" }));
        path.Show(PathPart.Buffer, new(
            Brief(wait), wait.Word, wait.How, stepBack ?? (open is { BuffersWait: true } ? "Waits" : LiveLatencyChoices.Labels.First(l => l.Value == LiveLatencyChoices.Known(p.LiveLatency)).Label),
            stepBack is not null, Said(modeSays)));
        string? wrong = known && devices.Count == 0 ? "No output" : Gone() is not null ? "Not connected" : cueSays.Text.Length > 0 ? "Check the cue" : null;
        path.Show(PathPart.Output, new(
            Brief(output), output.Word, output.How, wrong ?? (open is { DeviceWaits: true } ? "Waits" : p.OutputDeviceId.Length > 0 ? "Chosen" : "Default"),
            wrong is not null, Said(deviceSays) ?? Said(cueSays)));
        path.Show(PathPart.RoundTrip, p.LastLoopback is { } note && compared is not null
            ? new(Ms(note.RoundTripMs), "measured", "measured", compared.Label, Tip: last.Text)
            : new("-", string.Empty, "not measured", "Not measured"));
        share.Show(delays[0].Ms, wait.Ms, output.Ms);
    }

    private static string? Said(InlineMessage at) => at.Text.Length > 0 ? at.Text : null;

    private static string Ms(double ms) => ms.ToString("0.#", CultureInfo.InvariantCulture) + " ms";

    // on a step and at the head there is no room for a digit that says nothing
    private static string Brief(LatencyFigure f) => f.Ms is { } ms && f.Missing.Length == 0 ? Ms(ms) : f.Value;

    private static string Full(LatencyFigure f) => f.Ms is null ? char.ToUpperInvariant(f.How[0]) + f.How[1..] : $"{f.Value}, {f.How}";

    private void ShowLast(LoopbackComparison? compared)
    {
        if (host.Settings.Playback.LastLoopback is not { } note || compared is null)
        {
            last.Text = "Not measured. A cable from an output to an input measures the way out and back in.";
            return;
        }

        last.Text = string.Create(CultureInfo.InvariantCulture, $"Last: {note.RoundTripMs:0.0} ms round trip (measured), {note.At.ToLocalTime():yyyy-MM-dd HH:mm}") + compared.Suffix;
    }

    private void BackToSmall()
    {
        host.Output.BackToSmallBuffers();
        Refresh();
    }

    private void Chosen(SettingItem item, int at, IReadOnlyList<string> values)
    {
        if (filling || at < 0 || at >= values.Count || (string)item.Get(host.Settings) == values[at]) return;
        item.Set(host.Settings, values[at]);
        host.Settings.Playback.Normalize();
        host.Apply();
        if (Said(done) == presetSaid) done.Clear();   // its Undo would take this choice back too
        Refresh();
    }

    private void UsePreset(Preset preset)
    {
        PlaybackSettings p = host.Settings.Playback;
        if (before is null || Said(done) != presetSaid) before = PlaybackChoices.Of(p);   // from one preset to the next, Undo still goes to the person's own settings
        PlaybackChoices was = before;
        void Use(PlaybackChoices to)
        {
            to.PutIn(p);
            host.Apply();
            Refresh();
        }

        Use(preset.Choices);
        presetSaid = preset.Said;
        done.Show(MessageKind.Done, preset.Said, "Undo", () => Use(was), UndoTime);
    }

    private void Open(PathPart part)
    {
        if (part != PathPart.RoundTrip && guide.Step == GuideStep.Measuring) guide.Stop();   // no clicks without their Stop button in view
        ShowDetails();
    }

    private void ShowDetails()
    {
        for (int i = 0; i < details.Length; i++) details[i].Visibility = i == (int)path.Chosen ? Visibility.Visible : Visibility.Collapsed;
    }

    private static TextBlock Under(TextBlock text)
    {
        text.Margin = new Thickness(LabelWidth + 8, 0, 0, 4);
        (text.TextWrapping, text.TextTrimming) = (TextWrapping.Wrap, TextTrimming.None);
        return text;
    }

    private void Add(PathPart part, params UIElement[] rows)
    {
        foreach (UIElement row in rows) details[(int)part].Children.Add(row);
    }

    private void BuildEffects() => Add(
        PathPart.Effects,
        Line("Effects", effects),
        Under(NeonParts.Label("Only for what you play live. The song and an export keep every effect.", "Muted", 11)),
        Line("Plugin delay", pluginDelay, "Of a plugin on the keys. Short has more risk of gaps."),
        Line("Now", effectsNow));

    private void BuildBuffer()
    {
        Grid size = new();
        size.Children.Add(buffer);
        size.Children.Add(bufferNormal);
        Add(
            PathPart.Buffer,
            modeSays,
            Line("Mode", mode),
            Under(modeText),
            Line("Buffer", size, BufferTip),
            Line("Now", bufferNow),
            Line("Dropouts", dropouts, "Buffers that came too late since you started to play live"),
            Line("Waits in the device", waiting, "The size of its queue. A note can wait shorter."));
    }

    private void BuildOutput()
    {
        Add(PathPart.Output, deviceSays, Line("Output", device, "The device the Studio plays on"));
        if (host.HasPerform)
        {
            cueItem = Row("Headphone cue device");
            Add(PathPart.Output, Line("Headphone cue", cue, "Where Perform plays the next song for you alone"), cueSays);
        }

        Add(PathPart.Output, Line("Sample rate", rate, "Set in the sound settings of Windows"), Line("Now", outputNow), Line("Audio thread", threadNow));
    }

    // the presets stand beside the total, and under it in a narrow window
    private Grid Head()
    {
        Grid head = new();
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        head.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level1);
        presets.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(title);
        head.Children.Add(presets);
        void Place(bool narrow)
        {
            Grid.SetColumnSpan(title, narrow ? 2 : 1);
            Grid.SetColumn(presets, narrow ? 0 : 1);
            Grid.SetRow(presets, narrow ? 1 : 0);
            presets.Margin = narrow ? new Thickness(0, 6, 0, 6) : new Thickness(8, 0, 0, 0);
        }

        Place(narrow: true);
        head.SizeChanged += (_, e) => Place(e.NewSize.Width < 540);
        return head;
    }

    private DockPanel Foot()
    {
        Button copy = NeonParts.Small("Copy the numbers", "Copy the numbers", "The numbers as one line of text, with the device as a code and without names");
        copy.Margin = new Thickness(8, 4, 0, 4);
        copy.VerticalAlignment = VerticalAlignment.Top;
        copy.Click += (_, _) => Copy();
        DockPanel foot = new();
        DockPanel.SetDock(copy, Dock.Right);
        foot.Children.Add(copy);
        foot.Children.Add(done);
        return foot;
    }

    private void Copy()
    {
        if (MetricsLine() is not { } line)
        {
            done.Show(MessageKind.Info, "No numbers yet. Play a key, then copy.", until: UndoTime);
            return;
        }

        try
        {
            Clipboard.SetText(line);
            done.Show(MessageKind.Done, "Copied.", until: UndoTime);
        }
        catch (COMException)
        {
            done.Show(MessageKind.Error, "The clipboard is in use by another program. Copy again.", until: UndoTime);
        }
    }

    private void Tick()
    {
        Refresh();
        if (++ticks % 10 == 0 && !device.IsDropDownOpen && !cue.IsDropDownOpen) _ = ListDevicesAsync();   // fire-and-forget-ok: every 5 s; it only fills the list
    }

    private void Escaped(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || device.IsDropDownOpen || cue.IsDropDownOpen || input.IsDropDownOpen) return;
        e.Handled = true;
        if (guide.Step != GuideStep.Closed && path.Chosen == PathPart.RoundTrip) guide.Stop();   // Esc is for what is in view
        else Close();
    }

    private void BuildGuide()
    {
        AutomationProperties.SetName(guidePanel, "Measure with a cable");
        AutomationProperties.SetLiveSetting(guideText, AutomationLiveSetting.Polite);
        AutomationProperties.SetName(guideBar, "Clicks");
        guideText.Margin = new Thickness(0, 4, 0, 4);
        guideText.ToolTip = LoopbackGuide.LevelsText;
        StackPanel acts = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 8) };
        acts.Children.Add(guideNext);
        acts.Children.Add(guideStop);
        guidePanel.Children.Add(guideHead);
        guidePanel.Children.Add(guideText);
        guidePanel.Children.Add(guideSays);
        inputRow = Line("Input", input, "The input the cable goes to");
        guidePanel.Children.Add(inputRow);
        guidePanel.Children.Add(guideBar);
        guidePanel.Children.Add(acts);
        Add(PathPart.RoundTrip, last, guidePanel, measure);
        (measure.HorizontalAlignment, measure.Margin, last.Margin) = (HorizontalAlignment.Left, new Thickness(0, 4, 0, 4), new Thickness(0, 4, 0, 4));
        measure.Click += async (_, _) => await guide.OpenAsync();
        guideNext.Click += async (_, _) =>
        {
            if (guide.Step == GuideStep.Result) UseForRecordings();
            else await guide.NextAsync();
        };
        guideStop.Click += (_, _) => guide.Stop();
        guide.Changed += ShowGuide;
        guide.Measured += Keep;
    }

    private void ShowGuide()
    {
        GuideStep step = guide.Step;
        guidePanel.Visibility = step == GuideStep.Closed ? Visibility.Collapsed : Visibility.Visible;
        measure.Visibility = step == GuideStep.Closed ? Visibility.Visible : Visibility.Collapsed;
        bool moved = step != shownStep;
        shownStep = step;
        if (moved && step != GuideStep.Closed && path.Chosen != PathPart.RoundTrip) ShowStep(PathPart.RoundTrip);

        bool inView = path.Chosen == PathPart.RoundTrip;   // the focus stays with the person who went to another step
        if (step == GuideStep.Closed)
        {
            if (moved && inView && !closed) measure.Focus();
            return;
        }

        guideHead.Text = guide.Head;
        bool failed = step == GuideStep.Failed;
        if (guideText.Text != guide.Text) guideText.Text = guide.Text;
        guideText.Visibility = failed ? Visibility.Collapsed : Visibility.Visible;
        if (failed) Say(guideSays, MessageKind.Error, guide.Text);
        else guideSays.Clear();
        ShowInputs(step);
        guideBar.Visibility = step == GuideStep.Measuring ? Visibility.Visible : Visibility.Collapsed;
        guideBar.IsIndeterminate = guide.Played == 0;
        guideBar.Value = guide.Played;
        string next = step switch
        {
            GuideStep.Cable => guide.Inputs.Count > 0 ? "Next" : string.Empty,
            GuideStep.Speakers => "Measure",
            GuideStep.Failed => "Measure again",
            GuideStep.Result when guide.Correction is { } ms => string.Create(CultureInfo.InvariantCulture, $"Set the latency correction to {ms:0} ms"),
            _ => string.Empty,
        };
        moved |= next.Length > 0 && guideNext.Visibility != Visibility.Visible;   // the inputs were listed
        guideNext.Visibility = next.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (guideNext.Text != next) guideNext.Text = next;
        guideNext.ToolTip = step == GuideStep.Result ? "For MIDI takes: their notes move this much earlier" : null;
        Name(guideStop, step switch { GuideStep.Measuring => "Stop", GuideStep.Result or GuideStep.Failed => "Close", _ => "Cancel" }, null);
        if (!moved || !inView) return;
        // the button that had the focus can be gone: the next one gets it, and Stop while something sounds
        if (step == GuideStep.Measuring || next.Length == 0) guideStop.Focus();
        else guideNext.Focus();
    }

    private void ShowInputs(GuideStep step)
    {
        inputRow!.Visibility = step is GuideStep.Cable or GuideStep.Failed && guide.Inputs.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (input.IsDropDownOpen) return;
        bool was = filling;
        filling = true;
        try
        {
            string[] names = [.. guide.Inputs.Select(i => i.Name)];
            if (!input.Items.Cast<string>().SequenceEqual(names))
            {
                input.Items.Clear();
                foreach (string name in names) input.Items.Add(name);
            }

            input.SelectedIndex = Array.IndexOf(names, guide.InputName);
        }
        finally
        {
            filling = was;
        }
    }

    private static new void Name(Button button, string text, string? tip)
    {
        if ((string)button.Content != text)
        {
            button.Content = text;
            AutomationProperties.SetName(button, text);
        }

        button.ToolTip = tip;
    }

    private void Keep(LoopbackResult found)
    {
        OpenOutput? open = found.Output.Open;
        host.Settings.Playback.LastLoopback = new LoopbackNote
        {
            Version = open is null ? 0 : LoopbackNote.Newest,
            RoundTripMs = Math.Round(found.RoundTripMs!.Value, 2),
            SpreadMs = Math.Round(found.SpreadMs, 2),
            DeviceId = open?.DeviceId ?? string.Empty,
            Mode = host.Settings.Playback.LiveLatency,
            Share = open?.Latency.Share ?? OutputShare.Safe,
            AskedMs = Math.Round(open?.Latency.AskedMs ?? 0, 2),
            BufferMs = Math.Round(open?.Latency.PeriodMs ?? 0, 2),
            QueueMs = Math.Round(open?.Latency.QueueMs ?? 0, 2),
            Rate = open?.Rate ?? 0,
            At = DateTimeOffset.UtcNow,
        };
        host.Apply();
        Refresh();
    }

    private void UseForRecordings()
    {
        if (guide.Correction is not { } now) return;
        TakeSettings take = host.Settings.Midi.Take;
        double was = take.LatencyOffsetMs;
        void Use(double value)
        {
            take.LatencyOffsetMs = value;
            host.Apply();
        }

        Use(now);
        guide.Stop();
        done.Show(MessageKind.Done, string.Create(CultureInfo.InvariantCulture, $"Latency correction set to {now:0} ms. It is also in Recording options of the keyboard."), "Undo", () => Use(was));
    }
}
