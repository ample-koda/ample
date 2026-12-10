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
        int start = (int)Math.Min(part.Length - 1, (long)Math.Round(spec.StartMs * rate / 1000.0));
        int end = spec.EndMs > 0 ? (int)Math.Min(part.Length, (long)Math.Round(spec.EndMs * rate / 1000.0)) : part.Length;
        if (end - start < 2) throw new Ample.Core.Abstractions.AmpleException("AMP5351", "loop: the loop must be at least 2 samples long (start, end)");
        short[] body = part[start..end];
        short[] cycle = spec.Mode switch
        {
            "backward" => [.. body.Reverse()],
            "ping-pong" => [.. body, .. body.Reverse()],
            _ => body,
        };
        int size = cycle.Length;
        int fade = spec.Mode == "ping-pong" ? 0 : (int)Math.Min(size / 2, (long)Math.Round(spec.CrossfadeMs * rate / 1000.0));
        int period = size - fade;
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
