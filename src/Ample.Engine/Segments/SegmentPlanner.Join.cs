using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Engine.Segments;

/// <summary>
/// The join block in the planner: its inputs one after the other (in1, then in2, ...) with a gap between them, as Build's <c>JoinRenderer</c> places them. Frame f of the output is
/// frame f - start of the one input whose part holds it (the starts are the lengths of the parts before plus a gap each), and silence in a gap: a copy, no sum and no state, in 16
/// bits and as floats from ample 3. An input is read at its own frames, so a range of the join reads only the parts it touches.
/// </summary>
internal sealed partial class SegmentPlanner
{
    // the shape the planner plays: sound inputs in1 to in8, each once, no control, no placement of its own, on; anything else is built, not live
    private static void RefuseJoinShape(BlockNode block)
    {
        if (block.ControlRefs.Count > 0) throw new NotSupportedException($"{block.Name}: the planner takes no control on a join");
        if (block.Parts.Count > 0 || block.Parameters.Any(p => p.Name == "bars"))
        {
            throw new NotSupportedException($"{block.Name}: a placed join (at, for, bars) is built, not live");
        }

        HashSet<string> ports = new(StringComparer.Ordinal);
        foreach (FromLine f in block.Froms.Where(f => !f.Disabled))
        {
            if (!(f.Input.Length == 3 && f.Input.StartsWith("in", StringComparison.Ordinal) && f.Input[2] is >= '1' and <= '8'))
            {
                throw new NotSupportedException($"{block.Name}: the input '{f.Input}' is not one of the join's sound inputs (in1 to in8)");
            }

            if (!ports.Add(f.Input)) throw new NotSupportedException($"{block.Name}: the input '{f.Input}' of a join is connected more than once");
        }

        if (ports.Count == 0) throw new NotSupportedException($"{block.Name}: a join with no input is built, not live");
        foreach (string name in new[] { "seconds", "beats" })
        {
            if ((Text(block, name) ?? string.Empty).Contains(ControlBinding.Prefix, StringComparison.Ordinal))
            {
                throw new NotSupportedException($"{block.Name}: the planner takes no control on the {name} of a join");
            }
        }

        string enabled = block.Parameters.FirstOrDefault(p => p.Name == "enabled")?.Value.Trim().Trim('"') ?? string.Empty;
        if (enabled == "off") throw new NotSupportedException($"{block.Name}: a join that is off passes its first input on from its take");
    }

    // the inputs in the order of their ports (Build reads in1 to in8) and the first frame of each part; the last start is the length of the whole join
    private (FromLine[] Lines, long[] Starts) JoinSetupOf(BlockNode block)
    {
        RefuseJoinShape(block);
        FromLine[] lines = [.. block.Froms.Where(f => !f.Disabled).OrderBy(f => f.Input, StringComparer.Ordinal)];
        long gap = JoinTiming.Gap(Text(block), Rate, Bar, doc.Project?.BeatsPerBar ?? 4.0);
        long[] starts = JoinTiming.Starts([.. lines.Select(f => Length(f.Block))], gap);
        if (starts[^1] > (long)JoinTiming.MaxSeconds * Rate) throw new NotSupportedException($"{block.Name}: the joined sound would be longer than ten minutes");
        return (lines, starts);
    }

    // the length Build gives a join: every part and a gap between two of them
    private long JoinLength(BlockNode block) => JoinSetupOf(block).Starts[^1];

    // the frame where an input of a join starts in the join (its read shift: the input frame is the join's frame minus this)
    private long JoinStartOf(BlockNode block, FromLine from)
    {
        (FromLine[] lines, long[] starts) = JoinSetupOf(block);
        int index = Array.FindIndex(lines, f => f.Input == from.Input);
        return index < 0 ? 0 : starts[index];
    }

    // frames [a, b) of a join as Build's 16-bit JoinRenderer: the parts copied to their places, nothing summed
    private short[][] Join(PlanContext ctx, BlockNode block, long a, long b)
    {
        (FromLine[] lines, long[] starts) = JoinSetupOf(block);
        int count = (int)(b - a);
        short[][] y = [new short[count], new short[count]];
        for (int k = 0; k < lines.Length; k++)
        {
            long from = Math.Max(a, starts[k]), to = Math.Min(b, starts[k] + Length(lines[k].Block));
            if (from >= to) continue;
            short[][] x = Range(ctx, lines[k].Block, from - starts[k], to - starts[k]);
            for (int c = 0; c < 2; c++) Array.Copy(x[c], 0, y[c], from - a, to - from);
        }

        if (ChannelMode.Of(block, doc) == "mono")
        {
            // Build's channel mode after the render: both sides become their mean (integer division)
            for (int i = 0; i < count; i++) y[0][i] = y[1][i] = (short)((y[0][i] + y[1][i]) / 2);
        }

        return y;
    }

    // frames [a, b) of a join as Build's float JoinRenderer: the same copy on floats
    private float[][] JoinFloat(PlanContext ctx, BlockNode block, long a, long b)
    {
        (FromLine[] lines, long[] starts) = JoinSetupOf(block);
        int count = (int)(b - a);
        float[][] y = [new float[count], new float[count]];
        for (int k = 0; k < lines.Length; k++)
        {
            long from = Math.Max(a, starts[k]), to = Math.Min(b, starts[k] + Length(lines[k].Block));
            if (from >= to) continue;
            float[][] x = FloatRange(ctx, lines[k].Block, from - starts[k], to - starts[k]);
            for (int c = 0; c < 2; c++) Array.Copy(x[c], 0, y[c], from - a, to - from);
        }

        if (ChannelMode.Of(block, doc) == "mono")
        {
            for (int i = 0; i < count; i++) y[0][i] = y[1][i] = (float)((y[0][i] + (double)y[1][i]) / 2);
        }

        return y;
    }
}
