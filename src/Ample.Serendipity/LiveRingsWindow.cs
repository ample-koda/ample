using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity;

/// <summary>Debug: the rings of the live tree that plays, with their cost per second of audio, their fill, their underruns and stutters (owner, 2026-12-17).</summary>
public sealed class LiveRingsWindow : Window
{
    private readonly TextBox table = new()
    {
        IsReadOnly = true,
        FontFamily = new FontFamily("Consolas"),
        TextWrapping = TextWrapping.NoWrap,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        Margin = new Thickness(12),
    };

    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(500) };

    /// <summary>Initializes a new instance of the <see cref="LiveRingsWindow"/> class.</summary>
    public LiveRingsWindow()
    {
        Title = "Live rings";
        Width = 720;
        Height = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        table.SetResourceReference(BackgroundProperty, "Back");
        table.SetResourceReference(ForegroundProperty, "Text");
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 12;
        Content = table;
        System.Windows.Automation.AutomationProperties.SetName(table, "Live rings");
        timer.Tick += (_, _) => Refresh();
        Loaded += (_, _) =>
        {
            Refresh();
            timer.Start();
        };
        Closed += (_, _) => timer.Stop();
    }

    /// <summary>Shows the rings now (the timer; a picture of the window in a probe).</summary>
    internal void Refresh()
    {
        IReadOnlyList<FuseBranch> rings = FuseWorkers.ForStudio?.All ?? [];
        table.Text = Describe([.. rings.Select(r => new RingRow(r.Block, r.CostPerSecond, r.FillShare, r.Underruns, r.Resyncs, r.Leaf))], FuseWorkers.Pressed, FuseBranch.SlowOnPurpose)
            + DescribePlugins(PluginLiveCounts.Now);
    }

    /// <summary>The plugin blocks that play live, a line each, or nothing when there are none.</summary>
    /// <param name="rows">The blocks.</param>
    /// <returns>The text.</returns>
    public static string DescribePlugins(IReadOnlyList<PluginLiveCount> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (rows.Count == 0) return string.Empty;
        StringBuilder text = new("\n\n");
        text.Append(CultureInfo.InvariantCulture, $"{"Plugin block",-28} {"Underruns",10} {"Restarts",9} {"Missed frames",14} {"Lost changes",13}\n");
        foreach (PluginLiveCount r in rows) text.Append(CultureInfo.InvariantCulture, $"{r.Block,-28} {r.Underruns,10} {r.Restarts,9} {r.Missed,14} {r.Dropped,13}\n");
        return text.ToString();
    }

    /// <summary>One ring as the window shows it.</summary>
    /// <param name="Block">The block it renders.</param>
    /// <param name="Cost">Its cost per second of audio, in seconds.</param>
    /// <param name="Fill">The share of the ring that is filled.</param>
    /// <param name="Underruns">How often its reader found it empty.</param>
    /// <param name="Stutters">How often it moved to its reader.</param>
    /// <param name="Leaf">Whether no ring is below it.</param>
    public readonly record struct RingRow(string Block, double Cost, double Fill, long Underruns, long Stutters, bool Leaf);

    /// <summary>The text of the window: whether Pulse makes room, then a line per ring, the most costly first.</summary>
    /// <param name="rows">The rings.</param>
    /// <param name="pressed">Whether the background builds make room.</param>
    /// <param name="slowed">The block made slow on purpose and how slow (<see cref="FuseBranch.SlowOnPurpose"/>), or null.</param>
    /// <returns>The text.</returns>
    public static string Describe(IReadOnlyList<RingRow> rows, bool pressed, (string Block, double SecondsPerSecond)? slowed)
    {
        ArgumentNullException.ThrowIfNull(rows);
        string slowLine = slowed is { } s ? string.Create(CultureInfo.InvariantCulture, $"Slowed on purpose: {s.Block} ({s.SecondsPerSecond:0.0} s per s)\n") : string.Empty;
        if (rows.Count == 0) return slowLine + "No live tree";
        StringBuilder text = new(slowLine);
        text.Append(CultureInfo.InvariantCulture, $"Making room: {(pressed ? "yes" : "no")}\n\n");
        text.Append(CultureInfo.InvariantCulture, $"{"Block",-28} {"s per s",8} {"Fill",6} {"Underruns",10} {"Stutters",9} {"Rings below",12}\n");
        foreach (RingRow r in rows.OrderByDescending(r => r.Cost))
        {
            string name = r.Block.Length > 0 ? r.Block : "(mix)";
            text.Append(CultureInfo.InvariantCulture, $"{name,-28} {r.Cost,8:0.00} {r.Fill,6:P0} {r.Underruns,10} {r.Stutters,9} {(r.Leaf ? "no" : "yes"),12}\n");
        }

        return text.ToString();
    }
}
