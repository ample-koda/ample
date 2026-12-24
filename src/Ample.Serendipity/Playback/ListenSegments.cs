using System.IO;
using Ample.Language;
using NAudio.Wave;

namespace Ample.Serendipity.Playback;

/// <summary>How silence in a block preview is heard (J1.1, the web's Live Preview setting "Silence in a block preview").</summary>
public enum ListenSilence
{
    /// <summary>Without the silence before the first and after the last sound.</summary>
    Edges,

    /// <summary>The take as it is.</summary>
    Original,

    /// <summary>Also without inner silences of at least one bar and two seconds.</summary>
    Gaps,
}

/// <summary>
/// The parts of a take that are heard (J1.1): a twin of the web's <c>silentWindows</c> and <c>playSegments</c> in <c>web/lib/listen-segments.mjs</c> (a node
/// parity test compares them), and the WAV of the heard parts one after the other. Pure apart from making the WAV.
/// </summary>
public static class ListenSegments
{
    /// <summary>One flag per window: true when the window is silent (RMS under <paramref name="thresholdDb"/> dBFS on every channel).</summary>
    /// <param name="channels">The channels.</param>
    /// <param name="rate">The rate.</param>
    /// <param name="windowMs">The window in milliseconds.</param>
    /// <param name="thresholdDb">The level under which a window is silent.</param>
    /// <returns>The flags and the length of a window in seconds.</returns>
    public static (bool[] Silent, double WindowSeconds) SilentWindows(float[][] channels, int rate, double windowMs = 10, double thresholdDb = -60)
    {
        ArgumentNullException.ThrowIfNull(channels);
        int size = Math.Max(1, (int)WebRounding.HalfUp(rate * windowMs / 1000)), length = channels.Length == 0 ? 0 : channels[0].Length;
        int count = (length + size - 1) / size;
        bool[] flags = new bool[count];
        double limit = Math.Pow(10, thresholdDb / 20);
        for (int w = 0; w < count; w++)
        {
            bool loud = false;
            int from = w * size, to = Math.Min(length, from + size);
            foreach (float[] channel in channels)
            {
                double sum = 0;
                for (int i = from; i < to; i++) sum += channel[i] * (double)channel[i];
                if (Math.Sqrt(sum / Math.Max(1, to - from)) >= limit)
                {
                    loud = true;
                    break;
                }
            }

            flags[w] = !loud;
        }

        return (flags, size / (double)rate);
    }

    /// <summary>
    /// The parts of a loop that play, in take seconds (the web's <c>playSegments</c>): the whole loop, without the silence at the edges, or also without inner gaps
    /// of at least <paramref name="minGapBars"/> bars and <paramref name="minGapSeconds"/> seconds; <paramref name="padSeconds"/> stays around sound. A loop
    /// without sound keeps its length (Silent).
    /// </summary>
    /// <returns>The parts, whether the loop is silent, and the seconds skipped.</returns>
    public static (IReadOnlyList<(double From, double To)> Segments, bool Silent, double Skipped) Play(
        (bool[] Silent, double WindowSeconds) windows, (double Start, double End) loop, ListenSilence mode, double barSeconds = 2,
        double minGapSeconds = 2, double minGapBars = 1, double padSeconds = 0.15)
    {
        (bool[] flags, double win) = windows;
        (double From, double To)[] whole = [(loop.Start, loop.End)];
        int first = (int)Math.Floor(loop.Start / win), last = Math.Min(flags.Length, (int)Math.Ceiling(loop.End / win));
        List<(double From, double To)> sound = [];
        for (int w = first; w < last; w++)
        {
            if (flags[w]) continue;
            double from = Math.Max(loop.Start, w * win), to = Math.Min(loop.End, (w + 1) * win);
            if (sound.Count > 0 && Math.Abs(sound[^1].To - from) < 1e-9) sound[^1] = (sound[^1].From, to);
            else sound.Add((from, to));
        }

        if (sound.Count == 0) return (whole, true, 0);
        if (mode == ListenSilence.Original) return (whole, false, 0);
        double minGap = Math.Max(minGapSeconds, minGapBars * barSeconds);
        List<(double From, double To)> kept = [];
        foreach ((double from, double to) in sound)
        {
            if (kept.Count > 0 && (mode != ListenSilence.Gaps || from - kept[^1].To < minGap)) kept[^1] = (kept[^1].From, to);
            else kept.Add((from, to));
        }

        List<(double From, double To)> segments = [.. kept.Select(k => (Math.Max(loop.Start, k.From - padSeconds), Math.Min(loop.End, k.To + padSeconds)))];
        double heard = segments.Sum(s => s.To - s.From);
        return (segments, false, Math.Max(0, loop.End - loop.Start - heard));
    }

    /// <summary>The take time of a time in the heard loop (the web's <c>takeTimeAt</c>): the heard parts one after the other, wrapped.</summary>
    /// <param name="segments">The heard parts.</param>
    /// <param name="previewTime">Seconds into the heard loop.</param>
    /// <returns>Seconds into the take.</returns>
    public static double TakeTimeAt(IReadOnlyList<(double From, double To)> segments, double previewTime)
    {
        ArgumentNullException.ThrowIfNull(segments);
        double total = segments.Sum(s => s.To - s.From);
        if (!(total > 0)) return segments.Count > 0 ? segments[0].From : 0;
        double t = ((previewTime % total) + total) % total;
        foreach ((double from, double to) in segments)
        {
            if (t < to - from) return from + t;
            t -= to - from;
        }

        return segments[^1].To;
    }

    /// <summary>The heard parts one after the other, as a 32-bit float WAV.</summary>
    /// <param name="channels">The take's channels.</param>
    /// <param name="rate">The rate.</param>
    /// <param name="segments">The parts, in seconds.</param>
    /// <returns>The stream.</returns>
    public static Stream Joined(float[][] channels, int rate, IReadOnlyList<(double From, double To)> segments)
    {
        ArgumentNullException.ThrowIfNull(channels);
        ArgumentNullException.ThrowIfNull(segments);
        int count = Math.Max(1, channels.Length), length = channels.Length == 0 ? 0 : channels[0].Length;
        MemoryStream bytes = new();
        using (WaveFileWriter writer = new(new NAudio.Utils.IgnoreDisposeStream(bytes), WaveFormat.CreateIeeeFloatWaveFormat(rate, count)))
        {
            float[] frame = new float[count];
            foreach ((double from, double to) in segments)
            {
                int a = Math.Clamp((int)WebRounding.HalfUp(from * rate), 0, length), b = Math.Clamp((int)WebRounding.HalfUp(to * rate), a, length);
                for (int i = a; i < b; i++)
                {
                    for (int c = 0; c < count; c++) frame[c] = channels.Length == 0 ? 0f : channels[c][i];
                    writer.WriteSamples(frame, 0, count);
                }
            }
        }

        bytes.Position = 0;
        return bytes;
    }
}
