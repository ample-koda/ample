using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Ample.Engine.Tracker;
using Ample.Tracker;

namespace Ample.Serendipity.Tracker;

/// <summary>The heads of the channels, above the pattern: name, mute, solo, volume, pan and level.</summary>
public sealed partial class TrackerView
{
    private readonly Canvas heads = new() { Height = 66, ClipToBounds = true };
    private readonly Dictionary<int, Head> shownHeads = [];
    private ToggleButton? inSong;
    private Point? headPressed;
    private TrackerDocument? settingsOf;
    private Ample.Audio.Tracker.TrackerSettingsResult? blockSettings;

    /// <summary>Mutes or lets hear a channel. It is for the ear alone, unless "also in the song" is on.</summary>
    /// <param name="channel">The channel, from 1.</param>
    /// <returns>A task that ends when it is done.</returns>
    public async Task MuteAsync(int channel)
    {
        if (inSong?.IsChecked == true)
        {
            if (Allowed()) await WriteMutesAsync(channel);
            return;
        }

        if (!earMuted.Remove(channel)) earMuted.Add(channel);
        TellEar();
    }

    /// <summary>Lets hear a channel alone, or takes that back.</summary>
    /// <param name="channel">The channel, from 1.</param>
    public void Solo(int channel)
    {
        if (!earSolo.Remove(channel)) earSolo.Add(channel);
        TellEar();
    }

    /// <summary>Whether a channel is silent for the ear.</summary>
    /// <param name="channel">The channel.</param>
    /// <returns>True when it is muted, or another one is alone.</returns>
    public bool IsSilent(int channel) => earMuted.Contains(channel) || (earSolo.Count > 0 && !earSolo.Contains(channel));

    private DockPanel Heads()
    {
        DockPanel row = new();
        inSong = Toggle("Also in the song", "Mute in song", "Off: mute and solo are only for your ears. On: M writes the mute into the song.", _ => ReadHeads());
        inSong.FontSize = 10;
        inSong.Margin = new Thickness(6, 0, 4, 0);
        inSong.VerticalAlignment = VerticalAlignment.Top;   // the row is as high as a head; stretched, this was a big block
        DockPanel.SetDock(inSong, Dock.Right);
        row.Children.Add(inSong);
        row.Children.Add(heads);
        heads.SizeChanged += (_, _) => ReadHeads();
        AutomationProperties.SetName(heads, "Channels");
        return row;
    }

    private void ReadHeads()
    {
        if (Controller.Module is not { } module || Grid.Places is not { } places) return;
        TrackerGridModel g = Controller.Grid;
        int last = Math.Min(module.Channels.Length, g.FirstChannel + (int)Math.Ceiling(Math.Max(1, heads.ActualWidth - places.Gutter) / places.ChannelWidth));
        foreach (int gone in shownHeads.Keys.Where(c => c <= g.FirstChannel || c > last).ToList())
        {
            heads.Children.Remove(shownHeads[gone].Card);
            shownHeads.Remove(gone);
        }

        IReadOnlyDictionary<int, Dictionary<string, string>> sections = SectionsOfBlock();
        for (int c = g.FirstChannel + 1; c <= last; c++)
        {
            if (!shownHeads.TryGetValue(c, out Head? head))
            {
                shownHeads[c] = head = MakeHead(c);
                heads.Children.Add(head.Card);
            }

            Canvas.SetLeft(head.Card, places.Gutter + ((c - 1 - g.FirstChannel) * places.ChannelWidth));
            head.Card.Width = Math.Max(20, places.ChannelWidth - 2);
            Fill(head, module, c, sections.GetValueOrDefault(c));
        }
    }

