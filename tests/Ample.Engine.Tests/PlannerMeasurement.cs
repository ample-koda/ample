using System.Diagnostics;
using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// Measurement passes that only tests use (checkpoints saved at an interval while a chain is rendered once). They were methods of the production planner;
/// they use its internals through InternalsVisibleTo, so production code carries no measurement-only entry points.
/// </summary>
internal static class PlannerMeasurement
{
    /// <summary>One pass over the instrument's whole take that saves its shared state at every bar line (strategy 1).</summary>
    public static void MakeCheckpoints(this Planner p, string name, Checkpoints store, long? every = null)
    {
        long interval = every ?? p.Bar;
        BlockNode block = p.Block(name);
        ISeekableInstrument live = (ISeekableInstrument)p.Make(block);
        long length = (long)block.Parts.Single().Length * p.Bar;
        List<(long, long[])> list = [];
        int[] buffer = new int[2 * 512];
        for (long at = 0; at < length;)
        {
            if (at % interval == 0) list.Add((at, live.SaveState()));
            int n = (int)Math.Min(512, Math.Min(length - at, interval - (at % interval)));
            live.Render(buffer, n, 2);
            at += n;
        }

        p.InstrumentFrames += length;
        store.ByIdentity[p.Identity(block)] = list;
    }

    /// <summary>
    /// Renders one chain from its first frame to its end once, the pass that makes its take anyway, and, when asked, saves the state of every stateful block at
    /// the intervals of its type on the way (instrument: the shared state; effect: its whole state after that many input frames). The intervals of a type that has
    /// none give no checkpoint. An effect gets its input's frames from the stage before, never by running the chain again.
    /// </summary>
    /// <returns>The chain's take (two channels).</returns>
    public static short[][] RenderChain(this Planner p, string end, Checkpoints store, Func<string, long?> intervalOf, bool capture)
    {
        List<BlockNode> chain = [];
        for (BlockNode at = p.Block(end); ; at = p.Block(Planner.Input(at).Block))
        {
            chain.Add(at);
            if (StreamingInstruments.Types.Contains(at.Type)) break;
        }

        chain.Reverse();
        BlockNode first = chain[0];
        ISeekableInstrument live = (ISeekableInstrument)p.Make(first);
        long length = (long)first.Parts.Single().Length * p.Bar;
        long every = intervalOf(first.Type) ?? long.MaxValue;
        List<(long, long[])> saved = [];
        short[][] x = [new short[length], new short[length]];
        int[] buffer = new int[2 * 512];
        for (long at = 0; at < length;)
        {
            if (capture && every != long.MaxValue && at % every == 0) saved.Add((at, live.SaveState()));
            int n = (int)Math.Min(512, Math.Min(length - at, every - (at % every)));
            buffer.AsSpan().Clear();
            live.Render(buffer, n, 2);
            for (int f = 0; f < n; f++)
            {
                x[0][at + f] = (short)buffer[2 * f];
                x[1][at + f] = (short)buffer[(2 * f) + 1];
            }

            at += n;
        }

        p.InstrumentFrames += length;
        if (capture && every != long.MaxValue) store.ByIdentity[p.Identity(first)] = saved;
        foreach (BlockNode effect in chain.Skip(1))
        {
            if (effect.Type == "reverse")
            {
                x = Planner.Mirror(x);
                continue;
            }

            FromLine? keyFrom = Planner.KeyOf(effect);
            IStreamingEffect twin = StreamingEffects.Create(effect.Type, p.Text(effect), Planner.Rate, 2, timing: p.Timing(1, p.SongBars), keyed: keyFrom is not null)
                ?? throw new InvalidOperationException("no twin for " + effect.Type);
            if (keyFrom is not null) ((IKeyedStreamingEffect)twin).KeyFrames = p.Length(keyFrom.Block);
            IStatefulEffect? stateful = capture ? twin as IStatefulEffect : null;
            long gap = intervalOf(effect.Type) ?? long.MaxValue;
            int latency = twin.LatencyFrames;
            long total = length + latency;
            int[] heard = new int[2 * total];
            for (long f = 0; f < length; f++)
            {
                heard[2 * f] = x[0][f];
                heard[(2 * f) + 1] = x[1][f];
            }

            int[]? keyHeard = p.KeyFrames(keyFrom, 0, total, (int)total, length);   // the key at the same take frames as the sound, as Build reads it
            List<(long, long[])> points = [];
            long t0 = Stopwatch.GetTimestamp();
            for (long at = 0; at < total;)
            {
                if (stateful is not null && gap != long.MaxValue && at < length && at % gap == 0) points.Add((at, stateful.SaveState()));
                int n = (int)Math.Min(512, Math.Min(total - at, gap - (at % gap)));
                if (keyHeard is null) twin.Process(heard.AsSpan(2 * (int)at, 2 * n), n, at);
                else ((IKeyedStreamingEffect)twin).Process(heard.AsSpan(2 * (int)at, 2 * n), keyHeard.AsSpan(2 * (int)at, 2 * n), n, at);
                at += n;
            }

            p.EffectTime += Stopwatch.GetElapsedTime(t0);
            p.EffectFrames += total;
            if (stateful is not null && gap != long.MaxValue) store.ByIdentity[p.ChainIdentity(effect.Name)] = points;
            short[][] y = [new short[length], new short[length]];
            for (long f = 0; f < length; f++)
            {
                y[0][f] = (short)heard[2 * (f + latency)];
                y[1][f] = (short)heard[(2 * (f + latency)) + 1];
            }

            x = y;
        }

        return x;
    }
}
