using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Engine.Segments;

// the plugin blocks (plugin-instrument, plugin-effect) that play live in quick and dynamic: the plugin is asked for the sound and waited for, as the plugins of a tracker are.
// The live form of Jam (StreamingEffects.ExtendedTwin) is never used here: it runs in real time and does not wait
internal sealed partial class SegmentPlanner
{
    /// <summary>Gets the plugin blocks that play live here, by name. Only an approximate range may have them; their owner is the session.</summary>
    internal IReadOnlyDictionary<string, PluginPlay> PluginPlays
    {
        get => shared.PluginPlays;
        init => (shared.PluginPlays, shared.PluginNames) = (value, new HashSet<string>(value.Keys, StringComparer.Ordinal));
    }

    /// <summary>Sets the plugin blocks that would play live, for a planner that only answers questions about the song.</summary>
    internal IReadOnlySet<string> PluginNames
    {
        init => shared.PluginNames = value;
    }

    private PluginPlay? PlayOf(PlanContext ctx, BlockNode block) =>
        ctx.Adaptive is not null && shared.PluginPlays.Count > 0 ? shared.PluginPlays.GetValueOrDefault(block.Name) : null;

    // only an approximate range asks the plugin; whatever else wants the sound or the kind of such a block is refused, and never given a plugin of its own
    private void RefusePlay(BlockNode block)
    {
        if (shared.PluginNames.Contains(block.Name)) throw new NotSupportedException($"{block.Name}: its plugin plays live, which is never exact");
    }

    // the sound input of a block: a plugin that plays live has its key beside it
    private FromLine InputOf(BlockNode block) => shared.PluginNames.Contains(block.Name) ? block.Froms.Single(f => !f.Disabled && f.Input == "in") : Input(block);

    // frames [a, b) of a plugin block in floats; outside its take is silence
    private float[][] PluginRange(PlanContext ctx, BlockNode block, PluginPlay play, long a, long b)
    {
        NoteApproximate(ctx);
        bool effect = !InstrumentLike(block);
        long length = effect ? Length(block.Name) : TakeFrames(block), from = Math.Max(0, a), to = Math.Min(b, length);
        float[][] y = [new float[b - a], new float[b - a]];
        if (from >= to) return y;
        float[][]? made = play.Range(() => RunRequest(block, NotesBytes(block)), length, from, to, (long)QuickTailBars * Bar, Hears, ctx.Check);
        if (made is null)
        {
            if (!effect) return y;   // the plugin stopped: an instrument is silent, an effect lets its sound through
            (float[]? through, _) = Hears(from, to);
            made = [new float[to - from], new float[to - from]];
            for (int f = 0; f < to - from; f++) (made[0][f], made[1][f]) = (through![2 * f], through[(2 * f) + 1]);
        }

        if (!effect && ClipLevelCurve.Read(NotesBytes(block), Bar, Rate) is { } levels)
        {
            bool stereo = !made[0].AsSpan().SequenceEqual(made[1]);
            for (int f = 0; f < to - from; f++) levels.Step(from + f, ref made[0][f], ref made[1][f], stereo);
        }

        for (int c = 0; c < 2; c++) Array.Copy(made[c], 0, y[c], from - a, to - from);
        return y;

        (float[]? Input, float[]? Key) Hears(long first, long last)
        {
            if (!effect) return (null, null);
            // what comes before the block is worked out from the start of the range, with its lead, and only the part that is new is given
            long start = Math.Min(first, a), shift = Shift(block);
            float[][] heard = CutAtEndFloat(block, FloatRange(ctx, InputOf(block).Block, start - shift, last - shift), start);
            float[] sound = new float[2 * (last - first)];
            for (long f = first; f < last; f++) (sound[2 * (f - first)], sound[(2 * (f - first)) + 1]) = (heard[0][f - start], heard[1][f - start]);
            FromLine? key = KeyOf(block);
            return (sound, key is null ? null : KeyFloats(ctx, key, start - shift, last - shift, (int)(last - start), length)![(int)(2 * (first - start))..]);
        }
    }

    // the 16-bit steps of a plugin block, as a render writes them
    private short[][] PluginSteps(PlanContext ctx, BlockNode block, PluginPlay play, long a, long b)
    {
        float[][] made = PluginRange(ctx, block, play, a, b);
        return BlockFloat(block) ? RoundSteps(made) : [.. made.Select(c => c.Select(v => (short)Math.Clamp(Math.Round((double)v * 32767), -32768, 32767)).ToArray())];
    }

    /// <summary>Whether a block of this type is a plugin.</summary>
    /// <param name="type">The type.</param>
    /// <returns>True for plugin-instrument and plugin-effect.</returns>
    internal static bool IsPluginBlock(string type) => type is PluginSchema.BlockType or PluginSchema.EffectType;

    /// <summary>What the renderer of a plugin block is asked, as Build asks it; without notes it is enough to start the plugin.</summary>
    /// <param name="block">The block.</param>
    /// <param name="given">Its notes, or null.</param>
    /// <returns>The request.</returns>
    internal RenderRequest RunRequest(BlockNode block, byte[]? given) => StreamingInstruments.RequestOf(
        block, spec.Templates[block.Type], given, Timing(1, songBars, block) with { ClockStart = BuildEngine.ClockStartOf(doc, block, Rate) },
        InstrumentLike(block) ? BuiltBars(block) : (int)(Length(block.Name) / Bar), BuildEngine.RenderSeed(doc, block), ProjectRoot);
}
