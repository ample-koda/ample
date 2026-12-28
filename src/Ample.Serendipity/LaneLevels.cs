using System.IO;
using Ample.Language;
using NAudio.Wave;

namespace Ample.Serendipity;

/// <summary>A mixer or bus input lane and the take data that feeds it (the data of the source block's output that the lane reads).</summary>
/// <param name="Mixer">The mixer or bus block.</param>
/// <param name="Index">The 0-based lane.</param>
/// <param name="DataId">The take data of the source output.</param>
/// <param name="Source">The name of the block that feeds the lane (the stem's name in the Visualiser).</param>
/// <param name="Start">The seconds of the song where the take begins: a block at bar 9 has a take from bar 9 on.</param>
public sealed record LaneSource(string Mixer, int Index, string DataId, string Source = "", double Start = 0);

/// <summary>The levels of a lane over time (one peak per <see cref="LaneLevels.HopMs"/> milliseconds) and the rules for finding and reading them.</summary>
public static class LaneLevels
{
    /// <summary>The length of one envelope step in milliseconds.</summary>
    public const int HopMs = 50;

    private const double MostSeconds = 6 * 3600;   // no start makes a list without end

    /// <summary>
    /// Gets the 0-based lane of a mixer input name: the song writes <c>audio1</c>, the parser keeps the template's name <c>in1</c>; both are lane 1.
    /// </summary>
    /// <param name="input">The input name.</param>
    /// <returns>The lane (0..63), or -1 when the name is not a lane.</returns>
    public static int LaneOf(string input) => PortNames.LaneOf(input);

    /// <summary>Reads a WAV stream into its peak envelope: the largest absolute sample of any channel in each step. An unreadable stream gives an empty envelope.</summary>
    /// <param name="wav">The seekable WAV stream.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The peaks (0..1).</returns>
    public static float[] Envelope(Stream wav, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(wav);
        try
        {
            using WaveFileReader reader = new(new LeaveOpenStream(wav));
            ISampleProvider samples = reader.ToSampleProvider();
            int channels = samples.WaveFormat.Channels;
            int step = Math.Max(1, samples.WaveFormat.SampleRate * HopMs / 1000) * channels;
            float[] block = new float[step];
            List<float> peaks = [];
            int read;
            while ((read = samples.Read(block, 0, step)) > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                float max = 0;
                for (int i = 0; i < read; i++) max = Math.Max(max, Math.Abs(block[i]));
                peaks.Add(Math.Min(1f, max));
            }

            return [.. peaks];
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidDataException or NotSupportedException)
        {
            return [];   // a sample format the converters do not read: the lane shows no level
        }
    }

    /// <summary>The envelope of a take that begins later in the song, on the time of the song: silent until its start.</summary>
    /// <param name="envelope">The peaks of the take.</param>
    /// <param name="start">Where the take begins, in seconds of the song.</param>
    /// <returns>The peaks from the start of the song on; the same list for a take that begins there.</returns>
    public static float[] InSong(float[] envelope, double start)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        int silent = envelope.Length == 0 || !(start > 0) ? 0 : (int)Math.Round(Math.Min(start, MostSeconds) * 1000 / HopMs);
        return silent == 0 ? envelope : [.. new float[silent], .. envelope];
    }

    /// <summary>Gets the peak of an envelope at a playback position (0 outside it).</summary>
    /// <param name="envelope">The peaks.</param>
    /// <param name="at">The position.</param>
    /// <returns>The peak.</returns>
    public static float PeakAt(IReadOnlyList<float> envelope, TimeSpan at)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (at < TimeSpan.Zero) return 0f;   // a negative position must not round up to the first step
        int i = (int)(at.TotalMilliseconds / HopMs);
        return i < envelope.Count ? envelope[i] : 0f;
    }
}
