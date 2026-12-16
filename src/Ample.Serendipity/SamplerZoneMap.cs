using System.Windows;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>The key map of the zones of a sampler: keys across, velocity up, one rectangle per zone (overlaps are layers). Drawing only; nothing is edited here.</summary>
public sealed class SamplerZoneMap : FrameworkElement
{
    private static readonly Color[] Colors =
    [
        Color.FromRgb(0x4C, 0xC9, 0xF0), Color.FromRgb(0xF7, 0x2B, 0x84), Color.FromRgb(0x80, 0xED, 0x99),
        Color.FromRgb(0xFF, 0xB7, 0x03), Color.FromRgb(0xB5, 0x83, 0xFF),
    ];
    /// <summary>The colour of a zone on the map, by its place in the list (the list of zones shows the same colour).</summary>
    /// <param name="index">The place of the zone.</param>
    /// <returns>The colour.</returns>
    public static Color ColorAt(int index) => Colors[index % Colors.Length];

    private IReadOnlyList<SamplerZone> zones = [];
    private string? selected;

    /// <summary>Initializes a new instance of the <see cref="SamplerZoneMap"/> class.</summary>
    public SamplerZoneMap()
    {
        Height = 70;
        System.Windows.Automation.AutomationProperties.SetName(this, "Key map of the zones");
    }

    /// <summary>Sets the zones and the one that is shown in the waveform.</summary>
    /// <param name="newZones">The zones.</param>
    /// <param name="selectedPath">The path of the selected zone, or null.</param>
    public void SetZones(IReadOnlyList<SamplerZone> newZones, string? selectedPath)
    {
        zones = newZones;
        selected = selectedPath;
        InvalidateVisual();
    }

    /// <inheritdoc />
    protected override void OnRender(DrawingContext dc)
    {
        ScreenPaint.Screen(dc, RenderSize, 0, 4);   // popped at the end
        for (int key = 12; key < 128; key += 12) dc.DrawLine(ScreenPaint.Major, new Point(key * ActualWidth / 128, 0), new Point(key * ActualWidth / 128, ActualHeight));
        for (int i = 0; i < zones.Count; i++)
        {
            (double x, double y, double w, double h) = SamplerZones.Rect(zones[i], ActualWidth, ActualHeight);
            Color c = Colors[i % Colors.Length];
            bool on = zones[i].Path == selected;
            Brush fill = new SolidColorBrush(Color.FromArgb(on ? (byte)0x90 : (byte)0x50, c.R, c.G, c.B));
            dc.DrawRoundedRectangle(fill, new Pen(new SolidColorBrush(c), on ? 2 : 1), new Rect(x, y, Math.Max(1, w), Math.Max(1, h)), 2, 2);
        }

        dc.Pop();
    }
}
