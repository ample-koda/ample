using Ample.Audio.Engine;

namespace Ample.Audio.Voice;

/// <summary>
/// A DAHDSR envelope (plan instrument-depth M4; the amp envelope of the voice engine core): delay, attack, hold, decay, sustain and release, a curve per segment with
/// a tension, velocity to amount and to attack time, key scaling of the times, and how a retrigger starts (from zero, from the level it is at, or not at all).
/// </summary>
/// <param name="Delay">Delay in ms.</param>
/// <param name="Attack">Attack in ms.</param>
/// <param name="Hold">Hold in ms.</param>
/// <param name="Decay">Decay in ms.</param>
/// <param name="Sustain">Sustain level, 0..1.</param>
/// <param name="Release">Release in ms.</param>
/// <param name="AttackCurve">linear, exponential, logarithmic or s-curve.</param>
/// <param name="DecayCurve">The curve of the decay.</param>
/// <param name="ReleaseCurve">The curve of the release.</param>
/// <param name="Tension">How strong a curve bends, 0..1 (0.5 is the usual).</param>
/// <param name="Retrigger">zero, current or legato (no new start while a note is held).</param>
/// <param name="VelocityAmount">How much a soft note lowers the peak, 0..1 (0: every note reaches 1).</param>
/// <param name="VelocityAttack">How much a hard note shortens the attack, 0..1.</param>
/// <param name="KeyScaling">How much the times shorten per octave above middle C (and lengthen below), 0..1.</param>
/// <param name="Start">The level the attack starts from, 0..1 of the peak (ampeg_start of an SFZ region); a retrigger from the current level starts from the higher one.</param>
/// <param name="NoteEnd">release (the release stage as written) or nectar (the nectar note end: a linear fade over the release time, plus a tail of
/// <see cref="NectarTailShare"/> that falls by e^(-t / <see cref="NectarTailMs"/> ms)).</param>
/// <param name="VelocityCurve">linear (the velocity as it is) or nectar (the nectar curve: (e^(3.072 v) - 1) / (e^3.072 - 1), v = velocity / 127).</param>
public sealed record EnvelopeSpec(
    double Delay = 0,
    double Attack = 2,
    double Hold = 0,
    double Decay = 200,
    double Sustain = 1,
    double Release = 50,
    string AttackCurve = "linear",
    string DecayCurve = "exponential",
    string ReleaseCurve = "exponential",
    double Tension = 0.5,
    string Retrigger = "zero",
    double VelocityAmount = 0,
    double VelocityAttack = 0,
    double KeyScaling = 0,
    double Start = 0,
    string VelocityCurve = "linear",
    string NoteEnd = "release")
{
    /// <summary>The share of the nectar slow note-end tail (it is -40 dB at about 85 ms).</summary>
    public const double NectarTailShare = 0.0485;

    /// <summary>The time constant of the nectar note-end tail in ms (-3.7 dB per 22.9 ms).</summary>
    public const double NectarTailMs = 53.8;

    /// <summary>How long the nectar note-end tail is rendered, in ms (it is about -70 dB then).</summary>
    public const double NectarTailLengthMs = 250;

    /// <summary>The note ends.</summary>
    public static readonly IReadOnlyList<string> NoteEnds = ["release", "nectar"];

    /// <summary>The velocity curves.</summary>
    public static readonly IReadOnlyList<string> VelocityCurves = ["linear", "nectar"];

    /// <summary>the nectar velocity curve: (e^(3.072 v) - 1) / (e^3.072 - 1), v 0..1.</summary>
    /// <param name="v">The velocity, 0..1.</param>
    /// <returns>The gain, 0..1.</returns>
    public static double NectarVelocity(double v) => (EngineMath.Exp(3.072 * v) - 1) / (EngineMath.Exp(3.072) - 1);

    // the same for every velocity of a key: the level of a voice asks for it at each sample
    private static readonly double[] NectarVelocities = [.. Enumerable.Range(0, 128).Select(v => NectarVelocity(v / 127.0))];

    internal static double NectarVelocity(int velocity) => NectarVelocities[velocity];

    /// <summary>the nectar volume curve: (11^v - 1) / 10, v 0..1.</summary>
    /// <param name="v">The volume, 0..1.</param>
    /// <returns>The gain, 0..1.</returns>
    public static double NectarVolume(double v) => (EngineMath.Exp(EngineMath.LogOf11 * v) - 1) / 10;

    /// <summary>The curves of a segment.</summary>
    public static readonly IReadOnlyList<string> Curves = ["linear", "exponential", "logarithmic", "s-curve"];

    /// <summary>The ways a retrigger starts.</summary>
    public static readonly IReadOnlyList<string> Retriggers = ["zero", "current", "legato"];
}

