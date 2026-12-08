namespace Ample.Stairway.Performance;

/// <summary>A line of the beat grid on a waveform (PF20): its frame and whether it is a downbeat (the first beat of a bar).</summary>
/// <param name="Frame">The frame.</param>
/// <param name="Downbeat">Whether it starts a bar.</param>
/// <param name="Bar">The bar (1 is the first).</param>
public readonly record struct GridLine(long Frame, bool Downbeat, int Bar);

/// <summary>
/// The waveform of a deck coloured by band (PF20): for every column of the picture the peak of the low band (below 250 Hz, drawn red), the mid band
/// (green) and the high band (above 2.5 kHz, blue), the same edges as <see cref="DeckMixer"/>, plus the beat grid. Made off the audio thread when a song is
/// loaded on a deck (it allocates its result).
/// </summary>
public sealed class BandWaveform
{
    private BandWaveform(float[] low, float[] mid, float[] high, long frames)
    {
        Low = low;
        Mid = mid;
        High = high;
        Frames = frames;
    }

    /// <summary>Gets the peak of the low band per column, 0 to 1 (1 is the loudest column of any band).</summary>
    public IReadOnlyList<float> Low { get; }

    /// <summary>Gets the peak of the mid band per column.</summary>
    public IReadOnlyList<float> Mid { get; }

    /// <summary>Gets the peak of the high band per column.</summary>
    public IReadOnlyList<float> High { get; }

    /// <summary>Gets the frames the waveform covers.</summary>
    public long Frames { get; }

    /// <summary>Makes the waveform of interleaved samples.</summary>
    /// <param name="interleaved">The samples (engine integers or floats as doubles; the scale does not matter, the result is normalised).</param>
    /// <param name="channels">The channels.</param>
    /// <param name="rate">The rate.</param>
    /// <param name="columns">The columns of the picture.</param>
    /// <returns>The waveform.</returns>
    public static BandWaveform Of(ReadOnlySpan<int> interleaved, int channels, int rate, int columns)
    {
        int c = Math.Max(1, channels), cols = Math.Max(1, columns);
        long frames = interleaved.Length / c;
        float[] low = new float[cols], mid = new float[cols], high = new float[cols];
        double aLow = OnePole(DeckMixer.LowEdge, rate), aHigh = OnePole(DeckMixer.HighEdge, rate);
        double l1 = 0, l2 = 0, h1 = 0, h2 = 0;
        for (long f = 0; f < frames; f++)
        {
            double x = 0;
            for (int k = 0; k < c; k++) x += interleaved[(int)((f * c) + k)];
            x /= c;
            l1 += aLow * (x - l1);
            l2 += aLow * (l1 - l2);        // two one-pole low-passes: the low band
            h1 += aHigh * (x - h1);
            h2 += aHigh * (h1 - h2);       // what is above the high edge is what this low-pass leaves out
            double lo = l2, hi = x - h2, mi = x - lo - hi;
            int col = (int)(f * cols / Math.Max(1, frames));
            low[col] = Math.Max(low[col], (float)Math.Abs(lo));
            mid[col] = Math.Max(mid[col], (float)Math.Abs(mi));
            high[col] = Math.Max(high[col], (float)Math.Abs(hi));
        }

        float top = 1e-9f;
        for (int i = 0; i < cols; i++) top = Math.Max(top, Math.Max(low[i], Math.Max(mid[i], high[i])));
        for (int i = 0; i < cols; i++)
        {
            low[i] /= top;
            mid[i] /= top;
            high[i] /= top;
        }

        return new BandWaveform(low, mid, high, frames);
    }

    /// <summary>The lines of the beat grid between two frames (both decks draw theirs, so lined-up downbeats show the beatmatch).</summary>
    /// <param name="from">The first frame of the view.</param>
    /// <param name="to">The frame after the view.</param>
    /// <param name="origin">The frame of bar 1.</param>
    /// <param name="framesPerBeat">The frames of a beat.</param>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    /// <param name="most">The most lines (a zoomed-out view draws only the bars when there would be more).</param>
    /// <returns>The lines in order.</returns>
    public static IReadOnlyList<GridLine> Grid(long from, long to, long origin, double framesPerBeat, int beatsPerBar, int most = 512)
    {
        List<GridLine> lines = [];
        double beat = Math.Max(1, framesPerBeat);
        int bpb = Math.Max(1, beatsPerBar);
        bool barsOnly = (to - from) / beat > most;
        double step = barsOnly ? beat * bpb : beat;
        long k = (long)Math.Ceiling((from - origin) / step);
        for (; lines.Count < most; k++)
        {
            long frame = origin + (long)Math.Round(k * step);
            if (frame >= to) break;
            long beatIndex = barsOnly ? k * bpb : k;
            bool down = beatIndex % bpb == 0;
            int bar = (int)Math.Floor(beatIndex / (double)bpb) + 1;
            lines.Add(new GridLine(frame, down, bar));
        }

        return lines;
    }

    private static double OnePole(double hz, int rate) => 1 - Math.Exp(-2 * Math.PI * hz / Math.Max(1, rate));
}
