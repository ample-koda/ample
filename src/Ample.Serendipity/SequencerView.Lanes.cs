using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The lanes strip of the sequencer workspace (plan I1): which channels each lane of the sequencer block that reads this file carries. A lane is an extra output of the block;
/// a chip puts a channel in or out of it. The strip reads the <c>lanes</c> parameter of the block of the song and asks the window to write it (the song is changed there, as one
/// Undo step when it is open); the file of the sequence is not touched.
/// </summary>
public sealed partial class SequencerView
{
    private readonly Expander lanesStrip = new() { Header = "Lanes", Margin = new Thickness(6, 0, 6, 2), IsExpanded = false };
    private readonly StackPanel laneRows = new();
    private string lanesValue = string.Empty;
    private bool lanesLooked;

    /// <summary>Raised when a chip is clicked: the song, the sequencer block and the new value of its <c>lanes</c> parameter (empty text means the parameter goes away).</summary>
    public event Action<string, string, string>? LanesEdited;

    /// <summary>Gets the lane rows as text (a lane, then its channels) for a test.</summary>
    internal IReadOnlyList<string> LaneRows =>
        [.. laneRows.Children.OfType<WrapPanel>().Select(row => string.Join(" ", row.Children.OfType<ToggleButton>().Where(b => b.IsChecked == true).Select(b => (string)b.Content)))];

    /// <summary>Opens the lanes strip (for a picture).</summary>
    internal void ShowLanesForPicture() => lanesStrip.IsExpanded = true;

    private void BuildLanesStrip()
    {
        lanesStrip.Content = laneRows;
        System.Windows.Automation.AutomationProperties.SetName(lanesStrip, "Lanes of the sequencer block");
        lanesStrip.ToolTip = "Every channel is in the mix. A lane is an extra output of the block that carries the channels you pick; connect it to any block.";
        lanesStrip.SetResourceReference(ForegroundProperty, "Text");
    }

    /// <summary>Gives the strip the block that reads the file (a test, or the loop player when it found it) and shows the lanes.</summary>
    /// <param name="found">The block.</param>
    internal void UseBlock(SequencerUser found)
    {
        user = found;
        lanesValue = LanesOf(found);
        lanesLooked = true;
        ShowLanes();
    }

    private string LanesOf(SequencerUser found)
    {
        try
        {
            Ample.Language.BlockNode? block = session.Parse(found.SongText).Blocks.FirstOrDefault(b => b.Name == found.Block);
            return block?.Parameters.FirstOrDefault(p => p.Name == "lanes")?.Value.Trim().Trim('"') ?? string.Empty;
        }
        catch (AmpleException)
        {
            return string.Empty;
        }
    }

    // after Show: the block that reads the file is looked for once (the songs are read off the UI thread), then the lanes are drawn
    private void LookForLanes()
    {
        if (lanesLooked || Sequence is null) return;
        lanesLooked = true;
        if (keptBy is { } own)
        {
            if (own() is { } block) UseBlock(block);
            return;
        }

        string root = session.ProjectRoot, file = path;
        Func<string, Ample.Language.AmpleDocument> parse = session.Parse;
        _ = Task.Run(() => SequencerSongs.Find(SequencerSongs.OnDisk(root), parse, root, file, new Ample.Audio.IO.PhysicalFileSystem())).ContinueWith(
            t => Dispatcher.BeginInvoke(() =>
            {
                if (t.IsCompletedSuccessfully && t.Result is { } found) UseBlock(found);
                else lanesStrip.Header = "Lanes (no song of the project has a sequencer block that reads this file)";
            }), TaskScheduler.Default);
    }

    private void ShowLanes()
    {
        laneRows.Children.Clear();
        if (Sequence is not { } seq || user is null) return;
        lanesStrip.Header = "Lanes of " + user.Block;
        string[] channels = [.. seq.Channels.Select(c => c.Name)];
        Dictionary<int, List<string>> lanes = SequenceLanes.Parse(lanesValue, channels);
        for (int n = 1; n <= SequenceLanes.Count; n++)
        {
            int lane = n;
            List<string> names = lanes.GetValueOrDefault(lane) ?? [];
            WrapPanel row = new() { Margin = new Thickness(0, 1, 0, 1) };
            TextBlock label = new() { Text = "lane " + lane, Width = 52, VerticalAlignment = VerticalAlignment.Center };
            label.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            row.Children.Add(label);
            foreach (string channel in channels)
            {
                string name = channel;
                ToggleButton chip = new() { Content = name, IsChecked = names.Contains(name), Margin = new Thickness(0, 0, 4, 0), Padding = new Thickness(8, 1, 8, 1) };
                System.Windows.Automation.AutomationProperties.SetName(chip, $"Lane {lane} {name}");
                chip.ToolTip = names.Contains(name) ? $"Take {name} out of lane {lane}" : $"Put {name} in lane {lane}";
                chip.Click += (_, _) => ToggleLane(lane, name, channels);
                row.Children.Add(chip);
            }

            laneRows.Children.Add(row);
        }
    }

    private void ToggleLane(int lane, string name, string[] channels)
    {
        if (user is null) return;
        if (SequenceLanes.Toggle(lanesValue, channels, lane, name) is not { Ok: true, Text: { } value }) return;
        lanesValue = value;
        LanesEdited?.Invoke(user.SongPath, user.Block, value);
        ShowLanes();
    }
}
