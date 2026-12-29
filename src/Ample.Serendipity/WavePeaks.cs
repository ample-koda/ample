using System.IO;
using System.Windows;
using System.Windows.Media;
using NAudio.Wave;

namespace Ample.Serendipity;

/// <summary>Where the audio of a block (or of the master) is: the take data to read, for the waveform on the card and in the player.</summary>
/// <param name="Block">The block name, or an empty text for the master.</param>
/// <param name="DataId">The take data.</param>
public sealed record WaveSource(string Block, string DataId);

/// <summary>
/// A waveform as the screen draws it: for each of a fixed number of columns the lowest and the highest sample in that stretch of the audio. A long take is
/// a few hundred numbers, so it is cheap to keep for every block and to draw.
/// </summary>
/// <param name="Min">The lowest sample per column (-1 to 1).</param>
/// <param name="Max">The highest sample per column (-1 to 1).</param>
/// <param name="Seconds">The length of the audio.</param>
public sealed record WavePeaks(float[] Min, float[] Max, double Seconds)
{
    /// <summary>Gets the number of columns.</summary>
    public int Columns => Min.Length;

    /// <summary>Gets how far the take was read, 0 to 1 (1: the whole take; less while it is still being read).</summary>
    public double ReadPart { get; init; } = 1;

    /// <summary>The waveform of sounds that play together, each from the start of the song: the loudest of them in every column.</summary>
    /// <param name="parts">The waveforms, at least one.</param>
    /// <returns>The waveform, as long as the longest part.</returns>
    public static WavePeaks Together(IReadOnlyList<WavePeaks> parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        if (parts.Count == 1) return parts[0];
        double seconds = parts.Max(w => w.Seconds);
        int columns = parts.Max(w => w.Columns);
        float[] min = new float[columns], max = new float[columns];
        foreach (WavePeaks part in parts.Where(w => w.Columns > 0 && w.Seconds > 0))
        {
            double step = seconds / columns * part.Columns / part.Seconds;   // columns of the part in one column of the whole
            for (int i = 0; i < columns; i++)
            {
                int from = (int)(i * step), to = Math.Min(part.Columns, Math.Max(from + 1, (int)((i + 1) * step)));
                for (int c = from; c < to; c++) (min[i], max[i]) = (Math.Min(min[i], part.Min[c]), Math.Max(max[i], part.Max[c]));
            }
        }

        return new WavePeaks(min, max, seconds);
    }

    /// <summary>Reads a WAV stream into its peaks. A stream that is not a readable WAV gives null (a block can have notes or a report as output, not sound).</summary>
    /// <param name="wav">The seekable WAV stream.</param>
    /// <param name="columns">How many columns the waveform has (at most the number of sample frames).</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <param name="maxColumns">The most columns (the player strip asks for many, to zoom in; a card for few).</param>
    /// <returns>The peaks, or null when the data is not sound.</returns>
    /// <param name="progress">Gets the peaks read so far now and then (the columns not read yet are flat), so a long take is drawn as it is read.</param>
    public static WavePeaks? Compute(Stream wav, int columns, CancellationToken cancellationToken, int maxColumns = 4096, Action<WavePeaks>? progress = null, int progressMs = 250)
    {
        ArgumentNullException.ThrowIfNull(wav);
        try
        {
            using WaveFileReader reader = new(new LeaveOpenStream(wav));
            ISampleProvider samples = reader.ToSampleProvider();
            int channels = samples.WaveFormat.Channels;
            long frames = reader.SampleCount;
            if (frames <= 0 || channels <= 0) return null;
            int n = (int)Math.Clamp(Math.Min(columns, frames), 1, Math.Max(1, maxColumns));
            float[] min = new float[n], max = new float[n];
            Array.Fill(min, float.MaxValue);
            Array.Fill(max, float.MinValue);
            float[] block = new float[4096 * channels];
            long frame = 0;
            int read;
            double seconds = frames / (double)samples.WaveFormat.SampleRate;
            long nextReport = progress is null ? long.MaxValue : Environment.TickCount64 + progressMs;
            while ((read = samples.Read(block, 0, block.Length)) > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (Environment.TickCount64 >= nextReport)
                {
                    progress!(Partial(min, max, (int)Math.Min(n, frame * n / frames), seconds));
                    nextReport = Environment.TickCount64 + progressMs;
                }

                for (int i = 0; i + channels <= read; i += channels, frame++)
                {
                    int column = (int)Math.Min(n - 1, frame * n / frames);
                    for (int c = 0; c < channels; c++)
                    {
                        float v = block[i + c];
                        if (v < min[column]) min[column] = v;
                        if (v > max[column]) max[column] = v;
                    }
                }
            }

            for (int i = 0; i < n; i++)
            {
                if (min[i] > max[i]) min[i] = max[i] = 0;   // a column that got no sample (a stream shorter than its header said)
                min[i] = Math.Clamp(min[i], -1f, 1f);
                max[i] = Math.Clamp(max[i], -1f, 1f);
            }

            return new WavePeaks(min, max, frames / (double)samples.WaveFormat.SampleRate);
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidDataException or NotSupportedException)
        {
            return null;   // not a WAV, or a sample format the converters do not read
        }
    }

