namespace Ample.Audio.Engine;

/// <summary>
/// The reverb model <c>alien-spaceship</c> (<c>room { model alien-spaceship }</c>): a port of the Airwindows plugin kAlienSpaceship (MIT, Chris Johnson,
/// https://github.com/airwindows/airwindows, <c>plugins/LinuxVST/src/kAlienSpaceship/kAlienSpaceshipProc.cpp</c>, the double path). The sound is
/// undersampled (Derez, with the plugin's Bezier reconstruction), runs through a 3x3 Householder network of early reflections whose lengths Position
/// picks from a table of 36, is filtered by a second undersampler (Filter), and feeds a 6x6 network of 72 delay lines (18 to 377 ms, "a 4660 seat
/// arena") with Regen as its feedback; EarlyRF mixes the early reflections back in and Dry/Wet sets the blend. The loop of the plugin is translated
/// line by line by a script (ReverbAlienSpaceship.Plugin.cs keeps the plugin's names), so it can be compared with the source. Kept as in the plugin:
/// the right input of the filter's undersampler adds the left sample, the arithmetic order, the knobs as float. Differences: no denormal noise on
/// silent input (the plugin adds its dither generator times 1.18e-17 to a sample below 1.18e-23), and pow with a whole exponent is
/// <see cref="AirwindowsMath.PowInt"/> (as the C library rounds it), the other powers <see cref="EngineMath.Pow"/>. JavaScript twin:
/// web/lib/alien-spaceship-plugin.mjs from the same script.
/// </summary>
internal sealed partial class AlienSpaceshipCore
{
    /// <summary>The plugin's six knobs, 0 to 1: Regen, Derez, Filter, EarlyRF, Positin, Dry/Wet (all 0.5 in the plugin).</summary>
    /// <param name="rate">The rate.</param>
    /// <param name="knobs">The six knobs.</param>
    public AlienSpaceshipCore(int rate, ReadOnlySpan<double> knobs)
    {
        sampleRate = rate;
        Start();
        Knobs(knobs);
    }

    private void Knobs(ReadOnlySpan<double> knobs)
    {
        (A, B, C, D, E, F) = ((float)knobs[0], (float)knobs[1], (float)knobs[2], (float)knobs[3], (float)knobs[4], (float)knobs[5]);
        Setup();
    }

    /// <summary>New knobs; every line and place keeps going (the plugin reads its knobs at the start of each buffer in the same way).</summary>
    /// <param name="knobs">The six knobs.</param>
    internal void Retune(ReadOnlySpan<double> knobs) => Knobs(knobs);

    /// <summary>Empties the room as a new core has it (a seek); the knobs stay.</summary>
    internal void Reset() => Start();

    /// <summary>One frame in (full scale is 1.0), one frame out.</summary>
    /// <param name="left">The left sample.</param>
    /// <param name="right">The right sample.</param>
    /// <returns>The frame.</returns>
    public (double Left, double Right) Next(double left, double right) => Frame(left, right);

    /// <summary>The model over a whole take, as the build runs it: 16-bit samples as doubles in (full scale 32768), the same out.</summary>
    /// <param name="knobs">The six knobs.</param>
    /// <param name="left">The left samples.</param>
    /// <param name="right">The right samples (the left again for a mono source).</param>
    /// <param name="rate">The rate.</param>
    /// <param name="ct">Stops a long render.</param>
    /// <returns>Both sides.</returns>
    internal static (double[] Left, double[] Right) Process(double[] knobs, double[] left, double[] right, int rate, CancellationToken ct)
    {
        AlienSpaceshipCore core = new(rate, knobs);
        int n = left.Length;
        double[] l = new double[n], r = new double[n];
        for (int i = 0; i < n; i++)
        {
            if ((i & 0xFFFF) == 0) ct.ThrowIfCancellationRequested();
            (double a, double b) = core.Frame(left[i] / 32768.0, (right.Length == n ? right[i] : left[i]) / 32768.0);
            l[i] = a * 32768.0;
            r[i] = b * 32768.0;
        }

        return (l, r);
    }
}
