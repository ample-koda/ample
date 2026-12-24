using Ample.Audio.Engine;

namespace Ample.Audio.Live;

/// <summary>
/// How loud a sound is, as one number for a pad, a pluck and a drum: the loudest 400 ms of it in LUFS (ITU-R BS.1770, momentary). A measure over the whole sound
/// would call a hit soft because it is short. The measure of the own sounds is written in <c>plan/sound-levels.md</c>.
/// </summary>
public static class SoundLevel
{
    /// <summary>The velocity the notes are played with.</summary>
    public const int Velocity = 90;

    /// <summary>Gets the notes of a melodic sound: C3, C4 and C5, each held one second and measured alone.</summary>
    public static IReadOnlyList<int> Notes { get; } = [48, 60, 72];

    /// <summary>Gets the notes of a kit: kick, snare and closed hat.</summary>
    public static IReadOnlyList<int> Hits { get; } = [36, 38, 42];

    /// <summary>The loudest 400 ms of a stereo sound; a shorter sound counts as if silence follows.</summary>
    /// <param name="left">The left samples, -1 to 1.</param>
    /// <param name="right">The right samples, as many; the same as the left for a mono sound (it is heard on both sides).</param>
    /// <param name="rate">The rate.</param>
    /// <returns>LUFS, or null for silence.</returns>
    public static double? Momentary(double[] left, double[] right, int rate)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        double[] l = Loudness.KWeight(left, rate, SampleMath.Precise), r = Loudness.KWeight(right, rate, SampleMath.Precise);
        int window = rate * 400 / 1000;
        double sum = 0, most = 0;
        for (int i = 0; i < l.Length; i++)
        {
            sum += (l[i] * l[i]) + (r[i] * r[i]);
            if (i >= window) sum -= (l[i - window] * l[i - window]) + (r[i - window] * r[i - window]);
            most = Math.Max(most, sum);
        }

        return most / window > 1e-12 ? -0.691 + (ToDb(most / window) / 2) : null;
    }

    /// <summary>The level of a sound from its notes: the mean of their energies.</summary>
    /// <param name="notes">The loudness of each note; null for one that is silent.</param>
    /// <returns>LUFS, or null when every note is silent.</returns>
    public static double? Of(IEnumerable<double?> notes)
    {
        double[] heard = [.. notes.OfType<double>().Select(n => FromDb(2 * n))];
        return heard.Length == 0 ? null : ToDb(heard.Average()) / 2;
    }

    /// <summary>
    /// A factor on the samples in dB. The level the keys sound at and the gain that Keep writes in the song both come from here and <see cref="FromDb"/>, so they are the same number
    /// on every machine.
    /// </summary>
    /// <param name="factor">The factor.</param>
    /// <returns>The gain in dB.</returns>
    internal static double ToDb(double factor) => 20 * SampleMath.Precise.Log10(factor);

    /// <summary>A gain in dB as a factor on the samples (<see cref="ToDb"/>).</summary>
    /// <param name="db">The gain in dB.</param>
    /// <returns>The factor.</returns>
    internal static double FromDb(double db) => SampleMath.Precise.Pow(10, db / 20);
}
