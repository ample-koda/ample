using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>
/// The master's tail (<c>tail on</c>): the song runs on after its last bar so a reverb, a delay or a galactic on the master bus dies out instead of
/// being cut at the bar line. The mix is made over up to <see cref="CapSeconds"/> more, then cut where the sound stays below <see cref="QuietDb"/>
/// (RMS of each channel) for <see cref="QuietSeconds"/>. <c>tail off</c> ends the song at its last bar. A master without <c>tail</c> has it on from ample 2 (the upgrade step of ample 1 writes <c>tail off</c>).
/// </summary>
public static class MasterTail
{
    /// <summary>The longest tail, in seconds.</summary>
    public const double CapSeconds = 30;

    /// <summary>How long the sound must stay quiet before it is cut, in seconds.</summary>
    public const double QuietSeconds = 0.3;

    /// <summary>The level under which the sound counts as quiet, in dBFS (RMS).</summary>
    public const double QuietDb = -90;

    // 10^(QuietDb / 20), written out as the platform maths of 0.2.2 gave it on x64, so every machine cuts at the same sample (#2515)
    internal const double QuietGain = 3.1622776601683795E-05;

    /// <summary>Gets whether a master block asks for its tail: <c>tail on</c> or no <c>tail</c> (a block read as ample 1 has <c>tail off</c> written by <see cref="AmpleVersions.ForBuild"/>), and no slice (a slice says where the sound ends).</summary>
    /// <param name="master">The master block.</param>
    /// <returns>True when the song runs on.</returns>
    public static bool IsOn(BlockNode master)
    {
        ArgumentNullException.ThrowIfNull(master);
        string? Text(string name) => master.Parameters.FirstOrDefault(p => p.Name == name)?.Value.Trim().Trim('"');
        return (Text("tail") ?? "on") == "on" && string.IsNullOrEmpty(Text("slice_from")) && string.IsNullOrEmpty(Text("slice_to"));
    }

    /// <summary>Gets the bars made after the last bar: enough for <see cref="CapSeconds"/>.</summary>
    /// <param name="sampleRate">The sample rate.</param>
    /// <param name="samplesPerBar">The samples of one bar.</param>
    /// <returns>The bars.</returns>
    public static int Bars(int sampleRate, int samplesPerBar) => (int)Math.Ceiling(CapSeconds * sampleRate / Math.Max(1, samplesPerBar));

    /// <summary>The bars after the song that hold the longest tail, on the clock of the song.</summary>
    /// <param name="clock">The clock.</param>
    /// <param name="songBars">The bars of the song.</param>
    /// <returns>The bars.</returns>
    public static int Bars(Ample.Language.SongClock clock, int songBars)
    {
        ArgumentNullException.ThrowIfNull(clock);
        if (clock.IsConstant) return Bars(clock.Rate, clock.BarFrames(1));
        long end = clock.BarStart(songBars + 1) + (long)Math.Ceiling(CapSeconds * (double)clock.Rate);
        int bars = 1;
        while (clock.BarStart(songBars + bars + 1) < end) bars++;
        return bars;
    }

    /// <summary>Gets where the sound ends: the first sample at or after <paramref name="songEnd"/> from which every channel stays quiet for
    /// <see cref="QuietSeconds"/>, never more than <see cref="CapSeconds"/> after the song end, never past the audio.</summary>
    /// <param name="channels">The channels (one or two).</param>
    /// <param name="songEnd">The first sample after the last bar.</param>
    /// <param name="sampleRate">The sample rate.</param>
    /// <returns>The length to keep.</returns>
    public static long End(IReadOnlyList<short[]> channels, long songEnd, int sampleRate)
    {
        ArgumentNullException.ThrowIfNull(channels);
        long length = channels.Count == 0 ? 0 : channels.Min(c => (long)c.Length);
        long cap = Math.Min(length, songEnd + (long)Math.Round(CapSeconds * sampleRate));
        if (songEnd >= cap) return Math.Min(songEnd, length);
        int window = Math.Max(1, (int)Math.Round(QuietSeconds * sampleRate));
        double full = 32768.0 * QuietGain;
        double limit = full * full * window;   // a sum of squares under this over the window: the RMS is under QuietDb
        double[] sums = new double[channels.Count];
        for (long p = songEnd; p < cap; p++)
        {
            // the window is p .. p + window, slid one sample at a time (the end of the audio counts as quiet)
            if (p == songEnd)
            {
                for (int c = 0; c < channels.Count; c++)
                    for (long i = p; i < Math.Min(length, p + window); i++) sums[c] += (double)channels[c][i] * channels[c][i];
            }
            else
            {
                for (int c = 0; c < channels.Count; c++)
                {
                    double gone = channels[c][p - 1], added = p + window - 1 < length ? channels[c][p + window - 1] : 0;
                    sums[c] += added * added - gone * gone;
                }
            }

            if (sums.All(s => s < limit)) return p;
        }

        return cap;
    }

