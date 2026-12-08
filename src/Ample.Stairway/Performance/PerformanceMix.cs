using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Stairway.Playback;

namespace Ample.Stairway.Performance;

/// <summary>
/// The gain of a lane (plan/native-studio-performance.md 3): the deck crossfade and the lane's level, a stage of the lane's chain. A new gain (any thread)
/// is reached over one buffer, so a move of the crossfader does not click. Unity passes the samples as they are (a clip is its take bit for bit).
/// </summary>
public sealed class LaneGain : IStreamingEffect
{
    /// <summary>Unity in the gain's fixed point.</summary>
    public const int Unity = 32768;

    private int target = Unity;
    private int now = Unity;

    /// <inheritdoc/>
    public string BlockType => "lane";

    /// <inheritdoc/>
    public bool Exact => true;

    /// <inheritdoc/>
    public int LatencyFrames => 0;

    /// <summary>Gets the gain the lane goes to (0 to <see cref="Unity"/>).</summary>
    public int Target => Volatile.Read(ref target);

    /// <summary>Sets the gain (any thread): 0 is silence, 1 is unity; reached over the next buffer.</summary>
    /// <param name="gain">The gain, 0 to 1.</param>
    public void Set(double gain)
    {
        if (!double.IsFinite(gain)) return;   // a NaN would become 0 and silence the lane for good: the old gain stays
        Volatile.Write(ref target, (int)Math.Round(Math.Clamp(gain, 0, 1) * Unity));
    }

    /// <inheritdoc/>
    public void Process(Span<int> interleaved, int frames)
    {
        int to = Volatile.Read(ref target), from = now;
        if (from == Unity && to == Unity) return;
        int channels = frames > 0 ? interleaved.Length / frames : 0;
        for (int f = 0; f < frames; f++)
        {
            long g = from + ((long)(to - from) * (f + 1) / frames);
            for (int c = 0; c < channels; c++)
            {
                int i = (f * channels) + c;
                interleaved[i] = (int)(interleaved[i] * g / Unity);
            }
        }

        now = to;
    }

    /// <inheritdoc/>
    public void Reset() => now = Volatile.Read(ref target);

    /// <summary>The gains of deck A and deck B at a crossfader place (0 only A, 1 only B), equal power, exactly 1 and 0 at the ends (the web's crossfadeGains).</summary>
    /// <param name="place">The place of the crossfader.</param>
    /// <returns>The two gains.</returns>
    /// <remarks>A gain of a live set, not a sample of a build: <see cref="Math.Cos(double)"/> is good enough here (nothing is captured from it).</remarks>
    public static (double A, double B) Crossfade(double place)
    {
        double p = double.IsNaN(place) ? 0.5 : Math.Clamp(place, 0, 1);
        if (p == 0) return (1, 0);
        if (p == 1) return (0, 1);
        return (Math.Cos(p * Math.PI / 2), Math.Sin(p * Math.PI / 2));
    }
}

/// <summary>
/// The sum of the lanes of a set (the input of the set's chain): every lane is pulled at the same frame of the set, rendered ahead in a short ring of its
/// own by the workers (an interactive ring, so a launch can land soon), and added as the engine's integers. The twin of <see cref="MixSource"/> without a
/// mixer block: no pan and no gain per input (the lanes carry their own <see cref="LaneGain"/>), the sum limited as the mixer limits it.
/// </summary>
public sealed class PerformanceMix : IFuseInput
{
    private readonly FuseChainVoice[] lanes;
    private readonly FuseBranch?[] rings;
    private readonly int[] lanePeaks;
    private readonly int[] scratch;
    private readonly long[] sum;

    /// <summary>Initializes a new instance of the <see cref="PerformanceMix"/> class.</summary>
    /// <param name="lanes">The chain of every lane (all at one rate, stereo).</param>
    /// <param name="workers">The pool that renders the lanes ahead, or null: every lane is pulled here (a test).</param>
    /// <param name="maxFrames">The largest pull.</param>
    public PerformanceMix(IReadOnlyList<FuseChainVoice> lanes, FuseWorkers? workers, int maxFrames = 16384)
    {
        ArgumentNullException.ThrowIfNull(lanes);
        if (lanes.Count == 0) throw new ArgumentException("A set has at least one lane.", nameof(lanes));
        this.lanes = [.. lanes];
        rings = [.. this.lanes.Select(v => FuseBranch.For(v, workers))];
        lanePeaks = new int[this.lanes.Length];
        foreach (FuseBranch? ring in rings) ring?.SetHot(true);   // a launch is heard a short ring after it is asked for
        Channels = this.lanes[0].Channels;
        scratch = new int[maxFrames * Channels];
        sum = new long[maxFrames * Channels];
    }