    private void Fill(Head head, TrackerModule module, int channel, Dictionary<string, string>? section)
    {
        TrackerChannel c = module.Channels[channel - 1];
        string name = c.Name.Length > 0 ? c.Name : "Channel";
        head.Name.Content = $"{channel} {name}";
        AutomationProperties.SetName(head.Name, $"Channel {channel} {c.Name}".TrimEnd());
        head.Mute.IsChecked = inSong?.IsChecked == true ? MutedInSong(module, channel) : earMuted.Contains(channel);
        head.Solo.IsChecked = earSolo.Contains(channel);
        if (Host.Block is null)
        {
            head.Volume.Show(c.Volume);
            head.Pan.Show(c.Pan);
        }
        else
        {
            head.Volume.FollowsCurve = IsCurve(section, "gain");
            head.Pan.FollowsCurve = IsCurve(section, "pan");
            head.Volume.Show(NumberOf(section, "gain"));
            head.Pan.Show(NumberOf(section, "pan"));
        }

        head.Volume.IsEnabled = head.Pan.IsEnabled = Host.Block is null ? Controller.Editable : Host.SetBlock is not null;
        string plugin = c.Plugin > 0 ? "plugin " + c.Plugin.ToString(CultureInfo.InvariantCulture) : string.Empty;
        head.Plugin.Text = MutedInSong(module, channel) ? (plugin.Length > 0 ? plugin + ", " : string.Empty) + "muted in the song" : plugin;
        head.Tint.Fill = c.Color is { } rgb ? StaticFrozen.Of(new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb))) : Brushes.Transparent;
        head.Card.SetResourceReference(Border.BorderBrushProperty, channel == Controller.Grid.Channel ? "Accent" : "Line");
    }

    private Head MakeHead(int channel)
    {
        Button name = new()
        {
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(3, 0, 3, 0),
            ToolTip = "A click opens the menu of the channel; drag it to move the channel"
        };
        name.Click += (_, _) => OpenChannelMenu(channel, name);
        name.PreviewMouseLeftButtonDown += (_, e) => headPressed = e.GetPosition(heads);
        name.PreviewMouseMove += (_, e) =>
        {
            if (headPressed is not { } from || e.LeftButton != MouseButtonState.Pressed || Math.Abs(e.GetPosition(heads).X - from.X) < 12 || !Controller.Editable) return;
            headPressed = null;
            DragDrop.DoDragDrop(name, new DataObject("ample-tracker-channel", channel), DragDropEffects.Move);
            e.Handled = true;
        };
        ToggleButton mute = Toggle("M", $"Mute channel {channel}", "Mute (Alt+M)", on => _ = MuteAsync(channel));
        ToggleButton solo = Toggle("S", $"Solo channel {channel}", "Hear this channel alone (Alt+S)", _ => Solo(channel));
        mute.Padding = solo.Padding = new Thickness(4, 0, 4, 0);
        mute.Margin = solo.Margin = new Thickness(1, 0, 0, 0);
        bool block = Host.Block is not null;
        TrackerDial volume = block
            ? new TrackerDial($"Channel {channel} gain", -60, 12, v => WriteSection(channel, "gain", $"{v} dB"), unit: "dB")
            : new TrackerDial($"Channel {channel} volume", 0, 64, v => Controller.Run(new TrackerEditCommand.ChannelSet(channel, Volume: v)));
        TrackerDial pan = block
            ? new TrackerDial($"Channel {channel} pan", -100, 100, v => WriteSection(channel, "pan", v.ToString(CultureInfo.InvariantCulture)))
            : new TrackerDial($"Channel {channel} pan", 0, 256, v => Controller.Run(new TrackerEditCommand.ChannelSet(channel, Pan: v)));
        volume.Learn(Host.LearnOf(block ? $"channel{channel}.gain" : $"channel {channel} volume"), Host.Refused);
        pan.Learn(Host.LearnOf(block ? $"channel{channel}.pan" : $"channel {channel} pan"), Host.Refused);
        KnobLearn.Attach(mute, Host.LearnOf($"channel {channel} mute"), Switch(mute, () => _ = MuteAsync(channel), WhyNoMute));
        KnobLearn.Attach(solo, Host.LearnOf($"channel {channel} solo"), Switch(solo, () => Solo(channel), null));
        Rectangle tint = new() { Height = 3 };
        Rectangle level = new() { Height = 3, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
        level.SetResourceReference(Shape.FillProperty, "Accent");
        TextBlock plugin = new() { FontSize = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0), TextWrapping = TextWrapping.Wrap };
        plugin.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        DockPanel top = new();
        DockPanel.SetDock(solo, Dock.Right);
        DockPanel.SetDock(mute, Dock.Right);
        top.Children.Add(solo);
        top.Children.Add(mute);
        top.Children.Add(name);
        DockPanel dials = new() { LastChildFill = true };
        dials.Children.Add(volume);
        dials.Children.Add(pan);
        dials.Children.Add(plugin);
        StackPanel all = new();
        all.Children.Add(tint);
        all.Children.Add(top);
        all.Children.Add(dials);
        all.Children.Add(level);
        Border card = new() { BorderThickness = new Thickness(1), Child = all, AllowDrop = true, Height = 66 };
        if (StudioMaterials.On) card.SetResourceReference(Border.BackgroundProperty, "HeadBack");
        card.Drop += (_, e) =>
        {
            if (e.Data.GetData("ample-tracker-channel") is not int from || from == channel || !Allowed()) return;
            e.Handled = true;
            // fire-and-forget-ok: the controller says in the status line what went wrong
            _ = Controller.Run(new TrackerEditCommand.ChannelMove(from, channel));
        };
        return new Head(card, name, mute, solo, volume, pan, plugin, tint, level);
    }

    private static LearnValue Switch(ToggleButton button, Action change, Func<string?>? refused) => new(
        () => button.IsChecked == true ? 1 : 0,
        on =>
        {
            if (button.IsChecked != (on >= 0.5)) change();
        },
        () => { })
    {
        IsSwitch = true,
        Refused = refused,
        Text = () => button.IsChecked == true ? "on" : "off",
    };

    // the ear can always be muted; the song only when it can be written
    private string? WhyNoMute() => inSong?.IsChecked != true ? null
        : Host.Refused?.Invoke() ?? (Controller.Editable ? null : "This is the original file. Make it editable first.");

    private void ShowLevels(IReadOnlyList<float> levels)
    {
        foreach ((int channel, Head head) in shownHeads)
        {
            double level = channel <= levels.Count ? Math.Clamp(levels[channel - 1], 0, 1) : 0;
            head.Level.Width = Math.Round(level * Math.Max(0, head.Card.ActualWidth - 4));
        }
    }

    private void TellEar()
    {
        int count = Controller.Module?.Channels.Length ?? 0;
        if (sound is { } voice) for (int c = 1; c <= count; c++) voice.SetMute(c, IsSilent(c));
        ReadHeads();
    }

    // which channels the song mutes: a file says it per channel, a block has a list that also takes names and instruments
    private bool MutedInSong(TrackerModule module, int channel) =>
        Host.Block is null ? module.Channels[channel - 1].Muted : HasBit(BlockSettings()?.Options.MutedChannels ?? [], channel - 1);

    private static bool HasBit(ulong[] words, int bit) => bit / 64 < words.Length && ((words[bit / 64] >> (bit % 64)) & 1) == 1;

    private async Task WriteMutesAsync(int channel)
    {
        if (Controller.Module is not { } module || channel > module.Channels.Length) return;
        if (Host.Block is null)
        {
            await Controller.Run(new TrackerEditCommand.ChannelSet(channel, Muted: !module.Channels[channel - 1].Muted));
            return;
        }

        if (Host.SetBlock is not { } set || Controller.Document is not { } document) return;
        // names and instruments in the list stay as they were written: only this channel comes in or goes out
        string written = ValueOf(Host.Node(document.Host), "mute");
        List<string> parts = [.. Pieces(written, '+')];
        if (MutedInSong(module, channel))
        {
            List<string> without = [.. parts.SelectMany(p => Without(p, channel, module))];
            set([("mute", string.Join('+', without))], $"Channel {channel} is heard again");
        }
        else
        {
            parts.Add(TrackerCells.Number(channel));
            set([("mute", string.Join('+', parts))], $"Muted channel {channel}");
        }
    }

    // the parts of a list; a sign between quotes belongs to a name
    private static List<string> Pieces(string text, char sign)
    {
        List<string> parts = [];
        bool quoted = false;
        int from = 0;
        for (int i = 0; i <= text.Length; i++)
        {
            // quotes-ok: a list of a tracker block has no escape: a name with a quote in it is never written
            if (i < text.Length && text[i] == '"') quoted = !quoted;
            if (i < text.Length && (quoted || text[i] != sign)) continue;
            string part = text[from..i].Trim();
            if (part.Length > 0) parts.Add(part);
            from = i + 1;
        }

        return parts;
    }

    /// <summary>Gets how the block plays its module now; null for a file, or when the block has a problem.</summary>
    internal Ample.Audio.Tracker.TrackerSettingsResult? SettingsOfBlock => Host.Block is null ? null : BlockSettings();

    // how the block plays its module now, read once per text
    private Ample.Audio.Tracker.TrackerSettingsResult? BlockSettings()
    {
        if (Controller.Document is not { Load.Loaded: { } loaded } document) return null;
        if (ReferenceEquals(settingsOf, document)) return blockSettings;
        settingsOf = document;
        blockSettings = null;
        if (Host.Node(document.Host) is not { } node) return null;
        try
        {
            blockSettings = Ample.Audio.Tracker.TrackerSettings.Read(node, loaded, Ample.Audio.Tracker.TrackerPreflight.ClockOf(node), 0, TrackerLimits.Default, CancellationToken.None);
        }
        catch (Ample.Core.Abstractions.AmpleException)
        {
            // the block has another problem, which the song says
        }

        return blockSettings;
    }

    // a part of a list of channels without one of them: a number goes, a range falls in two, a name of the channel goes
    private static IEnumerable<string> Without(string part, int channel, TrackerModule module)
    {
        int dots = part.IndexOf("..", StringComparison.Ordinal);
        if (dots > 0 && int.TryParse(part[..dots], NumberStyles.None, CultureInfo.InvariantCulture, out int from)
            && int.TryParse(part[(dots + 2)..], NumberStyles.None, CultureInfo.InvariantCulture, out int to))
        {
            if (channel < from || channel > to) return [part];
            List<string> left = [];
            if (channel > from) left.Add(from == channel - 1 ? TrackerCells.Number(from) : $"{from}..{channel - 1}");
            if (channel < to) left.Add(to == channel + 1 ? TrackerCells.Number(to) : $"{channel + 1}..{to}");
            return left;
        }

        if (part == "all") return Enumerable.Range(1, module.Channels.Length).Where(c => c != channel).Select(TrackerCells.Number);
        bool same = part == TrackerCells.Number(channel) || (module.Channels[channel - 1].Name.Length > 0 && part.Trim('"') == module.Channels[channel - 1].Name);
        return same ? [] : [part];
    }

    private Task<bool> WriteSection(int channel, string option, string value)
    {
        if (Host.SetBlock is not { } set) return Task.FromResult(false);
        string before = Host.Text();
        set([($"channel{channel}.{option}", value)], $"Channel {channel}: {option} {value}");
        return Task.FromResult(before != Host.Text());
    }

    // the channel sections of the block, with their values as they are written
    private IReadOnlyDictionary<int, Dictionary<string, string>> SectionsOfBlock()
    {
        Dictionary<int, Dictionary<string, string>> found = [];
        if (Host.Block is null || Controller.Document is not { } document || Host.Node(document.Host) is not { } node) return found;
        foreach (Ample.Language.SectionNode s in node.Sections)
        {
            if (s.Kind != "channel" || !int.TryParse(s.Label, NumberStyles.None, CultureInfo.InvariantCulture, out int channel)) continue;
            found[channel] = s.Parameters.GroupBy(p => p.Name).ToDictionary(p => p.Key, p => p.Last().Value, StringComparer.Ordinal);
        }

        return found;
    }

    private static bool IsCurve(Dictionary<string, string>? section, string option) =>
        Ample.Language.Comments.WithoutTrailing(section?.GetValueOrDefault(option) ?? string.Empty).Contains('(', StringComparison.Ordinal);

    private static int NumberOf(Dictionary<string, string>? section, string option)
    {
        string text = Ample.Language.Comments.WithoutTrailing(section?.GetValueOrDefault(option) ?? "0").Trim();
        int end = 0;
        while (end < text.Length && (char.IsAsciiDigit(text[end]) || text[end] is '-' or '+' or '.')) end++;
        return double.TryParse(text[..end], NumberStyles.Float, CultureInfo.InvariantCulture, out double n) ? (int)Math.Round(Math.Clamp(n, -9999, 9999)) : 0;
    }

    private static string ValueOf(Ample.Language.BlockNode? node, string name) =>
        Ample.Language.Comments.WithoutTrailing(node?.Parameters.LastOrDefault(p => p.Name == name)?.Value ?? string.Empty).Trim();

    private void OpenChannelMenu(int channel, UIElement at)
    {
        if (Controller.Module is not { } module) return;
        Controller.Do((g, m) => new TrackerGridStep(g.Click(m, new TrackerGridPlace(g.Row, channel, TrackerColumn.Note))));
        ContextMenu menu = new() { PlacementTarget = at, Placement = PlacementMode.Bottom };
        Dictionary<string, string> now = new(TrackerPanelValues.Of(module, "channel", channel), StringComparer.Ordinal) { ["to"] = TrackerCells.Number(channel) };
        AddCommands(menu.Items, "Channel", now, null, channel);
        if (Host.SetBlock is { } set && Host.Block is not null)
        {
            menu.Items.Add(new Separator());
            string word = NameOf(module, channel);
            menu.Items.Add(Item("Give this channel a lane", () => AddTo(set, "lanes", "lane", 8, word, $"Gave channel {channel} a lane"),
                "The channel leaves the mix of the block and comes out of a lane of its own, for its own effects"));
            menu.Items.Add(Item("Send its notes to another block", () => AddTo(set, "note-lanes", "notes", 4, word, $"Channel {channel} gives its notes"),
                "A synth or a sampler can take the notes of this channel"));
            menu.Items.Add(Item("Use the volume of this channel elsewhere", () => AddTo(set, "controls", "control", 4, "volume:" + TrackerCells.Number(channel),
                $"Channel {channel} gives its volume"),
                "Another block can follow the volume of this channel"));
        }

        ThingMenu.Open(menu, "plain");
    }

    /// <summary>The next free output of a list of the block gets a channel or an instrument.</summary>
    /// <param name="set">Writes the block.</param>
    /// <param name="list">The parameter: lanes, note-lanes or controls.</param>
    /// <param name="word">The name of its outputs without the number.</param>
    /// <param name="most">How many there are.</param>
    /// <param name="what">What comes out of it.</param>
    /// <param name="done">What the step of Undo is called.</param>
    /// <returns>The output, or null when there is none left.</returns>
    internal string? AddTo(Action<IReadOnlyList<(string Name, string Value)>, string> set, string list, string word, int most, string what, string done)
    {
        if (Controller.Document is not { } document) return null;
        string written = ValueOf(Host.Node(document.Host), list);
        HashSet<string> used = [.. Pieces(written, ' ').Select(p => p.Split('=')[0])];
        for (int i = 1; i <= most; i++)
        {
            if (used.Contains(word + i)) continue;
            set([(list, $"{written} {word}{i}={what}".Trim())], $"{done}: {word}{i}");
            return word + i;
        }

        Say($"All {most} are in use. A second tracker block with the same file has {most} more.");
        return null;
    }

    private static string NameOf(TrackerModule module, int channel)
    {
        string name = module.Channels[channel - 1].Name;
        bool plain = name.Length > 0 && !name.Contains('"', StringComparison.Ordinal) && !name.Any(char.IsControl) && module.Channels.Count(c => c.Name == name) == 1;
        return plain ? $"\"{name}\"" : TrackerCells.Number(channel);
    }

    private sealed record Head(
        Border Card, Button Name, ToggleButton Mute, ToggleButton Solo, TrackerDial Volume, TrackerDial Pan, TextBlock Plugin, Rectangle Tint, Rectangle Level);
}
