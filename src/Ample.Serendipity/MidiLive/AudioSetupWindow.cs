using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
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
/// The audio output of the Studio (the design contract of M25, section 8): device, mode, buffer, what a note costs from key to sound with how each number is known,
/// dropouts, the way back after a fallback, and the guided measurement with a cable.
/// </summary>
public sealed class AudioSetupWindow : Window
{
    private static readonly TimeSpan UndoTime = TimeSpan.FromSeconds(8);

    private readonly AudioSetupHost host;
    private readonly ComboBox device = new() { MinWidth = 240, MaxWidth = 420 };
    private readonly SegmentedChoice mode;
    private readonly ComboBox buffer = new() { MinWidth = 96 };
    private const string RateUnknown = "Of the device, known while it plays";
    private readonly TextBlock rate = NeonParts.Label(RateUnknown);
    private readonly SegmentedChoice effects;
    private readonly ComboBox cue = new() { MinWidth = 240, MaxWidth = 420 };
    private readonly ComboBox input = new() { MinWidth = 240, MaxWidth = 420 };
    private readonly InlineMessage deviceSays = new(), cueSays = new(), modeSays = new(), guideSays = new(), done = new();
    private readonly TextBlock play = NeonParts.Label("Play a key to see the numbers.", "Muted", 11);
    private readonly Grid table = new() { Margin = new Thickness(0, 0, 0, 4) };
    private readonly TextBlock dropouts = NeonParts.Label(string.Empty);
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
    private readonly SettingItem? cueItem;   // null in a Studio without Perform: its settings have no such row
    private readonly SettingItem modeItem = Row("Live buffers"), bufferItem = Row("Live buffer size"), effectsItem = Row("Effects while playing");
    private IReadOnlyList<(string Id, string Name)> devices = [];
    private string shownTable = string.Empty;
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

        mode = new SegmentedChoice(
            "Mode",
            [
                new("Small buffers", "Recommended. Other programs keep their sound."),
                new("Exclusive", "The smallest buffers. Other programs have no sound on this device."),
                new("Normal", "The buffers of plain playback, 40 ms. For a PC that is too slow for the others."),
            ],
            -1);
        effects = new SegmentedChoice("Effects while playing", [.. LiveEffectChoices.Labels.Select(l => new Segment(l.Label))], -1);
        foreach ((string _, string label) in bufferItem.Choices!()) buffer.Items.Add(label);
        device.SelectionChanged += (_, _) => Chosen(deviceItem, device.SelectedIndex, DeviceIds());
        cue.SelectionChanged += (_, _) => ChooseCue();
        input.SelectionChanged += (_, _) => ChooseInput();
        mode.Chosen += at => Chosen(modeItem, at, Values(modeItem));
        buffer.SelectionChanged += (_, _) => Chosen(bufferItem, buffer.SelectedIndex, Values(bufferItem));
        effects.Chosen += at => Chosen(effectsItem, at, Values(effectsItem));
        device.DropDownOpened += (_, _) => _ = ListDevicesAsync();   // fire-and-forget-ok: it only fills the list and catches what the machine throws

        StackPanel body = new() { Margin = new Thickness(12) };
        body.Children.Add(Line("Output", device, "The device the Studio plays on"));
        body.Children.Add(deviceSays);
        if (host.HasPerform)
        {
            cueItem = Row("Headphone cue device");
            body.Children.Add(Line("Headphone cue", cue, "Where Perform plays the next song for you alone"));
            body.Children.Add(cueSays);
        }

        body.Children.Add(Line("Mode", mode));
        body.Children.Add(Line("Buffer", buffer, "The smallest buffer that is asked for; the device can take a bigger one"));
        body.Children.Add(modeSays);
        body.Children.Add(Line("Sample rate", rate, "Set in the sound settings of Windows"));
        body.Children.Add(Line("Effects while playing", effects));
        TextBlock only = NeonParts.Label("Only for what you play live. The song and an export keep every effect.", "Muted", 11);
        only.Margin = new Thickness(LabelWidth + 8, 0, 0, 4);
        body.Children.Add(only);

