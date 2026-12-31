using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Ample.Serendipity.Controls;

namespace Ample.Serendipity.MidiLive;

/// <summary>What the monitor shows of the messages it has. Pure.</summary>
/// <param name="Device">The device, or null for all.</param>
/// <param name="Channel">The channel, or 0 for all.</param>
/// <param name="Type">The type (<see cref="MidiLines.TypeOf"/>), or null for all.</param>
/// <param name="Text">A part of the line, or empty.</param>
public sealed record MonitorFilter(string? Device = null, int Channel = 0, string? Type = null, string Text = "")
{
    /// <summary>Whether a message is shown.</summary>
    /// <param name="row">The message.</param>
    /// <returns>True when it is.</returns>
    public bool Shows(MidiRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.Type.Length == 0) return true;   // that messages were left out is said whatever is chosen
        return (Device is null || row.Device == Device)
            && (Channel == 0 || row.Number == Channel)
            && (Type is null || row.Type == Type)
            && (Text.Length == 0 || row.Line.Contains(Text, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>
/// View > MIDI panels > MIDI Monitor (the design contract of M25, section 8): every message in a table. While it is paused the messages go on into the memory; the memory, the table
/// and the log are bounded, and the table is filled at most ten times a second.
/// </summary>
public sealed class MidiMonitorPanel : UserControl, IStudioPanel
{
    /// <summary>The most messages in the memory.</summary>
    public const int MostKept = 20_000;

    /// <summary>The most rows in the table.</summary>
    public const int MostRows = 5_000;

    private static readonly string[] Types =
        ["Note on", "Note off", "Control", "Bend", "Pressure", "Program", "Clock", "Start", "Continue", "Stop", "Position", "SysEx"];

    private readonly MidiPorts ports;
    private readonly string? logFolder;
    private readonly Func<string?> askSave;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly Queue<MidiRow> kept = new();
    private readonly ObservableCollection<MidiRow> shown = [];
    private readonly StateButton pause = new("Pause", StateGlyph.Pause) { IsPrimary = true };
    private readonly ComboBox devices = new() { MinWidth = 120 };
    private readonly ComboBox channels = new() { MinWidth = 60 };
    private readonly ComboBox types = new() { MinWidth = 90 };
    private readonly CheckBox clock = new() { Content = "Clock and display", ToolTip = "The clock, 24 in a quarter note, and what is sent to the display of a device" };
    private readonly CheckBox follow = new() { Content = "Follow", IsChecked = true, ToolTip = "Scroll to the newest message" };
    private readonly FindField search;
    private readonly TextBlock counts = NeonParts.Label(string.Empty, "Muted", 11);
    private readonly TextBlock logText = NeonParts.Label(string.Empty, "Muted", 11);
    private readonly TextBlock empty = NeonParts.Label("Play a key or turn a knob.", "Muted");
    private readonly TextBox whole = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MaxHeight = 96, Visibility = Visibility.Collapsed };
    private readonly ContentControl place = new() { Focusable = false };
    private readonly InlineMessage message = new();
    private DataTable table;
    private MidiMonitor? monitor;
    private IDisposable? lease;
    private bool absolute;
    private bool bytes = true;
    private IReadOnlyList<MidiRow>? frozen;   // what the table is filled from while it is paused
    private int fresh;   // the messages that came while it was paused
    private int hidden;   // the messages the filter leaves out
    private bool filling;

    /// <summary>Initializes a new instance of the <see cref="MidiMonitorPanel"/> class.</summary>
    /// <param name="ports">The ports; they are open while the panel is.</param>
    /// <param name="logFolder">The folder of the log, or null for no log.</param>
    /// <param name="askSave">Asks where an export is written, or null when the person chose nothing.</param>
    public MidiMonitorPanel(MidiPorts ports, string? logFolder, Func<string?>? askSave = null)
    {
        this.ports = ports ?? throw new ArgumentNullException(nameof(ports));
        this.logFolder = logFolder;
        this.askSave = askSave ?? (() => null);
        PanelLook.Of(this, "MIDI Monitor");
        (MinWidth, MinHeight) = (320, 120);
        pause.Click += (_, _) => Pause(!IsPaused);
        Button clear = NeonParts.Small("Clear", "Clear", "Empty the table; the log keeps its lines");
        clear.Click += (_, _) => Clear();
        Button copy = NeonParts.Small("Copy", "Copy", "The chosen rows, or all of them");
        copy.Click += (_, _) => Copy();
        Button more = NeonParts.Small("…", "More", "Export, the time and the bytes");
        more.Click += (_, _) => More(more);
        Fill(channels, "Channel", ["All channels", .. Enumerable.Range(1, 16).Select(c => c.ToString(CultureInfo.InvariantCulture))]);
        Fill(types, "Type", ["All types", .. Types]);
        Fill(devices, "Device", ["All devices"]);
        clock.Click += (_, _) =>
        {
            if (monitor is not null) monitor.ShowClock = clock.IsChecked == true;
        };
        Grid searchBox = NeonParts.SearchBox("Search", "Search", _ => { }, out search);
        (searchBox.Width, search.MinHeight, search.ToolTip) = (110, 22, "Search in the messages");
        search.TextChanged += (_, _) => Refill();
        AutomationProperties.SetName(whole, "The whole message");
        whole.FontFamily = new FontFamily("Consolas");

        WrapPanel bar = new() { Margin = new Thickness(8, 4, 8, 4) };
        foreach (FrameworkElement part in new FrameworkElement[] { pause, clear, devices, channels, types, clock, follow, searchBox, copy, more })
        {
            (part.Margin, part.VerticalAlignment) = (new Thickness(0, 1, 8, 1), VerticalAlignment.Center);
            bar.Children.Add(part);
        }

        DockPanel foot = new() { Margin = new Thickness(8, 2, 8, 4) };
        DockPanel.SetDock(logText, Dock.Right);
        foot.Children.Add(logText);
        foot.Children.Add(counts);
        AutomationProperties.SetAutomationId(counts, "MidiMonitorCounts");
        (empty.HorizontalAlignment, empty.VerticalAlignment, empty.IsHitTestVisible) = (HorizontalAlignment.Center, VerticalAlignment.Center, false);
        Grid middle = new();
        middle.Children.Add(place);
        middle.Children.Add(empty);
        DockPanel root = new();
        foreach ((UIElement part, Dock side) in new (UIElement, Dock)[] { (bar, Dock.Top), (message, Dock.Top), (foot, Dock.Bottom), (whole, Dock.Bottom) })
        {
            DockPanel.SetDock(part, side);
            root.Children.Add(part);
        }

        root.Children.Add(middle);
        Content = root;
        table = MakeTable(null);
        timer.Tick += (_, _) => ShowNew();
        ShowCounts();
    }

    /// <summary>Gets what gives how far the wheel bends, in semitones.</summary>
    public Func<double> BendRange { get; init; } = () => 2;

    /// <summary>Gets the rows in the table.</summary>
    public IReadOnlyList<MidiRow> Rows => shown;

    /// <summary>Gets a value indicating whether the table stands still.</summary>
    public bool IsPaused { get; private set; }

    /// <summary>Gets the line under the table.</summary>
    public string Counts => counts.Text;

    /// <summary>Gets the filter as it is chosen now.</summary>
    public MonitorFilter Filter => new(
        devices.SelectedIndex > 0 ? (string)devices.SelectedItem : null,
        Math.Max(0, channels.SelectedIndex),
        types.SelectedIndex > 0 ? (string)types.SelectedItem : null,
        search.Text.Trim());

    /// <inheritdoc/>
    public void Opened()
    {
        if (monitor is not null) return;
        (TextWriter? log, string? path) = OpenLog(logFolder);
        monitor = new MidiMonitor(ports, log, Stopwatch.GetTimestamp(), Stopwatch.Frequency) { ShowClock = clock.IsChecked == true, BendRange = BendRange };
        lease = ports.Open();
        foreach (MidiPortInfo port in ports.Ports) monitor.Note($"port\t{port.Name}\t{port.Role}\t{(port.HasOutput ? "output" : "no output")}\t{port.Error}");
        logText.Text = "Listening while this panel is open. Log: " + (path is null ? "off" : "on");
        logText.ToolTip = path is null ? "No log is written" : UserFolderText.Shown(path);
        timer.Start();
    }

    /// <inheritdoc/>
    public void Closed()
    {
        if (monitor is null) return;
        timer.Stop();
        ShowNew();
        monitor.Dispose();
        lease?.Dispose();
        (monitor, lease) = (null, null);
    }

    /// <summary>Stops the table, or shows what came in meanwhile.</summary>
    /// <param name="on">Whether it stands still.</param>
    public void Pause(bool on)
    {
        IsPaused = on;
        fresh = 0;
        frozen = on ? [.. kept] : null;
        (pause.Text, pause.Glyph, pause.IsLit) = on ? ("Resume", StateGlyph.Play, true) : ("Pause", StateGlyph.Pause, false);
        if (!on) Refill();
        ShowCounts();
    }

    /// <summary>Shows what came in since the last time.</summary>
    internal void ShowNew()
    {
        if (monitor?.TakeRows() is not { Count: > 0 } rows) return;
        foreach (MidiRow row in rows)
        {
            kept.Enqueue(row);
            if (!filling && row.Device.Length > 0 && !devices.Items.Contains(row.Device) && devices.Items.Count < MidiDevices.Most) devices.Items.Add(row.Device);
        }

        MonitorFilter filter = Filter;
        hidden += rows.Count(r => !filter.Shows(r));
        while (kept.Count > MostKept) if (!filter.Shows(kept.Dequeue())) hidden--;
        if (IsPaused)
        {
            fresh += rows.Count;
            ShowCounts();
            return;
        }

        List<MidiRow> pass = [.. rows.Where(filter.Shows).TakeLast(MostRows)];
        // a burst costs one drawing of the table instead of one for each row that goes
        if (pass.Count > MostRows / 4) Refill();
        else
        {
            foreach (MidiRow row in pass) shown.Add(row);
            while (shown.Count > MostRows) shown.RemoveAt(0);
        }

        if (follow.IsChecked == true && shown.Count > 0) table.ScrollIntoView(shown[^1]);
        ShowCounts();
    }

    /// <summary>The rows as text with tabs, a head line first.</summary>
    /// <param name="rows">The rows.</param>
    /// <returns>The text.</returns>
    public static string TextOf(IEnumerable<MidiRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        StringBuilder text = new();
        text.Append("Seconds\tTime\tDirection\tDevice\tPort\tChannel\tType\tData\tBytes").Append(Environment.NewLine);
        foreach (MidiRow row in rows) text.Append(row.Export).Append(Environment.NewLine);
        return text.ToString();
    }

    private static (TextWriter? Log, string? Path) OpenLog(string? folder)
    {
        if (folder is null) return (null, null);
        try
        {
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, "midi-monitor-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".log");
            return (new StreamWriter(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read)), path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (null, null);
        }
    }

    private void Fill(ComboBox box, string name, IEnumerable<string> items)
    {
        filling = true;
        try
        {
            foreach (string item in items) box.Items.Add(item);
            box.SelectedIndex = 0;
        }
        finally
        {
            filling = false;
        }

        AutomationProperties.SetName(box, name);
        box.SelectionChanged += (_, _) => Refill();
    }

    // the columns depend on what is shown of the time and the bytes; the widths the person made stay
    private DataTable MakeTable(IReadOnlyList<double>? widths)
    {
        DataTable made = new("MIDI messages") { ItemsSource = shown, SelectionMode = SelectionMode.Extended };
        made.AddColumn("Time", absolute ? nameof(MidiRow.ClockTime) : nameof(MidiRow.Seconds), 92, number: true);
        made.AddColumn("Dir", nameof(MidiRow.Direction), 40);
        made.AddColumn("Device", nameof(MidiRow.Device), 180);
        made.AddColumn("Ch", nameof(MidiRow.Channel), 36, number: true);
        made.AddColumn("Type", nameof(MidiRow.Type), 80);
        made.AddColumn("Data", nameof(MidiRow.Data), 230);
        if (bytes) made.AddColumn("Bytes", nameof(MidiRow.Bytes), 200);
        made.UseWidths(widths);
        made.SelectionChanged += (_, _) => ShowWhole();
        place.Content = made;
        return made;
    }

    private void More(Button at)
    {
        ContextMenu menu = new() { PlacementTarget = at, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        MenuItem export = new() { Header = "Export…", ToolTip = "All messages in the memory that the filter shows, as text" };
        export.Click += (_, _) => Export();
        menu.Items.Add(export);
        menu.Items.Add(new Separator());
        void Add(string text, bool on, Action act)
        {
            MenuItem item = new() { Header = text, IsCheckable = true, IsChecked = on };
            item.Click += (_, _) => act();
            menu.Items.Add(item);
        }

        Add("Time of the day", absolute, () => ShowColumns(!absolute, bytes));
        Add("Bytes", bytes, () => ShowColumns(absolute, !bytes));
        menu.IsOpen = true;
    }

    /// <summary>Chooses the columns.</summary>
    /// <param name="timeOfDay">The time of the day, or the seconds since the start.</param>
    /// <param name="withBytes">Whether the bytes are shown.</param>
    internal void ShowColumns(bool timeOfDay, bool withBytes)
    {
        IReadOnlyList<double> widths = table.Widths();
        (absolute, bytes) = (timeOfDay, withBytes);
        table = MakeTable(widths);
    }

    private void Refill()
    {
        if (filling) return;
        MonitorFilter filter = Filter;
        hidden = kept.Count(r => !filter.Shows(r));
        table.ItemsSource = null;   // no drawing for each of the rows
        try
        {
            shown.Clear();
            foreach (MidiRow row in (frozen ?? (IEnumerable<MidiRow>)kept).Where(filter.Shows).TakeLast(MostRows)) shown.Add(row);
        }
        finally
        {
            table.ItemsSource = shown;
        }

        ShowCounts();
    }

    private void Clear()
    {
        kept.Clear();
        shown.Clear();
        if (IsPaused) frozen = [];
        (fresh, hidden) = (0, 0);
        ShowCounts();
    }

    private void ShowCounts()
    {
        static string Many(int n) => n.ToString("N0", CultureInfo.InvariantCulture);
        empty.Visibility = kept.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        string text = Many(kept.Count) + (kept.Count == 1 ? " message" : " messages");
        if (hidden > 0) text += $", {Many(hidden)} not shown by the filter";
        counts.Text = text + (IsPaused ? $". Paused, {Many(fresh)} new." : string.Empty);
    }

    // a system exclusive message is longer than its row
    private void ShowWhole()
    {
        bool one = table.SelectedItems.Count == 1 && table.SelectedItem is MidiRow { Whole.Length: > 0 };
        whole.Text = one ? ((MidiRow)table.SelectedItem).Whole : string.Empty;
        whole.Visibility = one ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Copy()
    {
        IEnumerable<MidiRow> rows = table.SelectedItems.Count > 0 ? table.SelectedItems.OfType<MidiRow>().OrderBy(r => r.At) : shown;
        try
        {
            Clipboard.SetText(TextOf(rows));
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            message.Show(MessageKind.Warning, "Another program holds the clipboard. Copy again.", until: TimeSpan.FromSeconds(8));
        }
    }

    /// <summary>Writes the messages the filter shows to the file the person chooses.</summary>
    internal void Export()
    {
        if (askSave() is not { } path) return;
        MonitorFilter filter = Filter;
        List<MidiRow> rows = [.. kept.Where(filter.Shows)];
        try
        {
            File.WriteAllText(path, TextOf(rows));
            message.Show(MessageKind.Done, $"{rows.Count} messages exported.", until: TimeSpan.FromSeconds(8));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            message.Show(MessageKind.Error, "Not exported: " + ex.Message);
        }
    }
}