    // a copy of the columns read so far; the rest stay flat
    private static WavePeaks Partial(float[] min, float[] max, int filled, double seconds)
    {
        float[] a = new float[min.Length], b = new float[max.Length];
        for (int i = 0; i < filled; i++)
        {
            a[i] = Math.Clamp(min[i] > max[i] ? 0 : min[i], -1f, 1f);
            b[i] = Math.Clamp(min[i] > max[i] ? 0 : max[i], -1f, 1f);
        }

        return new WavePeaks(a, b, seconds) { ReadPart = filled / (double)Math.Max(1, min.Length) };
    }

    /// <summary>One filled outline of the waveform: the highest sample of every column along the top, the lowest back along the bottom, in a box 1 wide and 2 high (the middle at 1). Frozen.</summary>
    /// <returns>The shape; the caller stretches it over the place it draws in.</returns>
    public StreamGeometry Outline()
    {
        StreamGeometry shape = new();
        using (StreamGeometryContext g = shape.Open())
        {
            double step = 1.0 / Math.Max(1, Columns - 1);
            g.BeginFigure(new Point(0, 1 - Max[0]), true, true);
            for (int i = 1; i < Columns; i++) g.LineTo(new Point(i * step, 1 - Max[i]), true, false);
            for (int i = Columns - 1; i >= 0; i--) g.LineTo(new Point(i * step, 1 - Min[i]), true, false);
        }

        shape.Freeze();
        return shape;
    }

    /// <summary>Folds the waveform into fewer columns: each new column has the lowest and the highest sample of the columns it covers, so no peak is lost.</summary>
    /// <param name="columns">The number of columns wanted (a waveform that has no more than this is returned as it is).</param>
    /// <returns>The folded waveform.</returns>
    public WavePeaks Fold(int columns)
    {
        if (columns < 2 || Columns <= columns) return this;
        float[] min = new float[columns], max = new float[columns];
        for (int c = 0; c < columns; c++)
        {
            int from = (int)((long)c * Columns / columns), to = Math.Max(from + 1, (int)((long)(c + 1) * Columns / columns));
            float lo = float.MaxValue, hi = float.MinValue;
            for (int i = from; i < to; i++)
            {
                lo = Math.Min(lo, Min[i]);
                hi = Math.Max(hi, Max[i]);
            }

            min[c] = lo;
            max[c] = hi;
        }

        return new WavePeaks(min, max, Seconds);
    }

    /// <summary>Gets the column that holds a moment of the audio.</summary>
    /// <param name="seconds">The moment.</param>
    /// <returns>The column, held inside the waveform.</returns>
    public int ColumnAt(double seconds) => Seconds <= 0 ? 0 : (int)Math.Clamp(seconds / Seconds * Columns, 0, Columns - 1);
}