    /// <summary>The same as <see cref="End"/> for float channels (ample 3): the samples are read at the 16-bit scale (times 32768), so the quiet level is the same.</summary>
    /// <param name="channels">The channels (one or two).</param>
    /// <param name="songEnd">The first sample after the last bar.</param>
    /// <param name="sampleRate">The sample rate.</param>
    /// <returns>The length to keep.</returns>
    public static long EndFloat(IReadOnlyList<float[]> channels, long songEnd, int sampleRate)
    {
        ArgumentNullException.ThrowIfNull(channels);
        long length = channels.Count == 0 ? 0 : channels.Min(c => (long)c.Length);
        long cap = Math.Min(length, songEnd + (long)Math.Round(CapSeconds * sampleRate));
        if (songEnd >= cap) return Math.Min(songEnd, length);
        int window = Math.Max(1, (int)Math.Round(QuietSeconds * sampleRate));
        double full = 32768.0 * QuietGain;
        double limit = full * full * window;
        double[] sums = new double[channels.Count];
        for (long p = songEnd; p < cap; p++)
        {
            if (p == songEnd)
            {
                for (int c = 0; c < channels.Count; c++)
                    for (long i = p; i < Math.Min(length, p + window); i++) sums[c] += (double)channels[c][i] * 32768.0 * channels[c][i] * 32768.0;
            }
            else
            {
                for (int c = 0; c < channels.Count; c++)
                {
                    double gone = channels[c][p - 1] * 32768.0, added = p + window - 1 < length ? channels[c][p + window - 1] * 32768.0 : 0;
                    sums[c] += added * added - gone * gone;
                }
            }

            if (sums.All(s => s < limit)) return p;
        }

        return cap;
    }

    /// <summary>
    /// Cuts a master take (16-bit or float WAV, mono or stereo) where its tail ends. Only the samples after the song are read and the kept ones are copied as
    /// bytes, so a long song costs its cut take and no decoded copies of it (MEM-3).
    /// </summary>
    /// <param name="wav">The take, made over the song and the tail bars.</param>
    /// <param name="songEnd">The first sample after the last bar.</param>
    /// <returns>The take, cut; the same array when nothing is cut.</returns>
    public static byte[] Cut(byte[] wav, long songEnd)
    {
        ArgumentNullException.ThrowIfNull(wav);
        ArgumentOutOfRangeException.ThrowIfNegative(songEnd);
        if (FloatTake.Is(wav))
        {
            // ample 3: a float master take is cut the same way, and stays float
            FloatTake.FloatView view = new(wav);
            (int from, int frames) = TailSpan(view.Frames, songEnd, view.SampleRate);
            if (frames == 0) return wav;
            float[] left = new float[frames];
            float[]? right = view.Stereo ? new float[frames] : null;
            for (int i = 0; i < frames; i++)
            {
                left[i] = view.Left(from + i);
                if (right is not null) right[i] = view.Right(from + i);
            }

            int kept = from + (int)EndFloat(right is null ? [left] : [left, right], 0, view.SampleRate);
            if (kept >= view.Frames) return wav;
            byte[] take = FloatTake.Header(kept, view.Stereo, view.SampleRate);
            wav.AsSpan(FloatTake.Data(wav).Start, take.Length - 44).CopyTo(take.AsSpan(44));   // the samples as they are: a float is a float
            return take;
        }

        bool stereo = ChannelAudio.IsStereo(wav);
        int rate = Wav.SampleRate(wav);
        Pcm16 pcm = Wav.Read(wav, mono: false);
        (int first, int count) = TailSpan(pcm.Frames, songEnd, rate);
        if (count == 0) return wav;
        short[] l = new short[count];
        short[]? r = stereo ? new short[count] : null;
        for (int i = 0; i < count; i++)
        {
            l[i] = pcm.Left(first + i);
            if (r is not null) r[i] = pcm.Right(first + i);
        }

        int end = first + (int)End(r is null ? [l] : [l, r], 0, rate);
        if (end >= pcm.Frames) return wav;
        byte[] cut = stereo ? StereoWav.Header(end, rate) : Wav.Header(end, rate);
        wav.AsSpan(stereo ? StereoWav.Data(wav).Start : 44, cut.Length - 44).CopyTo(cut.AsSpan(44));
        return cut;
    }

    // the frames End and EndFloat read: from the end of the song to the longest tail and one window more (none when the take ends with the song)
    private static (int From, int Frames) TailSpan(int length, long songEnd, int sampleRate)
    {
        if (songEnd >= length) return (length, 0);
        long read = (long)Math.Round(CapSeconds * sampleRate) + Math.Max(1, (long)Math.Round(QuietSeconds * sampleRate));
        return ((int)songEnd, (int)Math.Min(length - songEnd, read));
    }
}
