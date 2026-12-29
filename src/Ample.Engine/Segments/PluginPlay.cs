using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Engine.Segments;

/// <summary>
/// One plugin block that plays live in quick and dynamic, on a run of its own (<see cref="IContinuousRun"/>). The run only goes forward: each range adds its own stretch to what is kept, so
/// what rings in the plugin rings on. A range that does not follow begins the run again, some bars before it. Several threads may ask; one at a time is served.
/// </summary>
/// <param name="block">The name of the block.</param>
/// <param name="key">The key of the run.</param>
/// <param name="run">The run; given back by <see cref="Dispose"/>.</param>
/// <param name="owner">The running plugins of the song.</param>
internal sealed class PluginPlay(string block, string key, IContinuousRun run, ContinuousRuns owner) : IDisposable
{
    // what is kept behind the last frame made. One range can be longer (bars of a slow song, with the bars an echo rings before them): then more is kept
    private const int KeptSeconds = 60;

    private readonly Lock gate = new();
    private readonly int most = KeptSeconds * SegmentPlanner.Rate;
    private float[] left = [], right = [];   // rings: frame f lies at f % left.Length, for the frames from `first` to `made`
    private long first = -1, made, fed;
    private string? stopped;
    private bool closed;

    /// <summary>What starts the plugin of a block.</summary>
    /// <param name="Block">The block.</param>
    /// <param name="Key">The key of the run.</param>
    /// <param name="Renderer">Build's renderer of the block.</param>
    /// <param name="Request">The block, without its notes.</param>
    internal sealed record Start(BlockNode Block, string Key, IContinuousRenderer Renderer, RenderRequest Request);

    /// <summary>Gives the input of an effect: interleaved stereo, and its key or null.</summary>
    /// <param name="from">The first frame.</param>
    /// <param name="to">The frame after the last one.</param>
    /// <returns>The sound and the key; both null for an instrument.</returns>
    internal delegate (float[]? Input, float[]? Key) Hears(long from, long to);

    /// <summary>Gets how many times the run began at a place (a test).</summary>
    public int Begins { get; private set; }

    /// <summary>Gets or sets what is told once, when the plugin stops.</summary>
    public Action<string>? Trouble { get; set; }

    /// <summary>Frames of the block: from what is kept, and what is new from the plugin.</summary>
    /// <param name="request">The block with its notes.</param>
    /// <param name="length">The frames of the block.</param>
    /// <param name="from">The first frame, inside the block.</param>
    /// <param name="to">The frame after the last one, inside the block.</param>
    /// <param name="lead">The frames before a place that the run begins at after a jump.</param>
    /// <param name="hears">Gives the input.</param>
    /// <param name="check">Throws when nobody waits any more.</param>
    /// <returns>The frames per channel, or null when the plugin has stopped.</returns>
    public float[][]? Range(Func<RenderRequest> request, long length, long from, long to, long lead, Hears hears, Action check)
    {
        lock (gate)
        {
            if (stopped is not null || closed) return null;
            try
            {
                if (first < 0 || from < first || from > made) Begin(request(), length, Math.Max(0, from - lead));
                Extend(from, to, hears, check);
            }
            catch (AmpleException e)
            {
                stopped = e.Message;
                owner.Stopped(block, key, e.Message);
                Trouble?.Invoke($"Pulse: {block}: its plugin stopped, so it plays without it; it plays from its take at the next start. {e.Message}");
                return null;
            }

            float[][] range = [new float[to - from], new float[to - from]];
            Copy(left, range[0], from, to, at => (int)(at - from));
            Copy(right, range[1], from, to, at => (int)(at - from));
            return range;
        }
    }

    /// <summary>
    /// Gives the run back. It waits for the piece the plugin works on, up to the time after which a plugin counts as stopped. Only <see cref="PulseSession.Dispose"/> and an open
    /// that failed call it; the Studio does both off its UI thread.
    /// </summary>
    public void Dispose()
    {
        lock (gate)
        {
            if (closed) return;
            closed = true;
        }

        if (stopped is null) owner.Return(block, key, run);
        else run.Dispose();
    }

    private void Begin(RenderRequest request, long length, long place)
    {
        first = -1;   // a run that stops in the middle of this stands nowhere
        long start = place / run.BlockFrames * run.BlockFrames;   // the pieces lie as in a render
        run.Begin(request, checked((int)length), start);
        (first, made, fed) = (start, start, start);
        Begins++;
    }

    private void Extend(long from, long to, Hears hears, Action check)
    {
        int piece = run.BlockFrames, latency = run.LatencyFrames;
        long pieces = (to + latency - fed + piece - 1) / piece;
        if (made >= to || pieces <= 0) return;
        (float[]? input, float[]? keyed) = hears(fed, fed + (pieces * piece));
        Room(from, fed + (pieces * piece) - latency);
        for (long i = 0; i < pieces; i++)
        {
            check();   // between two pieces the run and what is kept agree, so a place that nobody wants any more is left here
            int at = checked((int)(2 * i * piece));
            float[] sound = run.Play(input?[at..(at + (2 * piece))], keyed?[at..(at + (2 * piece))]);
            for (int f = 0; f < piece; f++)
            {
                long frame = fed + f - latency;
                if (frame < first) continue;   // the delay of the plugin after a jump, or what is not kept
                int place = (int)(frame % left.Length);
                (left[place], right[place]) = (sound[2 * f], sound[(2 * f) + 1]);
            }

            fed += piece;
            made = Math.Max(first, fed - latency);
        }
    }

    // makes room up to a frame; the oldest frames go when there are too many, but never what is asked for from `from` on. A full ring is used again, so no memory is asked for
    private void Room(long from, long end)
    {
        if (end <= first) return;
        long wanted = Math.Min(end - first, Math.Max(most, end - from));
        if (wanted > left.Length)
        {
            int size = checked((int)Math.Max(wanted, Math.Min(2L * left.Length, most)));
            float[] l = new float[size], r = new float[size];
            long keep = Math.Max(first, end - size);
            if (keep < made)
            {
                Copy(left, l, keep, made, frame => (int)(frame % size));
                Copy(right, r, keep, made, frame => (int)(frame % size));
            }

            (left, right) = (l, r);
        }

        first = Math.Max(first, end - left.Length);
    }

    // copies frames out of a ring, in the runs that lie together on both sides
    private static void Copy(float[] ring, float[] target, long from, long to, Func<long, int> placeOf)
    {
        while (from < to)
        {
            int at = (int)(from % ring.Length), place = placeOf(from), run = (int)Math.Min(to - from, Math.Min(ring.Length - at, target.Length - place));
            Array.Copy(ring, at, target, place, run);
            from += run;
        }
    }
}
