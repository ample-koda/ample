using System.Globalization;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>One automation lane under the piano roll: an automatable parameter of a block after the clip (or the clip's own pitch bend).</summary>
/// <param name="Block">The block.</param>
/// <param name="Parameter">The parameter.</param>
/// <param name="Min">The lowest value of the lane.</param>
/// <param name="Max">The highest value of the lane.</param>
/// <param name="Value">The value as written (empty when not set).</param>
/// <param name="Points">The points (bar, value) of an automation, or null when the value is one number or an expression that is not a list of points.</param>
/// <param name="Flat">The one value the lane shows when there are no points.</param>
/// <param name="Bend">Whether it is the clip's own pitch bend.</param>
/// <param name="Path">The curve as it is drawn (the points, and the points a segment shape is written out as), or null without points.</param>
public sealed record AutomationLane(
    string Block, string Parameter, double Min, double Max, string Value, IReadOnlyList<(int Bar, int Value)>? Points, double Flat, bool Bend,
    IReadOnlyList<(double Bar, double Value)>? Path = null);

/// <summary>
/// What the lanes under the AMPLE Jam roll show (web/lib/jam-lane-model.mjs): the parts of the clip in the arrangement, the block whose sound plays the notes, and the automation of the
/// blocks after the clip. Pure, so it is tested without a window.
/// </summary>
public static class JamLanes
{
    /// <summary>The parts of a block in the arrangement; a block without parts shows one part from bar 1 for its bars.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The parts.</returns>
    public static IReadOnlyList<Part> PartsOf(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (block.Parts.Count > 0) return [.. block.Parts];
        int bars = block.Parameters.LastOrDefault(p => p.Name == "bars")?.Number is { } n && n >= 1 ? (int)n : 1;
        return [new Part(1, bars, string.Empty)];
    }

    /// <summary>The blocks after a block, nearest first (the ones its output reaches, link by link).</summary>
    /// <param name="doc">The song.</param>
    /// <param name="block">The block.</param>
    /// <returns>The blocks after it.</returns>
    public static IReadOnlyList<BlockNode> BlocksAfter(AmpleDocument doc, string block)
    {
        ArgumentNullException.ThrowIfNull(doc);
        HashSet<string> seen = new(StringComparer.Ordinal) { block };
        List<BlockNode> order = [];
        Queue<string> queue = new([block]);
        while (queue.Count > 0)
        {
            string from = queue.Dequeue();
            foreach (BlockNode next in doc.Blocks.Where(b => !seen.Contains(b.Name) && b.Froms.Any(f => f.Block == from && !f.Disabled)))
            {
                seen.Add(next.Name);
                order.Add(next);
                queue.Enqueue(next.Name);
            }
        }

        return order;
    }

    /// <summary>The nearest block after the clip that has a sound of the last build, or null.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="block">The clip.</param>
    /// <param name="hasSound">Whether a block has a waveform.</param>
    /// <returns>The block, or null.</returns>
    public static string? SoundBlock(AmpleDocument doc, string block, Func<string, bool> hasSound)
    {
        ArgumentNullException.ThrowIfNull(hasSound);
        return BlocksAfter(doc, block).Select(b => b.Name).FirstOrDefault(hasSound);
    }

    /// <summary>The automation lanes: the clip's own pitch bend (a midi-clip), then every automatable parameter of the blocks after it.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="spec">The spec (the templates say which parameters can be automated and their ranges).</param>
    /// <param name="block">The clip.</param>
    /// <returns>The lanes.</returns>
    public static IReadOnlyList<AutomationLane> Lanes(AmpleDocument doc, SpecData spec, string block)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(spec);
        List<AutomationLane> lanes = [];
        if (doc.Blocks.FirstOrDefault(b => b.Name == block) is { Type: "midi-clip" } clip && spec.Templates.TryGetValue("midi-clip", out TemplateSpec? clipType)
            && clipType.ParameterSpecs.TryGetValue("bend", out TemplateParameterSpec? bend))
        {
            lanes.Add(Lane(CurveCalls.Seen(clip, doc), bend, true));
        }

        foreach (BlockNode after in BlocksAfter(doc, block))
        {
            if (!spec.Templates.TryGetValue(after.Type, out TemplateSpec? type)) continue;
            foreach (TemplateParameterSpec p in type.ParameterSpecs.Values.Where(p => p.Automatable && !SectionRows.IsDead(after, p.Name))) lanes.Add(Lane(CurveCalls.Seen(after, doc), p, false));
        }

        return lanes;
    }

    /// <summary>Where a value sits in a lane, from 0 (bottom) to 1 (top).</summary>
    /// <param name="lane">The lane.</param>
    /// <param name="value">The value.</param>
    /// <returns>The height as a part of the lane.</returns>
    public static double Height(AutomationLane lane, double value)
    {
        ArgumentNullException.ThrowIfNull(lane);
        return lane.Max > lane.Min ? Math.Clamp((value - lane.Min) / (lane.Max - lane.Min), 0, 1) : 0.5;
    }

    private static AutomationLane Lane(BlockNode block, TemplateParameterSpec p, bool bend)
    {
        string value = block.Parameters.LastOrDefault(x => x.Name == p.Name)?.Value.Trim() ?? string.Empty;
        IReadOnlyList<(int Bar, int Value)>? points = null;
        if (value.StartsWith("auto(", StringComparison.Ordinal))
        {
            try { points = Ample.Audio.Engine.Automation.Parse(value); }
            catch (Ample.Core.Abstractions.AmpleException) { points = null; }   // a malformed curve: the error list says why; the lane shows a flat line
        }

        double flat = double.TryParse(value.TrimEnd('d', 'B', '%', ' ', 'H', 'z', 's', 'm'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v
            : double.TryParse(p.Default.TrimEnd('d', 'B', '%', ' ', 'H', 'z', 's', 'm'), NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : 0;
        double min = p.Min ?? (bend ? -100 : Math.Min(0, Math.Min(flat, points?.Min(x => x.Value) ?? 0)));
        double max = p.Max ?? (bend ? 100 : Math.Max(1, Math.Max(flat, points?.Max(x => x.Value) ?? 1)));
        // the bend of a clip has decimals (a recorded wheel): its curve is drawn also when the reader of whole bars and values does not take it
        IReadOnlyList<AutoPoint>? shaped = points is null && !bend ? null : AutomationModel.Parse(value, bend ? 2 : 0);
        IReadOnlyList<(double Bar, double Value)>? path = shaped is not null ? AutomationModel.DrawnPath(shaped)
            : points is null ? null : [.. points.Select(x => ((double)x.Bar, (double)x.Value))];
        return new AutomationLane(block.Name, p.Name, min, max, value, points, flat, bend, path);
    }
}
