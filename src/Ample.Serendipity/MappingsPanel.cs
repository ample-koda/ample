using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using Ample.Serendipity.Controls;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity;

/// <summary>A mapping that is kept somewhere else (a pad of Perform, a key of the computer): it is in the list, and its owner changes it.</summary>
/// <param name="Group">Its place in the filter: "Perform".</param>
/// <param name="Control">The control.</param>
/// <param name="Device">The device, or an empty text.</param>
/// <param name="Does">What it does.</param>
/// <param name="Remove">Removes it.</param>
public sealed record OtherMapping(string Group, string Control, string Device, string Does, Action Remove)
{
    /// <summary>Gets how its values are counted, or null when that is no choice.</summary>
    public KnobEncoding? Encoding { get; init; }

    /// <summary>Gets a value indicating whether it only takes steps (a jog wheel), so Absolute is no choice.</summary>
    public bool StepsOnly { get; init; }

    /// <summary>Gets what sets how its values are counted.</summary>
    public Action<KnobEncoding>? SetEncoding { get; init; }
}

/// <summary>What the MIDI Mappings panel needs from the Studio.</summary>
public sealed record MappingsHost
{
    /// <summary>Gets a value indicating whether the Studio has Perform (<see cref="Experimental"/>); without it nothing here speaks of it.</summary>
    public bool HasPerform { get; init; } = Experimental.Perform;

    /// <summary>Gets what gives the mappings that are kept somewhere else.</summary>
    public Func<IReadOnlyList<OtherMapping>>? Others { get; init; }

    /// <summary>Gets what asks for a file to open or to save (true), or null for the dialogs of Windows.</summary>
    public Func<bool, string?>? PickFile { get; init; }
}

/// <summary>A row of the list of mappings.</summary>
public sealed class MappingRow : INotifyPropertyChanged
{
    private string value = "-";

    /// <inheritdoc/>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Gets the control: Knob 1 (CC 21).</summary>
    public string Control { get; init; } = string.Empty;

    /// <summary>Gets the device, with a word when it is not there.</summary>
    public string Device { get; init; } = string.Empty;

    /// <summary>Gets what it does.</summary>
    public string Does { get; init; } = string.Empty;

    /// <summary>Gets the range, or what a button does.</summary>
    public string Range { get; init; } = string.Empty;

    /// <summary>Gets where it is kept, in a word.</summary>
    public string Kept { get; init; } = string.Empty;

    /// <summary>Gets or sets the value of the target now.</summary>
    public string Value
    {
        get => value;
        set
        {
            if (this.value == value) return;
            this.value = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Value)));
        }
    }

    /// <summary>Gets the scope, for a mapping of MIDI Learn.</summary>
    public LearnScope Scope { get; init; }

    /// <summary>Gets the key of the control, or an empty text for a mapping that is kept somewhere else.</summary>
    public string Key { get; init; } = string.Empty;

    /// <summary>Gets the mapping, or null for one that is kept somewhere else.</summary>
    public MidiMapping? Mapping { get; init; }

    /// <summary>Gets the mapping that is kept somewhere else, or null.</summary>
    public OtherMapping? Other { get; init; }

    /// <summary>The row of a mapping.</summary>
    /// <param name="scope">Where it is kept.</param>
    /// <param name="key">The key of the control.</param>
    /// <param name="mapping">The mapping.</param>
    /// <returns>The row.</returns>
    public static MappingRow Of(LearnScope scope, string key, MidiMapping mapping)
    {
        ArgumentNullException.ThrowIfNull(mapping);
        LearnTarget target = mapping.Target;
        bool gone = !target.IsGlobal && KnobLearn.Song?.HasBlock(target.Block) == false;
        LearnTarget? home = gone || target.IsGlobal || KnobLearn.Song is not { } from ? target : from.Home(target);
        bool button = target.Command is not null || mapping.Press is not null || ControlKeys.Read(key) is { Note: true };
        return new MappingRow
        {
            Scope = scope,
            Key = key,
            Mapping = mapping,
            Control = KnobLearn.NameOn(key, mapping.Device),
            Device = mapping.Device is not { } device ? "Any" : KnobLearn.IsConnected(device) ? device : device + " (Not connected)",
            Does = gone ? $"{target.Label} ({target.Block} is not in this song)" : home?.Label ?? $"{target.Label} ({target.Block} has sections and does not read {target.Name})",
            Range = target.Command is null ? RangeText(mapping) + (button ? ", " + PressText(mapping) : mapping.Invert ? ", inverted" : string.Empty) : PressText(mapping),
            Kept = scope == LearnScope.Global ? "Global" : "Project",
            Value = KnobLearn.ValueOf(target) ?? "-",
        };
    }

    /// <summary>The row of a mapping that is kept somewhere else.</summary>
    /// <param name="other">The mapping.</param>
    /// <returns>The row.</returns>
    public static MappingRow Of(OtherMapping other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return new MappingRow { Other = other, Control = other.Control, Device = other.Device, Does = other.Does, Kept = other.Group };
    }

    /// <summary>Whether a text is in one of its columns.</summary>
    /// <param name="search">The text; an empty one is in every row.</param>
    /// <returns>True when it is.</returns>
    public bool Has(string search) => new[] { Control, Device, Does, Kept }.Any(t => t.Contains(search, StringComparison.OrdinalIgnoreCase));

    private static string PressText(MidiMapping mapping) => mapping.Press == ButtonPress.Momentary ? "Momentary" : "Toggle";

    private static string RangeText(MidiMapping mapping)
    {
        if (KnobLearn.RangeOf(mapping.Target) is { } range) return Knob.Format(range.ValueOf(mapping.Min), range.Decimals) + " to " + range.TextOf(mapping.Max);
        return string.Create(CultureInfo.InvariantCulture, $"{mapping.Min * 100:0.#} to {mapping.Max * 100:0.#} %");
    }
}

