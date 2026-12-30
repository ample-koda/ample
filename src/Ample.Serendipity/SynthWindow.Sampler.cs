using System.IO;
using System.Windows;
using System.Windows.Controls;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>The part of the editor window that is only for a sampler: the waveform of the file with the markers of the played part and of the loop.</summary>
public sealed partial class SynthWindow
{
    private readonly SamplerWaveView wave = new();
    private readonly TextBlock waveNote = new() { Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly SamplerZoneMap zoneMap = new();
    private readonly ListBox zoneList = new()
    {
        MaxHeight = 112,
        Margin = new Thickness(0, 4, 0, 0),
        Visibility = Visibility.Collapsed,
        BorderThickness = new Thickness(0),
        Background = System.Windows.Media.Brushes.Transparent,
    };
    private readonly TextBlock sfzNote = new() { Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
    private string? selectedZone;
    private bool fillingZones;
    private bool zonedView;
    private CancellationTokenSource? loading;
    private string? loadedFile;

    // one row of the list of zones: the zone's colour on the map, then its line in a fixed-width font
    private static StackPanel ZoneRow(string line, System.Windows.Media.Color color)
    {
        StackPanel row = new() { Orientation = Orientation.Horizontal };
        System.Windows.Media.SolidColorBrush fill = new(color);
        fill.Freeze();
        Border swatch = new() { Width = 10, Height = 10, CornerRadius = new CornerRadius(2), Background = fill, Margin = new Thickness(0, 0, 8, 0) };
        swatch.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(swatch);
        row.Children.Add(new TextBlock { Text = line, FontFamily = new System.Windows.Media.FontFamily("Cascadia Mono, Consolas"), FontSize = 11, VerticalAlignment = VerticalAlignment.Center });
        return row;
    }

    private void AddSamplerHeader(DockPanel root)
    {
        wave.Commit = (path, text) =>
        {
            // a marker of a section that is not written yet writes the section with that option
            string kind = path[..path.IndexOf('.', StringComparison.Ordinal)], option = path[(kind.Length + 1)..];
            if (Node is { } node && node.Sections.All(x => x.Kind != kind)) song.AddSection(block, kind, kind + " { " + option + " " + text + " }");
            else song.SetParameter(block, path, text);
        };
        wave.PartAt = PartOfWave;
        wave.Strike = pitch => Press(pitch, 100);
        wave.LetGo = LetGo;
        wave.ToolTip = "Click a part to hear it";
        waveNote.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        StackPanel head = new() { Margin = new Thickness(12, 4, 12, 8) };
        head.Children.Add(wave);
        head.Children.Add(waveNote);
        zoneMap.Visibility = Visibility.Collapsed;
        sfzNote.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        zoneList.SelectionChanged += (_, _) =>
        {
            if (fillingZones || zoneList.SelectedItem is not ListBoxItem { Tag: string path }) return;
            selectedZone = path;
            RefreshSamplerHeader();
        };
        System.Windows.Automation.AutomationProperties.SetName(zoneList, "Zones");
        head.Children.Add(sfzNote);
        head.Children.Add(zoneMap);
        head.Children.Add(zoneList);
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);
        Closed += (_, _) =>
        {
            loading?.Cancel();
            wave.Release();
        };
    }

    // the part of the file at a place: a slice or the played part, or the file of the zone that is shown, on its own key
    private (int Pitch, double From, double To)? PartOfWave(double ms)
    {
        if (Node is not { } node || wave.FileMs is not { } length) return null;
        if (!zonedView) return SamplerMarkers.PartAt(node, length, ms);
        IReadOnlyList<SamplerZone> zones = SamplerZones.Of(node);
        return (zones.FirstOrDefault(z => z.Path == selectedZone) ?? zones.FirstOrDefault()) is { } zone ? (Math.Clamp(zone.Root, zone.KeyLow, Math.Max(zone.KeyLow, zone.KeyHigh)), 0, length) : null;
    }

    // reads the cheap things on the UI thread (the file name, the markers) and the peaks of a changed file on a worker
    private void RefreshSamplerHeader()
    {
        BlockNode? node = Node;
        string? file = node?.Parameters.LastOrDefault(p => p.Name == "file")?.Value.Trim().Trim('"');
        IReadOnlyList<SamplerZone> zones = node is null ? [] : SamplerZones.Of(node);
        FillZones(zones, node is null ? null : SamplerZones.SfzFile(node));
        // with zones the file of the block is not used: the waveform shows the selected zone, without the markers of the played part
        bool zoned = string.IsNullOrEmpty(file) && zones.Count > 0;
        if (zoned) file = zones.FirstOrDefault(z => z.Path == selectedZone)?.File ?? zones[0].File;
        if (!string.Equals(file, loadedFile, StringComparison.Ordinal)) LoadPeaks(file);
        zonedView = zoned;
        wave.SetBlock(zoned || node is { Sections.Count: 0 } ? null : node);   // the markers of the played part and the loop belong to a sampler with sections
    }

    private void FillZones(IReadOnlyList<SamplerZone> zones, string? sfz)
    {
        sfzNote.Visibility = sfz is null ? Visibility.Collapsed : Visibility.Visible;
        sfzNote.Text = sfz is null ? string.Empty : "sfz: " + sfz + " (its regions are the zones)";
        zoneMap.Visibility = zoneList.Visibility = zones.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        string? shown = zones.Any(z => z.Path == selectedZone) ? selectedZone : zones.FirstOrDefault()?.Path;
        fillingZones = true;
        zoneList.Items.Clear();
        for (int i = 0; i < zones.Count; i++)
        {
            SamplerZone z = zones[i];
            ListBoxItem item = new() { Content = ZoneRow(z.Line, SamplerZoneMap.ColorAt(i)), Tag = z.Path, Padding = new Thickness(4, 2, 4, 2) };
            System.Windows.Automation.AutomationProperties.SetName(item, z.Line);
            zoneList.Items.Add(item);
            if (z.Path == shown) zoneList.SelectedItem = item;
        }

        fillingZones = false;
        zoneMap.SetZones(zones, shown);
    }

    private void LoadPeaks(string? file)
    {
        loading?.Cancel();
        loadedFile = file;
        wave.SetPeaks(null, string.IsNullOrEmpty(file) ? "No file" : "Loading");
        waveNote.Text = string.IsNullOrEmpty(file) ? string.Empty : file;
        if (string.IsNullOrEmpty(file)) return;
        string root = song.ProjectRoot;
        CancellationTokenSource source = new();
        loading = source;
        _ = Task.Run(() =>
        {
            string? full = ProjectFileAccess.Resolve(root, file);
            if (full is null || !File.Exists(full)) return (WavePeaks?)null;
            using FileStream stream = File.OpenRead(full);
            return WavePeaks.Compute(stream, 1200, source.Token);
        }, source.Token).ContinueWith(done =>
        {
            if (source.IsCancellationRequested || done.IsFaulted || done.IsCanceled) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (source.IsCancellationRequested) return;
                wave.SetPeaks(done.Result, done.Result is null ? "No waveform" : string.Empty);
                wave.SetBlock(zonedView || Node is { Sections.Count: 0 } ? null : Node);
            }));
        }, TaskScheduler.Default);
    }
}