        StackPanel more = new();
        more.Children.Add(Line("Waits in the device", waiting, "The size of its queue. A note can wait shorter."));
        Button copy = NeonParts.Small("Copy the numbers", "Copy the numbers", "The numbers as one line of text, with the device as a code and without names");
        (copy.HorizontalAlignment, copy.Margin) = (HorizontalAlignment.Left, new Thickness(0, 4, 0, 0));
        copy.Click += (_, _) => Copy();
        more.Children.Add(copy);
        SectionHead latency = new("Latency in the Studio", more);
        body.Children.Add(latency);
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(168) });
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
        table.ColumnDefinitions.Add(new ColumnDefinition());
        latency.Children.Insert(1, play);
        latency.Children.Insert(2, table);

        body.Children.Add(new SectionHead("Stability"));
        body.Children.Add(Line("Dropouts", dropouts, "Buffers that came too late since you started to play live"));

        body.Children.Add(new SectionHead("Round trip"));
        BuildGuide();
        Button recommended = NeonParts.Small("Recommended settings", "Recommended settings", "Small buffers, the smallest size, fast effects only. The output stays.");
        recommended.Click += (_, _) => Recommend();
        WrapPanel acts = new();
        (measure.Margin, recommended.Margin, last.Margin) = (new Thickness(0, 0, 8, 4), new Thickness(0, 0, 8, 4), new Thickness(0, 0, 0, 4));
        acts.Children.Add(measure);
        acts.Children.Add(recommended);
        body.Children.Add(last);
        body.Children.Add(guidePanel);
        body.Children.Add(acts);
        body.Children.Add(done);
        foreach (TextBlock text in new[] { last, guideText, dropouts, only }) (text.TextWrapping, text.TextTrimming) = (TextWrapping.Wrap, TextTrimming.None);
        Content = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };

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

    /// <summary>Gets the lines of the table: what, how much, how it is known.</summary>
    public IReadOnlyList<(string Label, string Value, string How)> Figures { get; private set; } = [];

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
            if (!buffer.IsDropDownOpen) buffer.SelectedIndex = Values(bufferItem).IndexOf((string)bufferItem.Get(host.Settings));
            bool normal = playback.LiveLatency == LiveLatencyChoices.Safe;
            buffer.IsEnabled = !normal;
            buffer.ToolTip = normal ? "Normal mode has buffers of 40 ms" : "The smallest buffer that is asked for; the device can take a bigger one";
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
        if (LiveReport() is not { } report) return null;
        PlaybackSettings p = host.Settings.Playback;
        return AudioMetrics.Line(report, NowFigures(report), p.LastLoopback, p.LiveLatency, host.Output.OpenDeviceId, host.Output.SampleRate, DateTimeOffset.UtcNow);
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

    private static SettingItem Row(string title) => SettingsCatalog.Items.Single(i => i.Title == title);

    private const double LabelWidth = 136;   // "Effects while playing" is the longest: every control starts at one line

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

    private static TextBlock Cell(string text, int column, int row, string brush, bool number = false)
    {
        TextBlock cell = NeonParts.Label(text, brush, number ? 11.5 : column == 2 ? 11 : 12);
        (cell.TextWrapping, cell.TextTrimming, cell.Margin) = (TextWrapping.Wrap, TextTrimming.None, new Thickness(0, 2, 12, 2));
        if (number) (cell.FontFamily, cell.TextAlignment) = (new System.Windows.Media.FontFamily("Consolas"), TextAlignment.Right);
        Grid.SetColumn(cell, column);
        Grid.SetRow(cell, row);
        return cell;
    }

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

    private OutputLatencyReport? LiveReport() => host.Output.IsLive && host.Output.IsOpen ? host.Output.Latency : null;

    private IReadOnlyList<LatencyFigure> NowFigures(OutputLatencyReport? report)
    {
        double? Delay(LiveTarget target) => host.Live is { } live && live.SoundOf(target).Length > 0 ? live.DelayOf(target) : null;
        return LatencyFigure.Of(report, Delay(LiveTarget.Melody), Delay(LiveTarget.Drums));
    }

    private void ShowOutput()
    {
        OutputLatencyReport? report = LiveReport();
        IReadOnlyList<LatencyFigure> figures = NowFigures(report);
        Figures = [.. figures.Select(f => (f.Label, f.Value, f.How))];
        string text = string.Join('\n', Figures);
        if (text != shownTable)
        {
            shownTable = text;
            table.Children.Clear();
            table.RowDefinitions.Clear();
            for (int row = 0; row < figures.Count; row++)
            {
                table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                TextBlock value = Cell(figures[row].Value, 1, row, "Text", number: true);
                AutomationProperties.SetName(value, $"{figures[row].Label}: {figures[row].Value}, {figures[row].How}");
                TextBlock label = Cell(figures[row].Label, 0, row, "Text");
                if (figures[row].Id.StartsWith("total", StringComparison.Ordinal)) label.ToolTip = "In the Studio. The way from the keyboard to the PC is not in it.";
                table.Children.Add(label);
                table.Children.Add(value);
                table.Children.Add(Cell(figures[row].How, 2, row, "Muted"));
            }
        }

        play.Visibility = report is null ? Visibility.Visible : Visibility.Collapsed;
        waiting.Text = report is { } r ? string.Create(CultureInfo.InvariantCulture, $"{r.QueueMs:0.0} ms, estimated") : "-";
        dropouts.Text = report is not { } now ? "- (counted while you play live)"
            : now.Since is { } since ? string.Create(CultureInfo.InvariantCulture, $"{now.Missed} since {At(since)}") : now.Missed.ToString(CultureInfo.InvariantCulture);
        if (report is { } back && FallbackText(back) is { } fallback) Say(modeSays, MessageKind.Warning, fallback, back.AfterDropouts ? "Try the chosen buffers again" : null, BackToSmall);
        else if (host.Output.BuffersWait) Say(modeSays, MessageKind.Info, "What plays now keeps its buffers. The buffers for live playing come when it stops.");
        else modeSays.Clear();
        ShowLast(report);
    }

    private void ShowLast(OutputLatencyReport? report)
    {
        if (host.Settings.Playback.LastLoopback is not { } note)
        {
            last.Text = "Not measured";
            return;
        }

        bool other = report is { } now && !AudioMetrics.Fits(note, host.Settings.Playback.LiveLatency, host.Output.OpenDeviceId, now.PeriodMs);
        last.Text = string.Create(CultureInfo.InvariantCulture, $"Last: {note.RoundTripMs:0.0} ms round trip (measured), {note.At.ToLocalTime():yyyy-MM-dd HH:mm}")
            + (other ? ", with another output, mode or buffer" : string.Empty);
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
        Refresh();
    }

    private void Recommend()
    {
        PlaybackSettings p = host.Settings.Playback;
        (string Mode, int Buffer, string Effects) was = (p.LiveLatency, p.LiveBufferMs, p.LiveEffects);
        PlaybackSettings best = new();
        void Use((string Mode, int Buffer, string Effects) to)
        {
            (p.LiveLatency, p.LiveBufferMs, p.LiveEffects) = to;
            host.Apply();
            Refresh();
        }

        Use((best.LiveLatency, best.LiveBufferMs, best.LiveEffects));
        done.Show(MessageKind.Done, "Recommended settings are on.", "Undo", () => Use(was), UndoTime);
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
        if (e.Key != Key.Escape || device.IsDropDownOpen || buffer.IsDropDownOpen || cue.IsDropDownOpen || input.IsDropDownOpen) return;
        e.Handled = true;
        if (guide.Step != GuideStep.Closed) guide.Stop();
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
        if (step == GuideStep.Closed)
        {
            if (moved && !closed) measure.Focus();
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
        if (!moved) return;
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
        host.Settings.Playback.LastLoopback = new LoopbackNote
        {
            RoundTripMs = Math.Round(found.RoundTripMs!.Value, 2),
            SpreadMs = Math.Round(found.SpreadMs, 2),
            DeviceId = found.Output.DeviceId,
            Mode = host.Settings.Playback.LiveLatency,
            BufferMs = Math.Round(found.Output.BufferMs, 2),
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
