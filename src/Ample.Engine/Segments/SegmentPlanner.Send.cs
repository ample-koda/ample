using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Engine.Segments;

/// <summary>
/// The send block in the planner: up to four sounds in, their plain sum (<c>through</c>) or the sum of each at its level (<c>send</c>), every frame made from the same frame of
/// each input, as Build's <c>SendRenderer</c> adds them: in 16 bits as integers, from ample 3 as floats in the order of the ports. A planner plays one output of a block, so a send
/// whose two outputs are read is made two blocks first (<see cref="SplitSends"/>).
/// </summary>
internal sealed partial class SegmentPlanner
{
    private const string OutputMark = "~";

    /// <summary>
    /// The song with every send whose two outputs are both read made two blocks (<c>feed~through</c> and <c>feed~send</c>, the same inputs and levels) and the blocks that read it
    /// reading the one they want, so the planner keeps one sound per block name. The song is the same for every other block.
    /// </summary>
    /// <param name="doc">The song.</param>
    /// <returns>The song, or the same one when no send has two outputs read.</returns>
    internal static AmpleDocument SplitSends(AmpleDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        HashSet<string> split = [.. doc.Blocks.Where(b => b.Type is "send" or "sequencer" or "tracker" && !b.Skipped && ReadOutputs(doc, b.Name).Count > 1).Select(b => b.Name)];
        if (split.Count == 0) return doc;
        List<BlockNode> blocks = [];
        foreach (BlockNode block in doc.Blocks)
        {
            if (block.Froms.Any(f => split.Contains(f.Block)))
            {
                BlockNode copy = CopyOf(block);
                foreach (FromLine line in block.Froms)
                {
                    copy.Froms.Add(split.Contains(line.Block) ? line with { Block = line.Block + OutputMark + line.Output, RawBlock = line.RawBlock + OutputMark + line.RawOutput } : line);
                }

                blocks.Add(copy);
            }
            else
            {
                blocks.Add(block);
            }

            if (!split.Contains(block.Name)) continue;
            foreach (string output in ReadOutputs(doc, block.Name).Order(StringComparer.Ordinal))
            {
                BlockNode half = CopyOf(block);
                half.Froms.AddRange(block.Froms);
                half.Name = block.Name + OutputMark + output;
                half.RawName = half.Name;
                blocks.Add(half);
            }
        }

        return doc.WithBlocksOf(blocks);
    }

    /// <summary>The name under which the planner knows an output of a block of the song: the block's own when one output of it is read, else the one of its half.</summary>
    /// <param name="doc">The song as it is written.</param>
    /// <param name="block">The block.</param>
    /// <param name="output">The output.</param>
    /// <returns>The name.</returns>
    internal static string OutputName(AmpleDocument doc, BlockNode block, string output) =>
        block.Type is "send" or "sequencer" or "tracker" && ReadOutputs(doc, block.Name).Count > 1 ? block.Name + OutputMark + output : block.Name;

    /// <summary>The outputs of a block that something in the song reads.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="block">The block.</param>
    /// <returns>The outputs, in order.</returns>
    internal static IReadOnlyList<string> OutputsRead(AmpleDocument doc, BlockNode block) => [.. ReadOutputs(doc, block.Name).Order(StringComparer.Ordinal)];

    // the output a block of the split song stands for, or null for a block that has one sound
    private string? LaneOutputOf(BlockNode block)
    {
        if (block.Type is not ("sequencer" or "tracker")) return null;
        int mark = block.Name.IndexOf(OutputMark, StringComparison.Ordinal);
        return mark >= 0 ? block.Name[(mark + OutputMark.Length)..] : ReadOutputs(doc, block.Name).FirstOrDefault();
    }

    private static HashSet<string> ReadOutputs(AmpleDocument doc, string name) =>
        [.. doc.Blocks.Where(b => !b.Skipped).SelectMany(b => b.Froms).Where(f => !f.Disabled && f.Block == name).Select(f => f.Output)];

    // a block with the same header and lists, but the connections (the caller adds them)
    private static BlockNode CopyOf(BlockNode block)
    {
        BlockNode copy = block.CopyHeader();
        copy.Parts.AddRange(block.Parts);
        copy.Flags.AddRange(block.Flags);
        copy.Parameters.AddRange(block.Parameters);
        copy.Directives.AddRange(block.Directives);
        copy.ControlRefs.AddRange(block.ControlRefs);
        return copy;
    }

    // the output of the send that is heard: the one the blocks reading it read (a send nothing reads gives its through)
    private string SendOutput(BlockNode block) => OutputOf(block.Name) ?? "through";

    // the length Build gives a send: BuildEngine.EffectiveBars, the one definition (the longest of its inputs)
    private int SendBars(BlockNode block) => BuiltBars(block);

