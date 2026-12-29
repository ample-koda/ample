using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Ample.Serendipity.Controls;

namespace Ample.Serendipity.MidiLive;

/// <summary>A panel of the main window that listens while it is open. A panel behind another tab is open; a closed one is not.</summary>
public interface IStudioPanel
{
    /// <summary>The panel was opened: it may listen from now on.</summary>
    void Opened();

    /// <summary>The panel was closed: it lets go of everything.</summary>
    void Closed();
}

/// <summary>What the panel with the MIDI devices needs of the Studio.</summary>
public sealed record MidiDevicesHost
{
    /// <summary>Gets a value indicating whether the Studio has Perform (<see cref="Experimental"/>); without it nothing here speaks of it.</summary>
    public bool HasPerform { get; init; } = Experimental.Perform;

    /// <summary>Gets the ports.</summary>
    public required MidiPorts Ports { get; init; }

    /// <summary>Gets the choices; the panel changes them and calls <see cref="Changed"/>.</summary>
    public required MidiSettings Settings { get; init; }

    /// <summary>Gets what saves the choices and uses them.</summary>
    public required Action Changed { get; init; }

    /// <summary>Gets the clips of the song that can be sent to a device.</summary>
    public required Func<IReadOnlyList<string>> Clips { get; init; }

    /// <summary>Gets the clips of the project that are sent; null when no project is open.</summary>
    public required Func<Dictionary<string, MidiOutSetting>?> Outputs { get; init; }

    /// <summary>Gets why a clip that is sent has no notes, or null.</summary>
    public required Func<string, ClipProblem?> WhySilent { get; init; }

    /// <summary>Gets what goes to a line of the song.</summary>
    public Action<int> GoToLine { get; init; } = _ => { };

    /// <summary>Gets the state of the clock that leads, as a line.</summary>
    public required Func<string> Clock { get; init; }

    /// <summary>Gets the state of the profile of a device ("Connected"), or an empty text.</summary>
    public Func<string> Profile { get; init; } = () => string.Empty;

    /// <summary>Gets the control port the profile holds, or null: a second device of the kind plays as a keyboard.</summary>
    public Func<string?> ProfilePort { get; init; } = () => null;

    /// <summary>Gets what to do when a Launchkey was left in its DAW mode and cannot be put back now, or null.</summary>
    public Func<string?> LaunchkeyHint { get; init; } = () => null;

    /// <summary>Gets whether a port is of a device with a profile; null for what its name says.</summary>
    public Func<string, bool>? Profiled { get; init; }

    /// <summary>Gets the choice of the profile of a device, by the name of its first port, or null.</summary>
    public Func<string, FrameworkElement?> ProfileChoice { get; init; } = _ => null;

    /// <summary>Gets what else the details of a device show (its display, who has its parts), or null.</summary>
    public Func<MidiDevice, FrameworkElement?> More { get; init; } = _ => null;

    /// <summary>Gets what tries a device again: its ports, and a profile that gave up.</summary>
    public Action Retry { get; init; } = () => { };

    /// <summary>Gets what switches MIDI in on.</summary>
    public Action SwitchOn { get; init; } = () => { };

    /// <summary>Gets what opens the pad mapping.</summary>
    public Action OpenPads { get; init; } = () => { };

    /// <summary>Gets the names and the choice of what pressure does: the names, the chosen one, and what chooses another (keys first, then pads).</summary>
    public IReadOnlyList<(string Label, IReadOnlyList<string> Names, Func<int> Chosen, Action<int> Choose)> Pressure { get; init; } = [];
}

/// <summary>View > MIDI panels > MIDI Devices (the design contract of M25, section 8): the devices at the left, the chosen one at the right, who leads the clock at the bottom.</summary>
public sealed class MidiDevicesPanel : UserControl, IStudioPanel
{
    /// <summary>Under this width the details stand below the list.</summary>
    public const double Narrow = 560;

    private const double ListWidth = 240;
    private static readonly TimeSpan UndoTime = TimeSpan.FromSeconds(8);
    private static readonly (string Text, string Role, string Tip)[] Uses =
    [
        ("Plays notes", "keyboard", "The keys and pads play"), ("Controls only", "control", "Knobs and buttons work; the keys play nothing"),
        ("Off", "off", "The device is not opened"),
    ];