/// <summary>
/// The level of an envelope at any frame, in closed form (no state per sample, so every frame of a take can be asked on its own and the JavaScript twin
/// <c>envelopeLevel</c> in web/lib/voice-core.mjs gives the same number). Exponentials come from <see cref="EngineMath"/>, the same on every machine.
/// </summary>
public static class Envelope
{
    /// <summary>The shape of a curve at t in 0..1: 0 at 0, 1 at 1.</summary>
    /// <param name="curve">The curve.</param>
    /// <param name="t">Where, 0..1.</param>
    /// <param name="tension">How strong it bends, 0..1.</param>
    /// <returns>The shape.</returns>
    public static double Shape(string curve, double t, double tension)
    {
        t = Math.Clamp(t, 0, 1);
        double k = 1 + (9 * Math.Clamp(tension, 0, 1));   // 1 (gentle) to 10 (sharp)
        return curve switch
        {
            "exponential" => (1 - EngineMath.Exp(-k * t)) / (1 - Ends(k).Down),   // fast first, then slower
            "logarithmic" => (EngineMath.Exp(k * t) - 1) / (Ends(k).Up - 1),     // slow first, then faster
            "s-curve" => t * t * (3 - (2 * t)),
            _ => t,
        };
    }

    // e^-k and e^k of the last tension on this thread: an envelope asks for them at every sample, and its tension does not change
    [ThreadStatic]
    private static (double K, double Down, double Up) ends;

    private static (double K, double Down, double Up) Ends(double k)
    {
        if (ends.K != k) ends = (k, EngineMath.Exp(-k), EngineMath.Exp(k));   // k is at least 1, so the first one is always worked out
        return ends;
    }

    /// <summary>The frames after the gate closes from which the level is exactly 0.</summary>
    /// <param name="e">The envelope.</param>
    /// <param name="note">The note (key scaling).</param>
    /// <param name="sampleRate">The sample rate.</param>
    /// <returns>The frames, or null for a note end with a tail that never is 0.</returns>
    internal static long? SilentAfter(EnvelopeSpec e, int note, int sampleRate) =>
        e.NoteEnd == "nectar" ? null : (long)Math.Ceiling(Frames(e.Release * KeyFactor(e, note), sampleRate));

    /// <summary>The time factor of a note: shorter above middle C and longer below, by <see cref="EnvelopeSpec.KeyScaling"/> per octave.</summary>
    private static double KeyFactor(EnvelopeSpec e, int note) => e.KeyScaling == 0 ? 1 : EngineMath.Exp2(-e.KeyScaling * (note - 60) / 12.0);

    /// <summary>The level at <paramref name="frame"/> frames after the gate opened, with the gate closing at <paramref name="gateOff"/> (frames after the start).</summary>
    /// <param name="e">The envelope.</param>
    /// <param name="frame">Frames since the gate opened.</param>
    /// <param name="gateOff">Frames since the gate opened at which it closes (long.MaxValue while held).</param>
    /// <param name="sampleRate">The sample rate.</param>
    /// <param name="velocity">The velocity, 1..127.</param>
    /// <param name="note">The note (key scaling).</param>
    /// <param name="startLevel">The level it starts from (0, or the level at a retrigger from the current level).</param>
    /// <returns>The level, 0..1.</returns>
    public static double Level(EnvelopeSpec e, long frame, long gateOff, int sampleRate, int velocity = 127, int note = 60, double startLevel = 0)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (frame < 0) return startLevel;
        if (frame >= gateOff)
        {
            double at = Level(e, gateOff, long.MaxValue, sampleRate, velocity, note, startLevel);
            double release = Frames(e.Release * KeyFactor(e, note), sampleRate);
            if (e.NoteEnd == "nectar")
            {
                double t = frame - gateOff, fade = release <= 0 ? 0 : Math.Max(0, 1 - (t / release));
                return at * (((1 - EnvelopeSpec.NectarTailShare) * fade) + (EnvelopeSpec.NectarTailShare * EngineMath.Exp(-t * 1000 / (EnvelopeSpec.NectarTailMs * sampleRate))));
            }

            return release <= 0 ? 0 : at * (1 - Shape(e.ReleaseCurve, (frame - gateOff) / release, e.Tension));
        }

        int struck = Math.Clamp(velocity, 1, 127);
        double keys = KeyFactor(e, note), v = e.VelocityCurve == "nectar" ? EnvelopeSpec.NectarVelocity(struck) : struck / 127.0;
        double peak = 1 - (Math.Clamp(e.VelocityAmount, 0, 1) * (1 - v));
        double delay = Frames(e.Delay * keys, sampleRate);
        double attack = Frames(e.Attack * keys * (1 - (Math.Clamp(e.VelocityAttack, 0, 1) * v * 0.9)), sampleRate);
        double hold = Frames(e.Hold * keys, sampleRate), decay = Frames(e.Decay * keys, sampleRate);
        double sustain = Math.Clamp(e.Sustain, 0, 1) * peak;
        double f = frame;
        if (f < delay) return startLevel;
        f -= delay;
        double from = Math.Max(startLevel, Math.Clamp(e.Start, 0, 1) * peak);
        if (f < attack) return from + ((peak - from) * Shape(e.AttackCurve, f / attack, e.Tension));
        f -= attack;
        if (f < hold) return peak;
        f -= hold;
        if (f < decay) return peak - ((peak - sustain) * Shape(e.DecayCurve, f / decay, e.Tension));
        return sustain;
    }

    private static double Frames(double ms, int sampleRate) => Math.Max(0, ms) * sampleRate / 1000.0;
}