    // the shape the planner plays: inputs in1 to in4 on the song's time, levels as a plain list, no control and no placement of its own; anything else is built, not live
    private static void RefuseSendShape(BlockNode block)
    {
        if (block.ControlRefs.Count > 0) throw new NotSupportedException($"{block.Name}: the planner takes no control on a send");
        if (block.Parts.Count > 0 || block.Parameters.Any(p => p.Name == "bars"))
        {
            throw new NotSupportedException($"{block.Name}: a placed send (at, for, bars) is built, not live");
        }

        foreach (FromLine f in block.Froms.Where(f => !f.Disabled))
        {
            if (f.Input is not ("in1" or "in2" or "in3" or "in4")) throw new NotSupportedException($"{block.Name}: the input '{f.Input}' is not one of the send's sound inputs (in1 to in4)");
        }

        string levels = Text(block, "levels")?.Trim().Trim('"') ?? string.Empty;
        if (levels.Contains(ControlBinding.Prefix, StringComparison.Ordinal)) throw new NotSupportedException($"{block.Name}: the planner takes no control on the levels of a send");
    }

    // the inputs in the order of their ports (Build adds in1 to in4), each with its send level: Q15 gain, or 0 for -60 dB and lower
    private (FromLine[] Lines, int[] Levels, int[] Ports, ChannelCurves? Moving) SendSetupOf(BlockNode block)
    {
        RefuseSendShape(block);
        string[] words = (block.Parameters.FirstOrDefault(p => p.Name == "levels")?.Value.Trim().Trim('"')
            ?? (spec.Templates.TryGetValue("send", out TemplateSpec? template) ? template.Parameters.GetValueOrDefault("levels") : null) ?? string.Empty)
            .Split([' ', ','], StringSplitOptions.RemoveEmptyEntries);
        FromLine[] lines = [.. block.Froms.Where(f => !f.Disabled).OrderBy(f => f.Input, StringComparer.Ordinal)];
        int[] levels = new int[lines.Length], ports = new int[lines.Length];
        string? Written(string name) => Text(block, name);
        for (int k = 0; k < lines.Length; k++)
        {
            ports[k] = lines[k].Input[2] - '0';
            levels[k] = ChannelCurves.StillSend(Written, words, ports[k]);
        }

        return (lines, levels, ports, ChannelCurves.OfSend(Written, Bar, Rate));
    }

    // frames [a, b) of a send as Build's 16-bit SendRenderer: through adds the inputs, send adds each times its Q15 level (>> 15), both clipped once
    private short[][] Send(PlanContext ctx, BlockNode block, long a, long b)
    {
        (FromLine[] lines, int[] levels, int[] ports, ChannelCurves? moving) = SendSetupOf(block);
        bool through = SendOutput(block) != "send";
        int count = (int)(b - a);
        int[][] sum = [new int[count], new int[count]];
        for (int k = 0; k < lines.Length; k++)
        {
            long at = PlacedShift(block, lines[k]);
            short[][] x = Range(ctx, lines[k].Block, a - at, b - at);
            if (!through && moving?.LevelMoves(ports[k]) == true)
            {
                for (int i = 0; i < count; i++)
                {
                    int level = moving.Gain(ports[k], a + i, 0);
                    sum[0][i] += (int)((long)x[0][i] * level >> 15);
                    sum[1][i] += (int)((long)x[1][i] * level >> 15);
                }

                continue;
            }

            for (int c = 0; c < 2; c++)
            {
                for (int i = 0; i < count; i++) sum[c][i] += through ? x[c][i] : (int)((long)x[c][i] * levels[k] >> 15);
            }
        }

        return [[.. sum[0].Select(v => FixedAudio.Clip(v))], [.. sum[1].Select(v => FixedAudio.Clip(v))]];
    }

    // frames [a, b) of a send as Build's float SendRenderer: floats added in float in the order of the ports, send times the level as one float (Q15 / 32768); nothing is clipped
    private float[][] SendFloat(PlanContext ctx, BlockNode block, long a, long b)
    {
        (FromLine[] lines, int[] levels, int[] ports, ChannelCurves? moving) = SendSetupOf(block);
        bool through = SendOutput(block) != "send";
        int count = (int)(b - a);
        float[][] sum = [new float[count], new float[count]];
        for (int k = 0; k < lines.Length; k++)
        {
            long at = PlacedShift(block, lines[k]);
            float[][] x = FloatRange(ctx, lines[k].Block, a - at, b - at);
            if (!through && moving?.LevelMoves(ports[k]) == true)
            {
                for (int i = 0; i < count; i++)
                {
                    float now = moving.Gain(ports[k], a + i, 0) / 32768f;
                    sum[0][i] += x[0][i] * now;
                    sum[1][i] += x[1][i] * now;
                }

                continue;
            }

            float level = levels[k] / 32768f;
            for (int c = 0; c < 2; c++)
            {
                for (int i = 0; i < count; i++) sum[c][i] += through ? x[c][i] : x[c][i] * level;
            }
        }

        return sum;
    }
}
