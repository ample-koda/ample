using Ample.Audio.Engine;

namespace Ample.Audio.Live;

/// <summary>
/// What the modulation wheel and the pressure on a key do to a sound: the one place of these formulas, plain functions of a value, so a build can use the same ones
/// (plan M25, M26). A SoundFont has its own vibrato and pressure in its modulators; the build and the live voice both read those from the font.
/// </summary>
public static class LiveExpression
{
    /// <summary>The furthest a note bends live, in semitones either way (a note of its own channel, as MPE sends it: 48, and the wheel of the whole zone on top).</summary>
    public const double MostBend = 96;

    /// <summary>The vibrato of a full modulation wheel, in cents either way.</summary>
    public const double VibratoCents = 50;

    /// <summary>The waves of the vibrato in a second.</summary>
    public const double VibratoHz = 5;

    /// <summary>The semitones of full pressure on the pitch.</summary>
    public const double PressureSemitones = 2;

    /// <summary>A bend held to what a live note takes.</summary>
    /// <param name="semitones">The semitones.</param>
    /// <returns>The bend; 0 for what is no number.</returns>
    public static double Bend(double semitones) => double.IsFinite(semitones) ? Math.Clamp(semitones, -MostBend, MostBend) : 0;

    /// <summary>The pitch ratio of a bend.</summary>
    /// <param name="semitones">The semitones.</param>
    /// <returns>The ratio.</returns>
    public static double Ratio(double semitones) => semitones == 0 ? 1 : EngineMath.Exp2(semitones / 12);

    /// <summary>How deep the vibrato of a wheel is.</summary>
    /// <param name="wheel">Controller 1, 0 to 127.</param>
    /// <returns>Semitones either way.</returns>
    public static double VibratoDepth(int wheel) => Math.Clamp(wheel, 0, 127) / 127.0 * VibratoCents / 100;

    /// <summary>The bend of a vibrato at a moment.</summary>
    /// <param name="depth">Its depth in semitones.</param>
    /// <param name="phase">Where in its wave it is, 0 to 1.</param>
    /// <returns>Semitones.</returns>
    public static double Vibrato(double depth, double phase) => depth == 0 ? 0 : depth * EngineMath.Sin(2 * Math.PI * phase);

    /// <summary>The gain of pressure on the volume: twice at full pressure.</summary>
    /// <param name="pressure">0 to 127.</param>
    /// <returns>1 to 2.</returns>
    public static double PressureGain(int pressure) => 1 + (Math.Clamp(pressure, 0, 127) / 127.0);

    /// <summary>The bend of pressure on the pitch.</summary>
    /// <param name="pressure">0 to 127.</param>
    /// <returns>Semitones, 0 to <see cref="PressureSemitones"/>.</returns>
    public static double PressureBend(int pressure) => Math.Clamp(pressure, 0, 127) * PressureSemitones / 127;

    /// <summary>The brightness of pressure on the filter, in the values of controller 74.</summary>
    /// <param name="pressure">0 to 127.</param>
    /// <returns>64 (open) down to 1.</returns>
    public static int PressureBrightness(int pressure) => 64 - (Math.Clamp(pressure, 0, 127) / 2);

    /// <summary>The coefficient of a one-pole low pass for that brightness, for a sound without a filter of its own.</summary>
    /// <param name="pressure">0 to 127.</param>
    /// <returns>1 (open) down to nearly 0.</returns>
    public static double PressureLowPass(int pressure)
    {
        double open = PressureBrightness(pressure) / 64.0;
        return open * open;
    }
}
