using Ample.Tracker.Foundations;

namespace Ample.Audio.Engine;

/// <summary>A loop inside the played part of a sample (sampler 2.0): the part between two points repeats while the note is held.</summary>
internal static class SampleLoop
{
    /// <summary>The samples a note reads from the part: the part up to the loop, the loop repeated and, with play-on, the rest of the part after the release.</summary>
    /// <param name="part">The played part, at the recorded pitch.</param>
    /// <param name="spec">The loop (mode other than off).</param>
    /// <param name="rate">The sample rate.</param>
    /// <param name="length">How many samples to give.</param>
    /// <param name="gate">The sample the note is let go at, or long.MaxValue.</param>
    /// <returns>The samples.</returns>
    public static short[] Extend(short[] part, SampleLoopSpec spec, int rate, long length, long gate)
    {
        ArgumentNullException.ThrowIfNull(part);
        ArgumentNullException.ThrowIfNull(spec);
        (int start, int end, short[] cycle, int fade, int period) = LapsOf(part, spec, rate);
        short[] result = new short[length];
        int blendLength = 64;
        for (long i = 0; i < length; i++)
        {
            if (spec.Release == "play-on" && gate < start)
            {
                // the note ended before the loop: the sample never entered it and plays on as the file says
                result[i] = i < part.Length ? part[i] : (short)0;
                continue;
            }

            int v = i < start ? part[i] : Cycle(cycle, fade, period, i - start);
            if (spec.Release == "play-on" && i >= gate)
            {
                long d = i - gate;
                long at = end + d;
                int tail = at < part.Length ? part[at] : 0;
                v = d < blendLength ? (int)(((v * (blendLength - d)) + (tail * d)) / blendLength) : tail;
            }

            result[i] = (short)v;
        }

        return result;
    }

    /// <summary>
    /// The samples a note with a loop of its held part reads (<c>sustain-loop</c>): that loop until the note is let go, then on from the place it is at, through
    /// the loop of the sampler when there is one that keeps looping, else to the end of the part.
    /// </summary>
    /// <param name="part">The played part, at the recorded pitch.</param>
    /// <param name="hold">The loop while the key is held.</param>
    /// <param name="loop">The loop of the sampler, or null; one with play-on is left at the release, so it is never entered.</param>
    /// <param name="rate">The sample rate.</param>
    /// <param name="length">How many samples to give.</param>
    /// <param name="gate">The sample the note is let go at.</param>
    /// <returns>The samples.</returns>
    public static short[] Hold(short[] part, SustainLoopSpec hold, SampleLoopSpec? loop, int rate, long length, long gate)
    {
        ArgumentNullException.ThrowIfNull(part);
        ArgumentNullException.ThrowIfNull(hold);
        (int from, int to) = Bounds(part, hold.StartMs, hold.EndMs, rate, "sustain-loop");
        DualLoopCursor cursor = default;
        cursor.Start(new LoopSpec(part.Length, 0, 0, false, from, to, hold.PingPong), 0);
        short[] result = new short[length];
        long i = 0;
        for (; i < length && i < gate; i++)
        {
            result[i] = part[cursor.Position];
            cursor.Advance(1, 0, 1);
        }

        if (i == length) return result;
        cursor.Release();
        long at = cursor.Position;
        if (loop is null || loop.Release == "play-on")
        {
            for (; i < length && at < part.Length; i++) result[i] = part[at++];
            return result;
        }

        (int start, _, short[] cycle, int fade, int period) = LapsOf(part, loop, rate);
        for (; i < length; i++, at++) result[i] = at < start ? part[at] : (short)Cycle(cycle, fade, period, at - start);
        return result;
    }

    // where a loop lies in the part, in samples
    private static (int Start, int End) Bounds(short[] part, double startMs, double endMs, int rate, string section)
    {
        int start = (int)Math.Min(part.Length - 1, (long)Math.Round(startMs * rate / 1000.0));
        int end = endMs > 0 ? (int)Math.Min(part.Length, (long)Math.Round(endMs * rate / 1000.0)) : part.Length;
        return end - start >= 2 ? (start, end)
            : throw new Ample.Core.Abstractions.AmpleException("AMP5351", $"{section}: the loop must be at least 2 samples long (start, end)");
    }

    // one lap of a loop as it is read, the samples of its crossfade and the samples from one lap to the next
    private static (int Start, int End, short[] Cycle, int Fade, int Period) LapsOf(short[] part, SampleLoopSpec spec, int rate)
    {
        (int start, int end) = Bounds(part, spec.StartMs, spec.EndMs, rate, "loop");
        short[] body = part[start..end];
        short[] cycle = spec.Mode switch
        {
            "backward" => [.. body.Reverse()],
            "ping-pong" => [.. body, .. body.Reverse()],
            _ => body,
        };
        int fade = spec.Mode == "ping-pong" ? 0 : (int)Math.Min(cycle.Length / 2, (long)Math.Round(spec.CrossfadeMs * rate / 1000.0));
        return (start, end, cycle, fade, cycle.Length - fade);
    }

    // the k-th sample of the loop after its start: the first lap whole up to the crossfade, then laps from after the faded part
    private static int Cycle(short[] cycle, int fade, int period, long k)
    {
        int size = cycle.Length;
        if (k < size - fade) return cycle[k];
        long r = (k - (size - fade)) % period;
        if (r >= fade) return cycle[r];
        int j = (int)r;
        return (int)(((cycle[size - fade + j] * (long)(fade - j)) + (cycle[j] * (long)j)) / fade);
    }
}

/// <summary>The loop of a sampler 2.0 block.</summary>
/// <param name="Mode">off, forward, ping-pong or backward.</param>
/// <param name="StartMs">Where the loop starts in the played part.</param>
/// <param name="EndMs">Where it ends; 0 is the end of the played part.</param>
/// <param name="CrossfadeMs">How long the end of the loop blends into its start.</param>
/// <param name="Release">loop (keep looping while the release sounds) or play-on (leave the loop and play the rest of the part).</param>
public sealed record SampleLoopSpec(string Mode, double StartMs, double EndMs, double CrossfadeMs, string Release);

/// <summary>The loop of a sampler 2.0 while the key is held (<c>sustain-loop</c>).</summary>
/// <param name="PingPong">Forward then back; else forward.</param>
/// <param name="StartMs">Where the loop starts in the played part.</param>
/// <param name="EndMs">Where it ends; 0 is the end of the played part.</param>
public sealed record SustainLoopSpec(bool PingPong, double StartMs, double EndMs);