/// <summary>
/// The MIDI Mappings panel (M25, contract part 8): every control that is mapped, on which device, what it does and its value now. What is learned is said above the
/// list; the choices of the chosen mapping stand under it. Nothing is removed without a way back.
/// </summary>
public sealed class MappingsPanel : UserControl, IStudioPanel
{
    private static readonly TimeSpan UndoTime = TimeSpan.FromSeconds(8);
    private readonly MappingsHost host;
    private readonly DataTable table = new("MIDI Mappings");
    private readonly ComboBox show = new() { MinWidth = 110 };
    private readonly StateButton learn = new("MIDI Learn", StateGlyph.Learn) { IsPrimary = true, ToolTip = "Then click the knob to map, and turn a control" };
    private readonly LearnLine line = new();
    private readonly InlineMessage message = new();
    private readonly TextBlock empty = NeonParts.Label("No mappings. Right click a knob and choose MIDI Learn, or press MIDI Learn here and click a knob.", "Muted", 12);
    private readonly DockPanel confirm = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 4, 0, 4) };
    private readonly StackPanel details = new();
    private readonly DispatcherTimer values = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private string search = string.Empty;
    private bool filling;
    private bool wired;
    private object? shownFor;   // the song the ranges were read from
    private List<(LearnScope Scope, string Key, MidiMapping? Mapping, string Other)> listed = [];   // what the list held when it was filled last

    /// <summary>Initializes a new instance of the <see cref="MappingsPanel"/> class.</summary>
    /// <param name="host">What it needs from the Studio.</param>
    public MappingsPanel(MappingsHost host)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        MinWidth = 360;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        AutomationProperties.SetName(this, "MIDI Mappings");
        table.AddColumn("Control", nameof(MappingRow.Control), 130);
        table.AddColumn("Device", nameof(MappingRow.Device), 130);
        table.AddColumn("Does", nameof(MappingRow.Does), 190);
        table.AddColumn("Value", nameof(MappingRow.Value), 80, number: true);
        table.AddColumn("Range", nameof(MappingRow.Range), 150);
        table.AddColumn("Scope", nameof(MappingRow.Kept), 70);
        table.Stretch(2, 190);   // "Does" has the longest text
        table.SelectionChanged += (_, _) =>
        {
            if (!filling) ShowDetails();
        };
        table.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Delete || Chosen is null) return;
            e.Handled = true;
            RemoveChosen();
        };
        (empty.TextWrapping, empty.TextTrimming, empty.Margin, empty.VerticalAlignment) =
            (TextWrapping.Wrap, TextTrimming.None, new Thickness(8, 12, 8, 12), VerticalAlignment.Top);

        DockPanel all = new() { Margin = new Thickness(8) };
        foreach (UIElement part in new UIElement[] { Toolbar(), line, message, confirm })
        {
            DockPanel.SetDock(part, Dock.Top);
            all.Children.Add(part);
        }

        ScrollViewer under = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 190, Content = details };
        DockPanel.SetDock(under, Dock.Bottom);
        all.Children.Add(under);
        Grid list = new();
        list.Children.Add(table);
        list.Children.Add(empty);
        all.Children.Add(list);
        Content = all;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) e.Handled = KnobLearn.Cancel();
        };
        values.Tick += (_, _) => ShowValues();
        Fill();
    }

    /// <summary>Gets the rows that are shown.</summary>
    public IReadOnlyList<MappingRow> Rows => [.. table.Items.OfType<MappingRow>()];

    /// <summary>Gets the chosen row, or null.</summary>
    public MappingRow? Chosen => table.SelectedItem as MappingRow;

    /// <summary>Gets what is said about a change, or an empty text.</summary>
    public string MessageText => message.Text;

    /// <summary>Gets the question before every mapping goes, or an empty text.</summary>
    public string Question => confirm.Visibility == Visibility.Visible ? ((TextBlock)confirm.Children[^1]).Text : string.Empty;

    /// <summary>The panel is shown.</summary>
    public void Opened()
    {
        if (!wired) KnobLearn.Changed += Changed;
        wired = true;
        Changed();
        values.Start();
    }

    /// <summary>The panel is closed.</summary>
    public void Closed()
    {
        values.Stop();
        if (wired) KnobLearn.Changed -= Changed;
        wired = false;
        if (KnobLearn.Picking) KnobLearn.Pick(false);
    }

    /// <summary>Chooses the mapping of a target (Edit mapping at a parameter).</summary>
    /// <param name="target">The target.</param>
    public void Choose(LearnTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        (show.SelectedIndex, search) = (0, string.Empty);
        Fill();
        table.SelectedItem = Rows.FirstOrDefault(r => r.Mapping?.Target.Key == target.Key);
        if (table.SelectedItem is { } row) table.ScrollIntoView(row);
        ShowDetails();
    }

    /// <summary>Removes the chosen mapping; for a while it can be put back.</summary>
    public void RemoveChosen()
    {
        if (Chosen is not { } row) return;
        if (row.Other is { } other)
        {
            other.Remove();   // its owner has its own undo
            Fill();
            message.Show(MessageKind.Done, $"Mapping of {other.Control} removed. Undo is in {other.Group}.", until: UndoTime);
            return;
        }

        Said(KnobLearn.Remove([(row.Scope, row.Key)]));
    }

    /// <summary>Asks before every mapping of a scope goes.</summary>
    /// <param name="scope">The scope.</param>
    public void AskRemoveAll(LearnScope scope)
    {
        Fill();   // the question is about what is there now
        List<KeyValuePair<string, MidiMapping>> asked = [.. KnobLearn.Of(scope).Mappings];
        int count = asked.Count;
        if (count == 0) return;
        confirm.Children.Clear();
        Button no = NeonParts.Small("Cancel", "Cancel", "Keep the mappings"), yes = NeonParts.Small("Remove", "Remove", "Remove them; Undo puts them back");
        no.Click += (_, _) => confirm.Visibility = Visibility.Collapsed;
        yes.Click += (_, _) =>
        {
            confirm.Visibility = Visibility.Collapsed;
            // only what was counted, also when a mapping came since
            Said(KnobLearn.Remove([.. asked.Where(m => KnobLearn.Of(scope).Find(m.Key) == m.Value).Select(m => (scope, m.Key))]));
        };
        TextBlock question = NeonParts.Label(
            scope == LearnScope.Global ? $"Remove {count} global mapping{Many(count)}?" : $"Remove {count} mapping{Many(count)} of this project?", "Text", 12);
        foreach (Button button in new[] { no, yes })
        {
            DockPanel.SetDock(button, Dock.Right);
            confirm.Children.Add(button);
        }

        confirm.Children.Add(question);
        confirm.Visibility = Visibility.Visible;
        no.Focus();
    }

    /// <summary>Reads a preset and puts its mappings in; the ones of controls that are used go, and Undo puts them back.</summary>
    /// <param name="text">The text of the preset.</param>
    public void UsePreset(string text)
    {
        (MappingPreset? preset, string? error) = MidiPresets.ReadMappings(text);
        if (preset is null)
        {
            message.Show(MessageKind.Error, error ?? string.Empty);
            return;
        }

        Dictionary<string, MidiMapping> found = [];
        foreach (PresetMapping m in preset.Mappings)
        {
            LearnTarget? target = m.Command is { } command ? LearnTarget.For(command)
                : m.Chosen is { } knob ? LearnTarget.OfChosen(knob)
                : m.Level is { } level ? LearnTarget.OfLevel(level)
                : m is { Block: { } block, Name: { } name } ? new LearnTarget(block, name) : null;
            if (target is null) continue;
            found[m.Control] = new MidiMapping(target)
            {
                Mode = new KnobMode(m.Encoding, m.Takeover),
                Min = m.Min,
                Max = m.Max,
                Invert = m.Invert,
                Press = m.Momentary ? ButtonPress.Momentary : m.Toggle ? ButtonPress.Toggle : null,
            };
        }

        int replaced = found.Count(m => KnobLearn.Of(m.Value.Target.Item.Scope).Find(m.Key) is { } was && was.Target.Key != m.Value.Target.Key);
        int all = preset.Mappings.Count + preset.Skipped, taken = KnobLearn.Take(LearnScope.Global, found), full = found.Count - taken;
        string said = full == 0 ? MidiPresets.Said(taken, all - taken, "mappings") : $"Loaded {taken} of {all} mappings; the list is full.";
        if (full > 0 && all > found.Count) said += $" {all - found.Count} {(all - found.Count == 1 ? "was" : "were")} not valid.";
        if (full == 0 && replaced > 0) said += $" {replaced} {(replaced == 1 ? "control does" : "controls do")} something else now.";
        if (preset.Device.Length > 0 && !KnobLearn.IsConnected(preset.Device)) said += " Made for " + preset.Device + ".";
        Said(said, taken < all ? MessageKind.Warning : MessageKind.Done);
    }

    private static string Many(int count) => count == 1 ? string.Empty : "s";

    private DockPanel Toolbar()
    {
        foreach (string word in new[] { "All", "This project", "Global" }) show.Items.Add(word);
        if (host.HasPerform) show.Items.Add("Perform");
        show.SelectedIndex = 0;
        AutomationProperties.SetName(show, "Show");
        show.SelectionChanged += (_, _) => Fill();
        learn.Click += (_, _) => KnobLearn.Pick(!KnobLearn.Picking);
        Button actions = NeonParts.Small("Map an action ▾", "Map an action", "Play, Stop, Record and others, and the knobs of the chosen block");
        actions.Click += (_, _) => ActionMenu(actions).IsOpen = true;
        Button presets = NeonParts.Small("Presets ▾", "Presets", "Load and save mappings");
        presets.Click += (_, _) => PresetMenu(presets).IsOpen = true;
        Button more = NeonParts.Small("…", "More", "More choices for mappings");
        more.Click += (_, _) => MoreMenu(more).IsOpen = true;
        Grid box = NeonParts.SearchBox("Search", "Search mappings", text =>
        {
            search = text;
            Fill();
        }, out _);
        (box.Margin, box.Width, box.VerticalAlignment) = (new Thickness(0, 2, 8, 2), 170, VerticalAlignment.Center);

        // a narrow panel gives the search a line of its own; it never disappears
        WrapPanel left = new();
        StackPanel start = new() { Orientation = Orientation.Horizontal }, filter = new() { Orientation = Orientation.Horizontal };
        StackPanel right = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        right.SetBinding(MinHeightProperty, new Binding(nameof(ActualHeight)) { Source = start });   // level with the first line, also when there are more
        TextBlock label = NeonParts.Label("Show", "Muted", 11);
        label.Margin = new Thickness(0, 0, 4, 0);
        (show.Margin, show.VerticalAlignment, start.Margin) = (new Thickness(0, 0, 8, 0), VerticalAlignment.Center, new Thickness(0, 2, 12, 2));
        actions.Margin = new Thickness(4, 0, 0, 0);
        start.Children.Add(learn);
        start.Children.Add(actions);
        filter.Children.Add(label);
        filter.Children.Add(show);
        foreach (UIElement part in new UIElement[] { start, filter, box }) left.Children.Add(part);
        right.Children.Add(presets);
        right.Children.Add(more);
        DockPanel bar = new() { MinHeight = 30, Margin = new Thickness(0, 0, 0, 4) };
        right.Margin = new Thickness(0, 2, 0, 2);
        DockPanel.SetDock(right, Dock.Right);
        bar.Children.Add(right);
        bar.Children.Add(left);
        return bar;
    }

    private static ContextMenu Menu(UIElement anchor) => new() { PlacementTarget = anchor, Placement = PlacementMode.Bottom };

    private static MenuItem Item(ItemsControl menu, string text, Action act)
    {
        MenuItem item = new() { Header = text };
        item.Click += (_, _) => act();
        menu.Items.Add(item);
        return item;
    }

    private static ContextMenu ActionMenu(UIElement anchor)
    {
        ContextMenu menu = Menu(anchor);
        foreach ((string command, string label) in LearnTarget.Commands) Item(menu, label, () => KnobLearn.Learn(LearnTarget.For(command)!));
        menu.Items.Add(new Separator());
        foreach (StudioLevel level in StudioLevel.All) Item(menu, level.Name, () => KnobLearn.Learn(LearnTarget.OfLevel(level.Key)!));
        MenuItem knobs = new() { Header = "Knobs of the chosen block" };
        for (int knob = 1; knob <= LearnTarget.ChosenKnobs; knob++)
        {
            LearnTarget target = LearnTarget.OfChosen(knob)!;
            Item(knobs, "Knob " + knob.ToString(CultureInfo.InvariantCulture), () => KnobLearn.Learn(target));
        }

        menu.Items.Add(new Separator());
        menu.Items.Add(knobs);
        return menu;
    }

    private ContextMenu PresetMenu(UIElement anchor)
    {
        ContextMenu menu = Menu(anchor);
        Item(menu, "Load preset…", LoadPreset);
        Item(menu, "Save preset…", SavePreset).IsEnabled = KnobLearn.State.Mappings.Count + KnobLearn.Global.Mappings.Count > 0;
        return menu;
    }

    private ContextMenu MoreMenu(UIElement anchor)
    {
        ContextMenu menu = Menu(anchor);
        Item(menu, "Undo", () => KnobLearn.Undo()).IsEnabled = KnobLearn.CanUndo;
        menu.Items.Add(new Separator());
        Item(menu, "Remove all mappings of this project…", () => AskRemoveAll(LearnScope.Project)).IsEnabled = KnobLearn.State.Mappings.Count > 0;
        Item(menu, "Remove all global mappings…", () => AskRemoveAll(LearnScope.Global)).IsEnabled = KnobLearn.Global.Mappings.Count > 0;
        return menu;
    }

    private string? PickFile(bool save)
    {
        if (host.PickFile is { } pick) return pick(save);
        const string kinds = "Mappings preset (*.json)|*.json";
        Microsoft.Win32.FileDialog dialog = save
            ? new Microsoft.Win32.SaveFileDialog { Filter = kinds, FileName = "midi-mappings.json" }
            : new Microsoft.Win32.OpenFileDialog { Filter = kinds };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    private void LoadPreset()
    {
        if (PickFile(save: false) is not { } path) return;
        try
        {
            if (new FileInfo(path).Length > MidiPresets.MaxBytes) message.Show(MessageKind.Error, "The preset is larger than 64 KB.");
            else UsePreset(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            message.Show(MessageKind.Error, "The preset was not read: " + ex.Message);
        }
    }

    private void SavePreset()
    {
        if (PickFile(save: true) is not { } path) return;
        Dictionary<string, MidiMapping> all = new(KnobLearn.Global.Mappings);
        foreach ((string key, MidiMapping mapping) in KnobLearn.State.Mappings) all[key] = mapping;   // what counts here counts in the preset
        List<string> devices = [.. all.Values.Select(m => m.Device).OfType<string>().Distinct()];
        try
        {
            List<PresetMapping> list = [.. all.Take(MidiPresets.MaxMappings).Select(m => PresetOf(m.Key, m.Value))];
            File.WriteAllText(path, MidiPresets.Write(new MappingPreset(Path.GetFileNameWithoutExtension(path), devices.Count == 1 ? devices[0] : string.Empty, list)));
            int left = all.Count - list.Count;
            message.Show(
                left > 0 ? MessageKind.Warning : MessageKind.Done,
                left > 0 ? $"Saved {list.Count} of {all.Count} mappings. A preset holds {MidiPresets.MaxMappings}."
                    : $"Saved {all.Count} mapping{Many(all.Count)}.",
                until: UndoTime);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            message.Show(MessageKind.Error, "The preset was not saved: " + ex.Message);
        }
    }

    /// <summary>A mapping as a preset holds it.</summary>
    /// <param name="key">The key of the control.</param>
    /// <param name="m">The mapping.</param>
    /// <returns>The entry.</returns>
    internal static PresetMapping PresetOf(string key, MidiMapping m) =>
        new(key, m.Target.IsGlobal ? null : m.Target.Block, m.Target.IsGlobal ? null : m.Target.Name, m.Target.Command)
        {
            Chosen = m.Target.Chosen,
            Level = m.Target.Level,
            Toggle = m.Press == ButtonPress.Toggle && m.Target.Command is null && ControlKeys.Read(key) is { Note: false },
            Encoding = m.Mode.Encoding,
            Takeover = m.Mode.Takeover,
            Min = m.Min,
            Max = m.Max,
            Invert = m.Invert,
            Momentary = m.Press == ButtonPress.Momentary,
        };

    private void Said(string text, MessageKind kind = MessageKind.Done)
    {
        if (text.Length == 0) return;
        message.Show(kind, text, KnobLearn.CanUndo ? "Undo" : null, () => KnobLearn.Undo(), UndoTime);
    }

    private void Changed()
    {
        line.Refresh();
        learn.IsLit = KnobLearn.Picking || KnobLearn.Flow.Active;
        if (KnobLearn.Flow.Phase == LearnPhase.Waiting) message.Clear();
        Fill();
        if (KnobLearn.Flow.Phase == LearnPhase.Assigned && KnobLearn.Asked is { } made && Chosen?.Mapping?.Target.Key != made.Key)
        {
            table.SelectedItem = Rows.FirstOrDefault(r => r.Key == KnobLearn.Flow.Control!.Key && r.Mapping!.Target.Key == made.Key);
        }
    }

    private void Fill()
    {
        (LearnScope Scope, string Key, OtherMapping? Other)? was = Chosen is { } chosen ? (chosen.Scope, chosen.Key, chosen.Other) : null;
        bool otherSong = !ReferenceEquals(shownFor, KnobLearn.Song?.Document);
        shownFor = KnobLearn.Song?.Document;
        List<MappingRow> rows = [];
        if (show.SelectedIndex is 0 or 1) rows.AddRange(KnobLearn.State.Mappings.Select(m => MappingRow.Of(LearnScope.Project, m.Key, m.Value)));
        if (show.SelectedIndex is 0 or 2) rows.AddRange(KnobLearn.Global.Mappings.Select(m => MappingRow.Of(LearnScope.Global, m.Key, m.Value)));
        if (show.SelectedIndex is 0 or 3) rows.AddRange((host.Others?.Invoke() ?? []).Select(MappingRow.Of));
        List<(LearnScope Scope, string Key, MidiMapping? Mapping, string Other)> now =
            [.. rows.Select(r => (r.Scope, r.Key, r.Mapping, r.Other is { } o ? $"{o.Group}|{o.Control}|{o.Device}|{o.Does}" : string.Empty))];
        if (otherSong || KnobLearn.Picking || KnobLearn.Flow.Active || !now.SequenceEqual(listed)) confirm.Visibility = Visibility.Collapsed;   // it asked about another list
        listed = now;
        filling = true;
        try
        {
            table.ItemsSource = rows.Where(r => r.Has(search)).ToList();
            table.SelectedItem = was is { } w ? Rows.FirstOrDefault(r => r.Scope == w.Scope && r.Key == w.Key && r.Other == w.Other) : null;
        }
        finally
        {
            filling = false;
        }

        empty.Text = rows.Count > 0 ? "No mapping with this text." : show.SelectedIndex == 3 ? "No mappings of Perform."
            : "No mappings. Right click a knob and choose MIDI Learn, or press MIDI Learn here and click a knob.";
        empty.Visibility = table.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        table.Visibility = table.Items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (!details.IsKeyboardFocusWithin || Chosen is null) ShowDetails();   // a value that is being typed is not taken away
    }

    private void ShowValues()
    {
        if (!IsVisible) return;
        if (!ReferenceEquals(KnobLearn.Song?.Document, shownFor)) Fill();   // the ranges have the units of the blocks of this song
        foreach (MappingRow row in Rows)
        {
            if (row.Mapping is { } mapping) row.Value = KnobLearn.ValueOf(mapping.Target) ?? "-";
        }
    }

    private void ShowDetails()
    {
        details.Children.Clear();
        if (Chosen is not { } row) return;
        SectionHead head = new(row.Control + ": " + row.Does);
        Button remove = NeonParts.Small("Remove mapping", "Remove mapping", "Remove this mapping (Delete)");
        remove.Click += (_, _) => RemoveChosen();
        head.Add(remove);
        details.Children.Add(head);

        // a line for what belongs together: how it works, how far it goes, and for which device and projects it counts
        WrapPanel[] lines = [new FieldLine(), new FieldLine(), new FieldLine()];
        void Add(int at, string label, UIElement control, string? tip = null)
        {
            lines[at].Children.Add(new FieldRow(label, control, tip) { Margin = new Thickness(0, 2, 24, 2) });
        }

        if (row.Mapping is { } mapping)
        {
            AddFields(row, mapping, Add);
        }
        else if (row.Other is { Encoding: { } encoding, SetEncoding: { } set })
        {
            Add(0, "Knob type", Types(encoding, set, row.Other.StepsOnly), "How the values of the control are counted");
        }

        foreach (WrapPanel line in lines.Where(l => l.Children.Count > 0)) details.Children.Add(line);
    }

    // the fields follow a choice at once; the focus stays on the choice
    private void DrawAgain(string field)
    {
        bool focused = details.IsKeyboardFocusWithin;
        ShowDetails();
        if (!focused || Field(field) is not SegmentedChoice choice) return;
        choice.UpdateLayout();
        choice.Children.OfType<RadioButton>().FirstOrDefault(b => b.IsChecked == true)?.Focus();
    }

    /// <summary>The control of a field of the chosen mapping, or null when it is not shown.</summary>
    /// <param name="name">The label.</param>
    /// <returns>The control.</returns>
    internal UIElement? Field(string name) => details.Children.OfType<WrapPanel>().SelectMany(w => w.Children.OfType<FieldRow>())
        .Select(r => r.Children[^1]).FirstOrDefault(c => AutomationProperties.GetName(c) == name);

    private static ComboBox Types(KnobEncoding now, Action<KnobEncoding> chosen, bool stepsOnly = false)
    {
        ComboBox box = new() { MinWidth = 170 };
        List<(KnobEncoding Encoding, string Word, string Label)> types = [.. KnobEncodings.All.Where(e => !stepsOnly || e.Encoding != KnobEncoding.Absolute)];
        foreach ((_, _, string label) in types) box.Items.Add(label);
        box.SelectedIndex = types.FindIndex(e => e.Encoding == now);
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedIndex >= 0) chosen(types[box.SelectedIndex].Encoding);
        };
        return box;
    }

    private void AddFields(MappingRow row, MidiMapping mapping, Action<int, string, UIElement, string?> add)
    {
        // a control takes the mapping of now, not the one the panel was drawn with: two choices in a row both stay
        void Change(Func<MidiMapping, MidiMapping> to)
        {
            if (KnobLearn.Of(row.Scope).Find(row.Key) is not { } now || to(now) is not { } next || next == now) return;
            KnobLearn.Change(row.Scope, row.Key, next);
            Said("Changed.");
        }

        LearnTarget target = mapping.Target;
        bool note = ControlKeys.Read(row.Key) is { Note: true }, action = target.Command is not null, button = note || action || mapping.Press is not null;
        List<Segment> kinds = action || note ? [] : [new("Knob", "The values turn it")];
        int first = kinds.Count;
        kinds.AddRange([new("Toggle", "Every press changes it"), new("Momentary", "On while the button is down")]);
        SegmentedChoice press = new("Works as", kinds, !button ? 0 : first + (mapping.Press == ButtonPress.Momentary ? 1 : 0));
        press.Chosen += i =>
        {
            Change(m => m with { Press = i < first ? null : i == first ? ButtonPress.Toggle : ButtonPress.Momentary });
            DrawAgain("Works as");   // a knob and a button have other fields
        };
        add(0, "Works as", press, null);

        if (!button)
        {
            SegmentedChoice takeover = new("Takeover", [new("Pick up", "Waits until the knob passes the value"), new("Scale", "Moves by the part of the way that is left"),
                new("Jump", "Goes to the knob at once")], mapping.Mode.Takeover switch { KnobTakeover.Pickup => 0, KnobTakeover.Scale => 1, _ => 2 });
            takeover.IsEnabled = mapping.Mode.Encoding == KnobEncoding.Absolute;   // steps have no place to take over
            ComboBox types = Types(mapping.Mode.Encoding, e =>
            {
                Change(m => m with { Mode = m.Mode with { Encoding = e } });
                takeover.IsEnabled = e == KnobEncoding.Absolute;
            });
            add(0, "Knob type", types, "How the values of the control are counted");
            takeover.Chosen += i => Change(m => m with { Mode = m.Mode with { Takeover = i switch { 0 => KnobTakeover.Pickup, 1 => KnobTakeover.Scale, _ => KnobTakeover.Direct } } });
            add(0, "Takeover", takeover, "What a knob does that stands elsewhere than the value");
        }

        if (!action)
        {
            AddRange(mapping, Change, add);
            CheckBox invert = new() { IsChecked = mapping.Invert, VerticalAlignment = VerticalAlignment.Center };
            invert.Click += (_, _) => Change(m => m with { Invert = invert.IsChecked == true });
            if (!button || mapping.Press == ButtonPress.Momentary) add(1, "Invert", invert, "To the right turns it down");
        }

        ComboBox device = new() { MinWidth = 150 };
        device.Items.Add("Any");
        if (mapping.Device is { } own) device.Items.Add(own);
        device.SelectedIndex = mapping.Device is null ? 0 : 1;
        device.SelectionChanged += (_, _) => Change(m => m with { Device = device.SelectedIndex == 1 ? (string)device.SelectedItem : null });
        add(2, "Device", device, "Only this device; while it is not connected, any device works");
        if (target.IsGlobal && target.Level is null) AddScope(row, add);
        add(2, "MIDI message", NeonParts.Label(ControlKeys.Address(row.Key), "Text", 12), null);
    }

    private void AddScope(MappingRow row, Action<int, string, UIElement, string?> add)
    {
        SegmentedChoice scope = new("Scope", [new("Project", "For this project; counts before a global mapping"), new("Global", "For every project")], row.Scope == LearnScope.Project ? 0 : 1);
        scope.Chosen += _ =>
        {
            if (KnobLearn.Move(row.Scope, row.Key) is not { } why) return;
            message.Show(MessageKind.Warning, why, until: UndoTime);
            ShowDetails();
        };
        add(2, "Scope", scope, null);
    }

    // the range in the unit of the parameter; in percent for one whose values are not known now
    private void AddRange(MidiMapping mapping, Action<Func<MidiMapping, MidiMapping>> change, Action<int, string, UIElement, string?> add)
    {
        ParameterRange range = KnobLearn.RangeOf(mapping.Target) ?? new ParameterRange(0, 100, "%", 0, false);
        UnitRange unit = new(range.Min, range.Max, range.Unit, range.Decimals, Math.Pow(10, -range.Decimals));
        UnitField min = new("Min", unit, range.ValueOf(mapping.Min)), max = new("Max", unit, range.ValueOf(mapping.Max));
        void Written(UnitField field, Func<MidiMapping, double, MidiMapping> with) => field.Changed += value => change(now =>
        {
            MidiMapping next = with(now, range.PlaceOf(value));
            if (MidiMapping.IsRange(next.Min, next.Max)) return next;
            message.Show(MessageKind.Warning, "Min has to be below Max. Invert turns the direction around.", until: UndoTime);
            field.Value = range.ValueOf(ReferenceEquals(field, min) ? now.Min : now.Max);
            return now;
        });
        Written(min, (m, place) => m with { Min = place });
        Written(max, (m, place) => m with { Max = place });
        TextBlock to = NeonParts.Label("to", "Text", 12);
        to.Margin = new Thickness(8, 0, 8, 0);
        StackPanel both = new() { Orientation = Orientation.Horizontal };
        foreach (UIElement part in new UIElement[] { min, to, max }) both.Children.Add(part);
        add(1, "Range", both, "The part of the parameter the control reaches");
    }
}
