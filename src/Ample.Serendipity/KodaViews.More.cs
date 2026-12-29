using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>What Koda says about levels: the numbers as they are when the question is asked, never a loudness it did not measure.</summary>
public static class KodaLevels
{
    /// <summary>A peak in words: nothing measured is "no signal", never 0 dB.</summary>
    /// <param name="peak">The peak (1 is full scale).</param>
    public static string Say(float peak) => peak <= 0 || !float.IsFinite(peak) || LiveLevels.Db(peak) <= LiveLevels.Floor ? "no signal"
        : peak >= 1 ? "0 dBFS or over (it clips)" : LiveLevels.Text(LiveLevels.Db(peak)) + "FS";
}

/// <content>The two bars of what is heard.</content>
public sealed partial class StereoMeter
{
    /// <summary>Gets what the meter shows, for Koda.</summary>
    internal KodaItem KodaLevel => KodaItems.Part(
        "the main window", "the meter of what you hear", "Peaks, after the listening volume", left == right ? KodaLevels.Say(left) : $"left {KodaLevels.Say(left)}, right {KodaLevels.Say(right)}");
}

/// <content>The live row of an effect.</content>
public sealed partial class LiveMeterStrip
{
    /// <summary>Gets what the meter shows, for Koda.</summary>
    /// <param name="block">The block it is of, or empty.</param>
    internal KodaItem KodaLevel(string block) => KodaItems.Part(
        "the effect panel",
        "the live meter",
        "Peaks of this block while it runs live",
        meter() is not { } now ? "the block does not run live now"
            : $"in {KodaLevels.Say(now.PeakIn)}, out {KodaLevels.Say(now.PeakOut)}"
                + (reduction ? $", reduction {(now.ReductionDb ?? LiveLevels.Reduction(now.PeakIn, now.PeakOut)).ToString("0.0", CultureInfo.InvariantCulture)} dB" : string.Empty),
        block: block);
}

/// <content>The arrangement: a bar of its ruler, or the loop.</content>
public sealed partial class TimelineView : IKodaTarget
{
    /// <summary>Gets or sets what tells Koda about a stretch of bars, or null.</summary>
    public Func<LoopRange, KodaItem?>? KodaBars { get; set; }

    /// <inheritdoc/>
    public KodaPick? KodaAt(Point at)
    {
        if (at.Y >= RulerHeight || at.X < HeaderWidth) return null;
        int bar = Math.Max(1, (int)Math.Floor(BarAt(at.X)) + 1);
        LoopRange range = loop is { } l && bar >= l.Start && bar <= l.End ? l : new LoopRange(bar, bar);
        KodaItem item = range == loop && KodaBars?.Invoke(range) is { } bars ? bars : KodaItems.Arrangement(bar);
        return new KodaPick(item, this, () => new Rect(BarX(range.Start - 1), 0, Math.Max(2, BarX(range.End) - BarX(range.Start - 1)), RulerHeight));
    }
}

/// <content>The history: a revision.</content>
public sealed partial class HistoryGraphView : IKodaTarget
{
    /// <inheritdoc/>
    public KodaPick? KodaAt(Point at)
    {
        for (DependencyObject? o = InputHitTest(at) as DependencyObject; o is not null; o = o is Visual ? VisualTreeHelper.GetParent(o) : LogicalTreeHelper.GetParent(o))
        {
            if (o is not ListBoxItem { DataContext: GraphSlot slot } row) continue;
            string id = slot.Node.NodeId;
            // a row is used again for another revision when the list scrolls: the line goes only to the row that shows this one
            return new KodaPick(KodaHistory.Revision(slot.Node, slot.Branch), row, () => row.DataContext is GraphSlot now && now.Node.NodeId == id ? new Rect(row.RenderSize) : null)
            {
                Choose = () => list.SelectedItem = graph.Slots.FirstOrDefault(s => s.Node.NodeId == id),
            };
        }

        return null;
    }
}

/// <summary>Revisions and branches of the project history as things for Koda.</summary>
internal static class KodaHistory
{
    /// <summary>A revision.</summary>
    /// <param name="node">The revision.</param>
    /// <param name="branch">The branch it is on, or null.</param>
    public static KodaItem Revision(OutlineNode node, string? branch) =>
        KodaItems.Revision(HistoryModel.ShortId(node.NodeId), node.Message, branch ?? string.Empty, node.ReduxRef ?? string.Empty, node.At);

    /// <summary>A branch.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="current">The branch the person is on.</param>
    public static KodaItem Branch(string name, string current) => KodaItems.Branch(name, name == current, name == "studio");
}