    /// <summary>Gets the ring of every lane (null for a lane pulled here).</summary>
    public IReadOnlyList<FuseBranch?> Rings => rings;

    /// <inheritdoc/>
    public int Channels { get; }

    /// <inheritdoc/>
    public TakeStream? FirstTake => null;

    /// <inheritdoc/>
    public int SampleRate => lanes[0].Input.SampleRate;

    /// <inheritdoc/>
    public int Contiguous()
    {
        int least = int.MaxValue;
        for (int k = 0; k < lanes.Length; k++) least = Math.Min(least, rings[k]?.Contiguous() ?? lanes[k].Input.Contiguous());
        return least == int.MaxValue ? 0 : least;
    }

    /// <inheritdoc/>
    public long NextFrame() => rings[0] is { } ring ? ring.NextFrame() : lanes[0].Input.NextFrame();

    /// <summary>Gets whether every lane has frames ready.</summary>
    /// <returns>True when all are ready.</returns>
    public bool Ready()
    {
        for (int k = 0; k < lanes.Length; k++)
        {
            if (!(rings[k]?.Ready() ?? lanes[k].Ready())) return false;
        }

        return true;
    }

    private int peakLeft;
    private int peakRight;

    /// <summary>The loudest sample of each side since the last call (the master meter of the Perform screen; the audio thread only stores, the screen takes and clears).</summary>
    /// <returns>The left and the right peak, in the engine integers.</returns>
    public (int Left, int Right) TakePeaks() => (Interlocked.Exchange(ref peakLeft, 0), Interlocked.Exchange(ref peakRight, 0));

    /// <summary>The loudest sample each lane gave since the last call (a diagnostic: which lane makes sound).</summary>
    /// <returns>One peak per lane, in the order of the lanes.</returns>
    public int[] TakeLanePeaks()
    {
        int[] taken = new int[lanePeaks.Length];
        for (int k = 0; k < taken.Length; k++) taken[k] = Interlocked.Exchange(ref lanePeaks[k], 0);
        return taken;
    }

    /// <inheritdoc/>
    public int Pull(Span<int> into, int frames)
    {
        int c = Channels, n = Math.Min(frames, scratch.Length / c);
        Span<long> acc = sum.AsSpan(0, n * c);
        acc.Clear();
        for (int k = 0; k < lanes.Length; k++)
        {
            Span<int> s = scratch.AsSpan(0, n * c);
            s.Clear();
            if (rings[k] is { } ring) ring.Read(s, n);   // an empty ring is silence and an underrun
            else lanes[k].Pull(s, n);
            int lanePeak = 0;
            for (int i = 0; i < s.Length; i++)
            {
                acc[i] += s[i];
                int abs = s[i] < 0 ? -s[i] : s[i];
                if (abs > lanePeak) lanePeak = abs;
            }

            if (lanePeak > Volatile.Read(ref lanePeaks[k])) Volatile.Write(ref lanePeaks[k], lanePeak);
        }

        int left = 0, right = 0;
        for (int i = 0; i < acc.Length; i++)
        {
            int v = FixedAudio.Limit(acc[i], true);
            into[i] = v;
            int a = v < 0 ? -v : v;
            if ((i % c) == 0) left = Math.Max(left, a);
            else right = Math.Max(right, a);
        }

        if (c == 1) right = left;
        if (left > Volatile.Read(ref peakLeft)) Volatile.Write(ref peakLeft, left);   // the screen takes it back to 0; no allocation here
        if (right > Volatile.Read(ref peakRight)) Volatile.Write(ref peakRight, right);
        return n;
    }

    /// <inheritdoc/>
    public void ReadyNow()
    {
        for (int k = 0; k < lanes.Length; k++)
        {
            if (rings[k] is null) lanes[k].Input.ReadyNow();
        }
    }

    /// <inheritdoc/>
    public void RetireAll()
    {
        for (int k = 0; k < lanes.Length; k++)
        {
            if (rings[k] is { } ring) ring.RetireAll();
            else lanes[k].RetireAll();
        }
    }

    /// <inheritdoc/>
    public void SeekTo(long songFrame)
    {
        for (int k = 0; k < lanes.Length; k++)
        {
            if (rings[k] is { } ring) ring.SeekTo(songFrame);
            else lanes[k].SeekTo(songFrame);
        }
    }
}
