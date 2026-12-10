using Ample.Audio.Voice;

namespace Ample.Audio.Engine.Sfz;

/// <summary>
/// A controller that moves one value of an envelope of a region (<c>ampeg_attack_oncc5</c>, <c>eg01_time2_oncc1</c>). An envelope reads its times and levels when a note starts, so the
/// controller is read once, at the first frame of the note: its value goes through the step and the curve of the opcode and is added, times its amount, to the value of the
/// envelope. A smoothing of the opcode (<c>_smoothccN</c>) smooths the controller before that frame, so a controller that moved just before the note counts as partly moved.
/// </summary>
/// <param name="Slot">0 for the amplifier envelope of the region, 1 to 8 for the envelope slot of the voice (1 the filter envelope, 2 the pitch envelope, 3 to 8 an egNN).</param>
/// <param name="Field">delay, attack, hold, decay, sustain or release of an ADSR; timeM or levelM (M the point) of an egNN.</param>
/// <param name="Source">The controller, its amount (milliseconds for a time, 0..1 for a sustain or a level), its curve and its step.</param>
public sealed record EnvMove(int Slot, string Field, ModSlot Source)
{
    /// <summary>The ADSR fields a controller can move.</summary>
    public static readonly IReadOnlyList<string> AdsrFields = ["delay", "attack", "hold", "decay", "sustain", "release", "start"];

    /// <summary>The number the velocity of the note has as a controller of a move (the <c>vel2</c> opcodes, 0..1 at velocity 0..127).</summary>
    public const int VelocityController = 128;

    /// <summary>Gets what the controller adds, at a value of the controller 0..1.</summary>
    /// <param name="value">The controller, 0..1.</param>
    /// <returns>The offset in the unit of the field.</returns>
    public double Offset(double value) => ModMatrix.ShapedValue(Source, value) * Source.Amount;

    /// <summary>The amplifier envelope of a note: the one of the region, moved by the controllers at the start of the note.</summary>
    /// <param name="spec">The envelope of the region.</param>
    /// <param name="moves">The moves of the region.</param>
    /// <param name="cc">The controller value 0..1 at the start of the note, by number and smoothing in ms.</param>
    /// <returns>The envelope.</returns>
    public static EnvelopeSpec Adjust(EnvelopeSpec spec, IReadOnlyList<EnvMove> moves, Func<int, double, double> cc)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(moves);
        ArgumentNullException.ThrowIfNull(cc);
        return Adsr(spec, 0, moves, cc);
    }

    /// <summary>The voice of a note: its envelopes moved by the controllers at the start of the note.</summary>
    /// <param name="spec">The voice of the region.</param>
    /// <param name="moves">The moves of the region.</param>
    /// <param name="cc">The controller value 0..1 at the start of the note, by number and smoothing in ms.</param>
    /// <returns>The voice, or <paramref name="spec"/> itself when no move reaches one of its envelopes.</returns>
    public static SamplerVoiceSpec Adjust(SamplerVoiceSpec spec, IReadOnlyList<EnvMove> moves, Func<int, double, double> cc)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(moves);
        ArgumentNullException.ThrowIfNull(cc);
        if (!moves.Any(m => m.Slot >= 1)) return spec;
        EnvDef?[] envs = [.. spec.Envs];
        for (int k = 0; k < envs.Length; k++)
        {
            if (envs[k] is not { } def || !moves.Any(m => m.Slot == k + 1)) continue;
            envs[k] = def.Adsr is { } adsr ? def with { Adsr = Adsr(adsr, k + 1, moves, cc) } : def with { Multi = Multi(def.Multi!, def.Bipolar, k + 1, moves, cc) };
        }

        return spec with { Envs = envs };
    }

    private static EnvelopeSpec Adsr(EnvelopeSpec spec, int slot, IReadOnlyList<EnvMove> moves, Func<int, double, double> cc)
    {
        double Moved(string field, double current)
        {
            double sum = current;
            foreach (EnvMove m in moves)
            {
                if (m.Slot == slot && m.Field == field) sum += m.Offset(cc(CcOf(m), m.Source.SmoothMs));
            }

            return field is "sustain" or "start" ? Math.Clamp(sum, 0, 1) : Math.Clamp(sum, field == "release" ? 1 : 0, 100000);
        }

        return spec with
        {
            Delay = Moved("delay", spec.Delay),
            Attack = Moved("attack", spec.Attack),
            Hold = Moved("hold", spec.Hold),
            Decay = Moved("decay", spec.Decay),
            Sustain = Moved("sustain", spec.Sustain),
            Release = Moved("release", spec.Release),
            Start = Moved("start", spec.Start),
        };
    }

    private static MultiEnvelopeSpec Multi(MultiEnvelopeSpec spec, bool bipolar, int slot, IReadOnlyList<EnvMove> moves, Func<int, double, double> cc)
    {
        List<EnvelopePoint> points = [];
        for (int i = 0; i < spec.Points.Count; i++)
        {
            double ms = spec.Points[i].Ms, level = spec.Points[i].Level;
            foreach (EnvMove m in moves)
            {
                if (m.Slot != slot) continue;
                if (m.Field == $"time{i}") ms += m.Offset(cc(CcOf(m), m.Source.SmoothMs));
                else if (m.Field == $"level{i}") level += m.Offset(cc(CcOf(m), m.Source.SmoothMs)) * (bipolar ? 0.5 : 1);
            }

            points.Add(spec.Points[i] with { Ms = Math.Clamp(ms, 0, 100000), Level = Math.Clamp(level, 0, 1) });
        }

        return spec with { Points = points };
    }

    private static int CcOf(EnvMove m) => int.Parse(m.Source.Source[2..], System.Globalization.CultureInfo.InvariantCulture);
}
