namespace Ample.Audio.Engine;

/// <summary>
/// The data behind "Migrate to ample 3" in the Studio (plan/float-ample4 step 9): which blocks of a song become float, which stay 16 bit and why, and the
/// difference between an old render and a new one (peak and RMS of the difference). JavaScript twin: <c>web/lib/float-migration.mjs</c>.
/// </summary>
public static class FloatMigrationReport
{
    /// <summary>One row of the table: a block type with the number of blocks of the song and what ample 3 does with it.</summary>
    /// <param name="Type">The block type.</param>
    /// <param name="Count">How many blocks of the song have the type.</param>
    /// <param name="MakesFloat">Whether the type writes float takes in ample 3.</param>
    /// <param name="Reason">Why a block stays 16 bit (empty for a float block).</param>
    public sealed record Row(string Type, int Count, bool MakesFloat, string Reason);

    /// <summary>Gives the table for the block types of a song, sorted by type.</summary>
    /// <param name="blockTypes">The type of every block of the song.</param>
    /// <returns>One row per type.</returns>
    public static IReadOnlyList<Row> Table(IEnumerable<string> blockTypes) =>
    [
        .. blockTypes.GroupBy(t => t, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g =>
        {
            bool makes = TakePrecision.Makes(g.Key, true, FloatMode.All);
            return new Row(g.Key, g.Count(), makes, makes ? string.Empty : ReasonFor(g.Key));
        }),
    ];

    /// <summary>Why a block type stays 16 bit: it has no float path, or it is not in the table.</summary>
    /// <param name="type">The block type.</param>
    /// <returns>A short reason.</returns>
    public static string ReasonFor(string type) =>
        TakePrecision.Of(type) is null ? "no entry in the precision table" : "integer core (16-bit output)";

    /// <summary>The difference between an old render and a new one.</summary>
    /// <param name="PeakDb">The peak of the difference in dBFS (negative infinity for none).</param>
    /// <param name="RmsDb">The RMS of the difference in dBFS (negative infinity for none).</param>
    /// <param name="Frames">The number of frames compared (the shorter of the two).</param>
    public sealed record Difference(double PeakDb, double RmsDb, int Frames);

    /// <summary>Compares two renders channel by channel over their common length.</summary>
    /// <param name="oldLeft">The old left channel (full scale is 1).</param>
    /// <param name="oldRight">The old right channel.</param>
    /// <param name="newLeft">The new left channel.</param>
    /// <param name="newRight">The new right channel.</param>
    /// <returns>The difference.</returns>
    public static Difference Compare(float[] oldLeft, float[] oldRight, float[] newLeft, float[] newRight)
    {
        int frames = Math.Min(Math.Min(oldLeft.Length, oldRight.Length), Math.Min(newLeft.Length, newRight.Length));
        double peak = 0, sum = 0;
        for (int i = 0; i < frames; i++)
        {
            double a = (double)newLeft[i] - oldLeft[i], b = (double)newRight[i] - oldRight[i];
            peak = Math.Max(peak, Math.Max(Math.Abs(a), Math.Abs(b)));
            sum += (a * a) + (b * b);
        }

        double rms = frames == 0 ? 0 : Math.Sqrt(sum / (2.0 * frames));
        return new Difference(Db(peak), Db(rms), frames);
    }

    private static double Db(double x) => x <= 0 ? double.NegativeInfinity : 20.0 * Math.Log10(x);   // sample-math-ok: a level in a report, not a sample

    /// <summary>The difference of two WAV files (any take format) as peak and RMS.</summary>
    /// <param name="oldWav">The old render.</param>
    /// <param name="newWav">The new render.</param>
    /// <returns>The difference.</returns>
    public static Difference CompareWav(byte[] oldWav, byte[] newWav)
    {
        (float[] a, float[] b) = Channels(oldWav);
        (float[] c, float[] d) = Channels(newWav);
        return Compare(a, b, c, d);
    }

    /// <summary>
    /// The peak of the difference of two WAV files per bar, in dBFS (negative infinity where they are the same): the places a migration changes, for the
    /// strip of the migration dialog. A file that is shorter counts as silence after its end. Studio only (no JavaScript twin).
    /// </summary>
    /// <param name="oldWav">The old render.</param>
    /// <param name="newWav">The new render.</param>
    /// <param name="samplesPerBar">The frames of one bar.</param>
    /// <returns>One value per bar, from the first frame of the files.</returns>
    public static double[] PeakPerBar(byte[] oldWav, byte[] newWav, int samplesPerBar)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(samplesPerBar, 1);
        (float[] a, float[] b) = Channels(oldWav);
        (float[] c, float[] d) = Channels(newWav);
        int frames = Math.Max(a.Length, c.Length);
        double[] bars = new double[(frames + samplesPerBar - 1) / samplesPerBar];
        for (int bar = 0; bar < bars.Length; bar++)
        {
            double peak = 0;
            for (int i = bar * samplesPerBar, end = Math.Min(frames, (bar + 1) * samplesPerBar); i < end; i++)
            {
                peak = Math.Max(peak, Math.Max(Math.Abs(At(a, i) - At(c, i)), Math.Abs(At(b, i) - At(d, i))));
            }

            bars[bar] = Db(peak);
        }

        return bars;
    }

    /// <summary>The peak level of a WAV file in <paramref name="columns"/> equal parts (0 to 1), for a waveform.</summary>
    /// <param name="wav">The file.</param>
    /// <param name="columns">The parts.</param>
    /// <returns>One peak per part.</returns>
    public static float[] Peaks(byte[] wav, int columns)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(columns, 1);
        (float[] left, float[] right) = Channels(wav);
        float[] peaks = new float[columns];
        if (left.Length == 0) return peaks;
        for (int i = 0; i < left.Length; i++)
        {
            int column = (int)((long)i * columns / left.Length);
            peaks[column] = Math.Max(peaks[column], Math.Min(1f, Math.Max(Math.Abs(left[i]), Math.Abs(right[i]))));
        }

        return peaks;
    }

    private static double At(float[] x, int i) => i < x.Length ? x[i] : 0;

    private static (float[] Left, float[] Right) Channels(byte[] wav)
    {
        if (FloatWavReader.Read(wav) is { } read) return (read.Left, read.Right ?? read.Left);
        throw new InvalidDataException("not a WAV file");
    }
}