    private static readonly (string Text, string Name)[] Touches =
        [("As played", VelocityCurves.Linear), ("Soft", VelocityCurves.Soft), ("Hard", VelocityCurves.Hard), ("Fixed 100", VelocityCurves.Fixed)];

    private readonly MidiDevicesHost host;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly ListBox list = new() { BorderThickness = new Thickness(0) };
    private readonly StackPanel details = new() { Margin = new Thickness(12, 0, 8, 8) };
    private readonly StackPanel clock = new();
    private readonly InlineMessage message = new();
    private readonly InlineMessage off = new();
    private readonly TextBlock empty = NeonParts.Label("No MIDI device. Plug one in; it appears here.", "Muted");
    private readonly TextBlock clockText = NeonParts.Label(string.Empty, "Muted", 11);
    private readonly Grid panes = new();
    private readonly ScrollViewer right;
    private readonly Dictionary<string, StatusMark> marks = [];
    private bool advancedOpen;
    private IReadOnlyList<MidiDevice> devices = [];
    private StatusMark? shownMark;
    private TextBlock? profileText;
    private (string Key, DeviceStatus Status)? shownStatus;
    private string chosen = string.Empty;
    private bool filling;
    private bool listening;
    private int ticks;

    /// <summary>Initializes a new instance of the <see cref="MidiDevicesPanel"/> class.</summary>
    /// <param name="host">The Studio.</param>
    public MidiDevicesPanel(MidiDevicesHost host)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        PanelLook.Of(this, "MIDI Devices");
        (MinWidth, MinHeight) = (280, 120);
        list.SetResourceReference(BackgroundProperty, "Back");
        AutomationProperties.SetName(list, "Devices");
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);   // a long name gives way, the status keeps its word
        list.SizeChanged += (_, _) => FitList();
        list.SelectionChanged += (_, _) =>
        {
            if (filling || list.SelectedItem is not ListBoxItem { Tag: string key }) return;
            chosen = key;
            ShowDetails();
        };
        (empty.TextWrapping, empty.TextTrimming, empty.Margin) = (TextWrapping.Wrap, TextTrimming.None, new Thickness(12));
        DockPanel left = new();
        DockPanel.SetDock(empty, Dock.Top);
        left.Children.Add(empty);
        left.Children.Add(list);
        right = new ScrollViewer { Content = details, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        GridSplitter splitter = new() { Width = 4, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Stretch, Focusable = false };
        splitter.SetResourceReference(BackgroundProperty, "Chrome");
        panes.Children.Add(left);
        panes.Children.Add(splitter);
        panes.Children.Add(right);
        SizeChanged += (_, _) =>
        {
            Place(left, splitter);
            FitList();
        };
        Place(left, splitter);

        Border foot = new() { Child = clock, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(8, 4, 8, 4) };
        foot.SetResourceReference(Border.BorderBrushProperty, "Line");
        StackPanel head = new() { Margin = new Thickness(8, 0, 8, 0) };
        head.Children.Add(off);
        head.Children.Add(message);
        DockPanel root = new();
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(foot, Dock.Bottom);
        foreach (UIElement part in new UIElement[] { head, foot, panes }) root.Children.Add(part);
        Content = root;
        timer.Tick += (_, _) => Tick();
        Build();
    }

    /// <summary>Gets the devices as they are shown.</summary>
    public IReadOnlyList<MidiDevice> Devices => devices;

    /// <summary>Gets the name of the chosen device, or an empty text.</summary>
    public string Chosen => Device()?.Name ?? string.Empty;

    /// <summary>Gets what was said last (the message with Undo).</summary>
    public string Said => message.Text;

    /// <inheritdoc/>
    public void Opened()
    {
        if (listening) return;
        listening = true;
        host.Ports.Changed += PortsChanged;
        host.Ports.Refresh();
        Build();
        timer.Start();
    }

    /// <inheritdoc/>
    public void Closed()
    {
        if (!listening) return;
        listening = false;
        timer.Stop();
        host.Ports.Changed -= PortsChanged;
    }

    /// <summary>Chooses a device by its name.</summary>
    /// <param name="name">The name.</param>
    public void Choose(string name)
    {
        if (devices.FirstOrDefault(d => d.Name == name) is not { } device) return;
        chosen = device.Key;
        Build();
    }

    /// <summary>Draws the panel again (the ports, the song or a choice of another place changed).</summary>
    public void Build() => Rebuild(_ => false);

    private void Rebuild(Func<MidiDevice?, bool> keeps)
    {
        devices = MidiDevices.Group(host.Ports.Ports, host.Ports.InputNames, host.Ports.OutputNames, host.Settings.Ports.Keys, host.Profiled);
        if (Device() is null) chosen = devices.Count > 0 ? devices[0].Key : string.Empty;
        FillList();
        if (!keeps(Device())) ShowDetails();
        ShowClock();
        ShowOff();
    }

    private static ComboBox Choice(string name, IEnumerable<string> items, int selected, Action<int> picked)
    {
        ComboBox box = new() { MinWidth = 120, MinHeight = 22, VerticalAlignment = VerticalAlignment.Center };
        foreach (string item in items) box.Items.Add(item);
        box.MaxWidth = 240;   // a long name is cut in the box and whole in its list
        box.SelectedIndex = selected;
        AutomationProperties.SetName(box, name);
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedIndex >= 0) picked(box.SelectedIndex);
        };
        return box;
    }

    private static CheckBox Check(string text, bool on, Action<bool> picked, string? tip = null)
    {
        CheckBox box = new() { Content = text, IsChecked = on, VerticalAlignment = VerticalAlignment.Center, ToolTip = tip };
        AutomationProperties.SetName(box, text);
        box.Click += (_, _) => picked(box.IsChecked == true);
        return box;
    }

    private static WrapPanel Row(params UIElement[] parts)
    {
        WrapPanel row = new();
        foreach (UIElement part in parts)
        {
            if (part is FrameworkElement element) element.Margin = new Thickness(0, 1, 8, 1);
            row.Children.Add(part);
        }

        return row;
    }

    private static string Number(int n) => n.ToString(CultureInfo.InvariantCulture);

    private MidiDevice? Device() => devices.FirstOrDefault(d => d.Key == chosen);

    private void PortsChanged() => Dispatcher.BeginInvoke(() =>
    {
        if (!listening) return;
        // a number that is typed for this device stays when another one comes or goes
        string was = Device() is { } shown ? shown.Key + "|" + shown.There : string.Empty;
        if (details.IsKeyboardFocusWithin && Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase) Rebuild(now => now is not null && now.Key + "|" + now.There == was);
        else Build();
    });

    // the list and its details beside each other, or below each other in a narrow panel
    private void Place(UIElement left, GridSplitter splitter)
    {
        bool wide = ActualWidth is 0 or >= Narrow;
        if (panes.ColumnDefinitions.Count == (wide ? 3 : 1)) return;
        panes.ColumnDefinitions.Clear();
        panes.RowDefinitions.Clear();
        if (wide)
        {
            panes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ListWidth), MinWidth = 180 });
            panes.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            panes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 240 });
        }
        else
        {
            panes.ColumnDefinitions.Add(new ColumnDefinition());
            panes.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto, MaxHeight = 110 });
            panes.RowDefinitions.Add(new RowDefinition { Height = new GridLength(0) });
            panes.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        }

        splitter.Visibility = wide ? Visibility.Visible : Visibility.Collapsed;
        foreach ((UIElement part, int at) in new[] { (left, 0), ((UIElement)splitter, 1), (right, 2) })
        {
            Grid.SetColumn(part, wide ? at : 0);
            Grid.SetRow(part, wide ? 0 : at);
        }
    }

    // below each other the details need the room: the list gets whole rows only
    private void FitList()
    {
        if (panes.RowDefinitions.Count == 0) return;
        double most = Math.Clamp(ActualHeight / 3, 44, 110), row = list.Items.Count > 0 ? ((ListBoxItem)list.Items[0]).ActualHeight : 0;
        double frame = Math.Max(0, list.Padding.Top + list.Padding.Bottom) + 2;
        panes.RowDefinitions[0].MaxHeight = row > 0 ? (Math.Max(1, Math.Floor((most - frame) / row)) * row) + frame : most;
    }

    // a reader says the status with the name; a message that comes in does not change it
    private static string NameOf(string device, StatusMark mark) => device + ", " + StatusWords.Of(Quiet(mark.Status));

    private void Tick()
    {
        foreach (MidiDevice device in devices) if (marks.TryGetValue(device.Key, out StatusMark? mark)) ShowStatus(mark, device);
        foreach (ListBoxItem item in list.Items.OfType<ListBoxItem>())
        {
            if (item.Tag is not string key || !marks.TryGetValue(key, out StatusMark? of) || devices.FirstOrDefault(d => d.Key == key) is not { } device) continue;
            string says = NameOf(device.Name, of);
            if (AutomationProperties.GetName(item) != says) AutomationProperties.SetName(item, says);
        }

        if (Device() is { } shown && shownMark is not null)
        {
            ShowStatus(shownMark, shown);
            if (shownStatus is { } was && was.Key == shown.Key && Quiet(was.Status) != Quiet(shownMark.Status)) ShowDetails();   // a fault came or went
        }

        if (profileText is not null && Device() is { } mine) profileText.Text = ProfileOf(mine);
        clockText.Text = host.Clock();
        if (++ticks % 20 == 0 && !host.Settings.On) host.Ports.Refresh();   // nobody looks at the list while MIDI in is off
    }

    // a message that comes in is no other state for the details
    private static DeviceStatus Quiet(DeviceStatus status) => status == DeviceStatus.Active ? DeviceStatus.Connected : status;

    private void ShowStatus(StatusMark mark, MidiDevice device)
    {
        long now = Stopwatch.GetTimestamp();
        bool Just(long at) => at != 0 && Stopwatch.GetElapsedTime(at, now).TotalMilliseconds < 200;
        bool comes = device.Inputs.Any(p => Just(host.Ports.LastActivity(p.Name))),
            goes = device.Outputs.Any(o => !MidiPortNames.IsControlPort(o) && Just(host.Ports.LastSent(o)));   // lights and pictures are not music
        string profile = ProfileOf(device);
        DeviceFacts facts = new(host.Settings.On, comes || goes, IsSentTo(device), profile.Contains("stopped", StringComparison.OrdinalIgnoreCase) ? profile : null);
        mark.Status = MidiDevices.StatusOf(device, facts);
        mark.Sending = goes && !comes;
    }

    // one device has the profile; a second one of the kind says why it has no lights
    private string ProfileOf(MidiDevice device) => device.Profile is null ? string.Empty
        : host.ProfilePort() is { } held && device.Inputs.All(p => p.Name != held) ? "Another Launchkey is in use. This one plays as a keyboard." : host.Profile();

    private bool IsSentTo(MidiDevice device) => device.MusicOutput is { } output
        && (host.Settings.Ports.GetValueOrDefault(output)?.ClockOut == true || host.Outputs()?.Values.Any(o => o.Port == output) == true);

    private void FillList()
    {
        filling = true;
        try
        {
            bool focused = list.IsKeyboardFocusWithin;
            list.Items.Clear();
            marks.Clear();
            foreach (MidiDevice device in devices)
            {
                StatusMark mark = new(device.Name) { IsShort = true };
                ShowStatus(mark, device);
                marks[device.Key] = mark;
                TextBlock name = NeonParts.Label(device.Name, device.There ? "Text" : "Muted");
                name.ToolTip = device.Name.EndsWith(')') ? device.Name + Environment.NewLine + "Equal devices are numbered in the order Windows gives them" : device.Name;
                DockPanel row = new() { MinHeight = 22 };
                DockPanel.SetDock(mark, Dock.Right);
                mark.Margin = new Thickness(8, 0, 0, 0);
                row.Children.Add(mark);
                row.Children.Add(name);
                ListBoxItem item = new() { Content = row, Tag = device.Key, HorizontalContentAlignment = HorizontalAlignment.Stretch, IsSelected = device.Key == chosen };
                AutomationProperties.SetName(item, NameOf(device.Name, mark));
                list.Items.Add(item);
                if (item.IsSelected && focused) item.Focus();
            }

            empty.Visibility = devices.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            list.Visibility = devices.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        }
        finally
        {
            filling = false;
        }
    }

    private void ShowOff()
    {
        if (host.Settings.On || devices.Count == 0) off.Clear();
        else off.Show(MessageKind.Info, "MIDI in is off.", "Turn on", host.SwitchOn);
    }

    private void Use(string? said = null)
    {
        if (said is not null) message.Show(MessageKind.Done, said, until: UndoTime);
        host.Changed();
    }

    private void ShowDetails()
    {
        details.Children.Clear();
        shownMark = null;
        profileText = null;
        if (Device() is not { } device) return;
        shownMark = new StatusMark(device.Name);
        ShowStatus(shownMark, device);
        shownStatus = (device.Key, shownMark.Status);
        TextBlock name = NeonParts.Label(device.Name, "Text", 12, bold: true);
        name.ToolTip = device.Name;
        WrapPanel head = Row(name);
        if (device.Profile is { } profile) head.Children.Add(ProfileTag(profile + " profile"));
        head.Children.Add(shownMark);
        head.Margin = new Thickness(0, 6, 0, 2);
        details.Children.Add(head);
        ShowFault(device, shownMark.Status);
        // what a person sets first, then what goes to the device, then the rest
        StackPanel advanced = new();
        if (device.Keys is { } keys && device.There) AddInput(device, keys, advanced);
        if (device.MusicOutput is { } output) AddOutput(output, advanced);
        if (advanced.Children.Count > 0) AddAdvanced(advanced);
    }

    private static TextBlock ProfileTag(string text)
    {
        TextBlock tag = NeonParts.Label(text, "Muted", 11);
        tag.Margin = new Thickness(0, 1, 8, 1);
        return tag;
    }

    private void ShowFault(MidiDevice device, DeviceStatus status)
    {
        InlineMessage fault = new();
        details.Children.Add(fault);
        if (MidiDevices.Fault(device, status) is not { } text) return;
        if (status == DeviceStatus.NotConnected) fault.Show(MessageKind.Info, text, "Forget", () => Forget(device));
        else fault.Show(status == DeviceStatus.Failed ? MessageKind.Error : MessageKind.Warning, text, "Try again", TryAgain);
    }

    private void TryAgain()
    {
        host.Retry();
        host.Ports.Refresh();
        Build();
    }

    // the choices of a device that is gone; they come back with Undo
    private void Forget(MidiDevice device)
    {
        Dictionary<string, MidiPortSettings> were = [];
        foreach (MidiPortInfo port in device.Inputs) if (host.Settings.Ports.Remove(port.Name, out MidiPortSettings? choices)) were[port.Name] = choices;
        (string leads, bool follows) = (host.Settings.ClockInPort, host.Settings.FollowClock);
        if (device.Inputs.Any(p => p.Name == leads)) (host.Settings.ClockInPort, host.Settings.FollowClock) = (string.Empty, false);   // AMPLE leads again
        host.Changed();
        Build();
        message.Show(MessageKind.Done, $"{device.Name} forgotten.", "Undo", () =>
        {
            foreach ((string port, MidiPortSettings choices) in were) host.Settings.Ports[port] = choices;
            (host.Settings.ClockInPort, host.Settings.FollowClock) = (leads, follows);
            host.Changed();
            Build();
        }, UndoTime);
    }

    private void AddInput(MidiDevice device, MidiPortInfo keys, StackPanel advanced)
    {
        MidiPortSettings Mine() => host.Settings.PortOf(keys.Name);
        MidiPortSettings? now = host.Settings.Ports.GetValueOrDefault(keys.Name);
        SegmentedChoice use = new("Use", [.. Uses.Select(u => new Segment(u.Text, u.Tip))], keys.Role switch
        {
            MidiPortRole.Keyboard => 0,
            MidiPortRole.Control => 1,
            _ => 2,
        });
        use.Chosen += i => ChooseUse(device, i);
        details.Children.Add(new FieldRow("Use", use));
        if (keys.Role == MidiPortRole.Keyboard) AddPlaying(keys, now, Mine);
        if (device.Profile is not null && keys.Role != MidiPortRole.Off) AddProfile(device);
        if (keys.Role == MidiPortRole.Off) return;

        int channel = now?.Channel ?? host.Settings.Channel;
        advanced.Children.Add(new FieldRow("Channel", Choice("Channel", Enumerable.Range(0, 17).Select(c => c == 0 ? "All" : Number(c)), channel, i =>
        {
            Mine().Channel = i;
            Use(i == 0 ? $"{device.Name}: all channels." : $"{device.Name}: channel {Number(i)}.");
        }), "The notes of the other channels are ignored"));
        CheckBox transport = Check("Play and stop buttons control the song", host.Settings.TransportOf(keys.Name), on =>
        {
            foreach (MidiPortInfo port in device.Inputs) host.Settings.PortOf(port.Name).TransportIn = on;
            Use();
        }, "MIDI start, stop, continue and song position of this device");
        advanced.Children.Add(new FieldRow("Transport", transport));
        if (host.ProfileChoice(keys.Name) is { } choice) advanced.Children.Add(new FieldRow("Profile", choice));
        foreach (MidiPortInfo port in device.Inputs)
        {
            string state = port.Error is { } why ? why : port.Role == MidiPortRole.Off ? "Off" : host.Settings.On ? "Connected" : "Ready";
            TextBlock line = NeonParts.Label($"{MidiDevices.PartOf(device, port.Name)}: {state}", "Text", 12);
            line.ToolTip = port.Name;
            advanced.Children.Add(new FieldRow("Port", line));
            TextBlock windows = NeonParts.Label(port.Name, "Muted", 11);
            windows.ToolTip = "The name Windows gives the port";
            advanced.Children.Add(new FieldRow(string.Empty, windows));
        }

        if (host.Pressure.Count > 0) advanced.Children.Add(new FieldRow(string.Empty, NeonParts.Label("All devices", "Muted", 11)));
        foreach ((string label, IReadOnlyList<string> names, Func<int> current, Action<int> choose) in host.Pressure)
        {
            advanced.Children.Add(new FieldRow(label, Choice(label, names, current(), choose), "For all devices"));
        }
    }

    private void AddPlaying(MidiPortInfo keys, MidiPortSettings? now, Func<MidiPortSettings> mine)
    {
        CheckBox drums = Check("Drum pads play the drums of the song", now?.Channel10IsDrums ?? true, on =>
        {
            mine().Channel10IsDrums = on;
            Use();
        }, "Channel 10. Off: the pads play the chosen block");
        Button map = NeonParts.Small("Pad Mapping", "Pad Mapping", "Which drum each pad plays");
        map.Click += (_, _) => host.OpenPads();
        details.Children.Add(new FieldRow("Drum pads", Row(drums, map)));
        ComboBox Touch(string name, string? own, string all, Action<string> set) =>
            Choice(name, Touches.Select(t => t.Text), Math.Max(0, Array.FindIndex(Touches, t => t.Name == VelocityCurves.Known(own ?? all))), i =>
            {
                set(Touches[i].Name);
                Use();
            });
        ComboBox hard = Touch("Touch of the keys", now?.KeysVelocity, host.Settings.KeysVelocity, v => mine().KeysVelocity = v);
        ComboBox pads = Touch("Touch of the pads", now?.PadsVelocity, host.Settings.PadsVelocity, v => mine().PadsVelocity = v);
        details.Children.Add(new FieldRow(
            "Touch", Row(NeonParts.Label("Keys", "Muted", 11), hard, NeonParts.Label("Pads", "Muted", 11), pads), "How loud a note is for how hard it is played"));
    }

    private void AddProfile(MidiDevice device)
    {
        CheckBox integration = Check("Lights, buttons and display", host.Settings.LaunchkeyIntegration, on =>
        {
            host.Settings.LaunchkeyIntegration = on;
            Use(on ? null : $"{device.Name} is a plain keyboard now.");
        }, host.HasPerform ? "The transport buttons, the pads of Perform, the knobs and the display" : "The transport buttons, the lights of the pads, the knobs and the display");
        profileText = NeonParts.Label(ProfileOf(device), "Muted", 11);
        AutomationProperties.SetAutomationId(profileText, "LaunchkeyStatus");
        details.Children.Add(new FieldRow("Launchkey", Row(integration, profileText)));
        TextBlock encoders = NeonParts.Label(LaunchkeySounds.Hint, "Muted", 11);
        encoders.TextWrapping = TextWrapping.Wrap;
        details.Children.Add(new FieldRow("Encoders", encoders));
        if (host.LaunchkeyHint() is { } hint)
        {
            InlineMessage line = new();
            line.Show(MessageKind.Info, hint);
            details.Children.Add(line);
        }

        if (host.More(device) is { } more) details.Children.Add(more);
    }

    private void AddAdvanced(UIElement advanced)
    {
        SectionHead head = new("Channel, ports and delay", advanced) { IsOpen = advancedOpen };
        head.OpenChanged += on => advancedOpen = on;
        details.Children.Add(head);
    }

    // Off is for every port of the device; the port of the buttons and lights is never a keyboard (MidiPorts holds that too)
    private void ChooseUse(MidiDevice device, int use)
    {
        foreach (MidiPortInfo port in device.Inputs)
        {
            bool first = port.Name == device.Key;
            host.Settings.PortOf(port.Name).Role = Uses[use].Role == "off" ? "off" : first ? Uses[use].Role : string.Empty;
        }

        host.Changed();
        host.Ports.Refresh();
        Dispatcher.BeginInvoke(Build);
    }

    private void AddOutput(string output, StackPanel advanced)
    {
        details.Children.Add(new SectionHead("Output"));
        MidiPortSettings? now = host.Settings.Ports.GetValueOrDefault(output);
        bool may = ClockChoice.MaySend(host.Settings, output, host.Ports.OutputOf);
        CheckBox clocked = Check("Send clock", may && now?.ClockOut == true, on =>
        {
            host.Settings.PortOf(output).ClockOut = on;
            Use();
        }, may ? "Start, stop, position and tempo of the song" : null);
        clocked.IsEnabled = may;
        WrapPanel clockRow = Row(clocked);
        if (!may) clockRow.Children.Add(NeonParts.Label("AMPLE follows this device", "Muted", 11));
        UnitField delay = new("Delay", new UnitRange(-500, 500, "ms"), now?.DelayMs ?? 0);
        delay.Changed += ms =>
        {
            host.Settings.PortOf(output).DelayMs = (int)ms;
            Use();
        };
        details.Children.Add(new FieldRow("Clock", clockRow));
        AddClips(output);
        advanced.Children.Add(new FieldRow("Delay", delay, "How much later the clock and the notes are sent; negative is earlier"));
    }

    // a clip whose notes go to this device
    private void AddClips(string output)
    {
        StackPanel rows = new();
        if (host.Outputs() is not { } sent)
        {
            details.Children.Add(new FieldRow("External instrument", NeonParts.Label("No project", "Muted")));
            return;
        }

        foreach ((string clip, MidiOutSetting to) in sent.Where(s => s.Value.Port == output).OrderBy(s => s.Key, StringComparer.Ordinal).ToList())
        {
            ComboBox channel = Choice("Channel of " + clip, Enumerable.Range(1, 16).Select(Number), to.Channel - 1, i =>
            {
                to.Channel = i + 1;
                Use();
            });
            channel.MinWidth = 54;
            Button remove = NeonParts.Small("×", "Do not send " + clip, "Do not send this clip");
            remove.Click += (_, _) => Remove(sent, clip, to);
            TextBlock name = NeonParts.Label(clip, "Text");
            (name.MinWidth, name.ToolTip) = (90, clip);
            rows.Children.Add(Row(name, NeonParts.Label("channel", "Muted", 11), channel, remove));
            if (host.WhySilent(clip) is not { } problem) continue;
            InlineMessage why = new();
            why.Show(
                problem.IsError ? MessageKind.Error : MessageKind.Info,
                problem.Text,
                problem.Line is { } line ? "Go to line " + Number(line) : null,
                problem.Line is { } at ? () => host.GoToLine(at) : null);
            rows.Children.Add(why);
        }

        IReadOnlyList<string> free = [.. host.Clips().Where(c => !sent.ContainsKey(c))];
        if (free.Count > 0)
        {
            ComboBox which = Choice("Clip to send", free, 0, _ => { });
            Button add = NeonParts.Small("Add clip", "Send the clip", "The notes of the clip go to this device while the song plays");
            add.Click += (_, _) => Send(sent, free[Math.Max(0, which.SelectedIndex)], output);
            rows.Children.Add(Row(which, add));
        }
        else if (rows.Children.Count == 0)
        {
            rows.Children.Add(NeonParts.Label("No clips in this song", "Muted"));
        }

        details.Children.Add(new FieldRow("External instrument", rows, "The device plays the notes of these clips"));
    }

    private void Send(Dictionary<string, MidiOutSetting> sent, string clip, string output)
    {
        if (sent.Count >= MidiSettings.MostPorts)
        {
            message.Show(MessageKind.Warning, $"{Number(MidiSettings.MostPorts)} clips are sent already. Remove one first.");
            return;
        }

        sent[clip] = new MidiOutSetting { Port = output };
        Use();
        ShowDetails();
    }

    private void Remove(Dictionary<string, MidiOutSetting> sent, string clip, MidiOutSetting to)
    {
        sent.Remove(clip);
        Use();
        ShowDetails();
        message.Show(MessageKind.Done, $"{clip} is not sent any more.", "Undo", () =>
        {
            sent[clip] = to;
            Use();
            ShowDetails();
        }, UndoTime);
    }

    private void ShowClock()
    {
        clock.Children.Clear();
        MidiSettings settings = host.Settings;
        // the port of the keys of a device leads; a device that is gone stays chosen
        List<(string Name, string Port)> leaders = [("AMPLE", string.Empty), .. devices.Where(d => d.There && d.Keys is not null && d.Key.Length > 0).Select(d => (d.Name, d.Key))];
        int at = leaders.FindIndex(l => l.Port == settings.ClockInPort);
        if (at < 0)
        {
            at = leaders.Count;
            leaders.Add((MidiPortNames.DeviceOf(settings.ClockInPort), settings.ClockInPort));
        }

        ComboBox source = Choice("Clock source", leaders.Select(l => l.Name), at, i => ChooseClock(leaders[i].Port));
        source.ToolTip = "Who leads the tempo, start and stop";
        WrapPanel row = Row(NeonParts.Label("Clock source", "Text"), source);
        if (at > 0)
        {
            ComboBox tempo = Choice("Tempo", ["Follow the device", "Keep the song's"], settings.FollowClock ? 0 : 1, i =>
            {
                settings.FollowClock = i == 0;
                Use();
                Dispatcher.BeginInvoke(ShowClock);
            });
            tempo.Margin = new Thickness(0, 1, 8, 1);
            row.Children.Add(tempo);
            if (settings.FollowClock)
            {
                CheckBox runsOn = Check("Go on when the clock is lost", settings.ClockRunsOn, on =>
                {
                    settings.ClockRunsOn = on;
                    Use();
                }, "Off: the song stops");
                runsOn.Margin = new Thickness(0, 1, 8, 1);
                row.Children.Add(runsOn);
            }
        }

        clockText.Text = host.Clock();
        AutomationProperties.SetAutomationId(clockText, "MidiClockState");
        if (clockText.Parent is Panel before) before.Children.Remove(clockText);
        row.Children.Add(clockText);
        clock.Children.Add(row);
    }

    // a device leads or follows, never both: what was switched off is said, with a way back
    private void ChooseClock(string port)
    {
        ClockUndo undo = ClockChoice.Choose(host.Settings, port, host.Ports.OutputOf);
        host.Changed();
        Dispatcher.BeginInvoke(Build);
        if (ClockChoice.Said(host.Settings, undo) is not { } said) return;
        message.Show(MessageKind.Warning, said, "Undo", () =>
        {
            ClockChoice.Undo(host.Settings, undo, host.Ports.OutputOf);
            host.Changed();
            Build();
        }, UndoTime);
    }
}

/// <summary>The look every panel of live MIDI begins with.</summary>
internal static class PanelLook
{
    /// <summary>Gives a panel its name, its colours and its type.</summary>
    /// <param name="panel">The panel.</param>
    /// <param name="name">The name.</param>
    public static void Of(Control panel, string name)
    {
        panel.SetResourceReference(Control.BackgroundProperty, "Chrome");
        panel.SetResourceReference(Control.ForegroundProperty, "Text");
        (panel.FontFamily, panel.FontSize) = (new FontFamily("Segoe UI"), 12);
        AutomationProperties.SetName(panel, name);
    }
}
