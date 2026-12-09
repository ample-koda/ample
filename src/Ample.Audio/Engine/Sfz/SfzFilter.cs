using System.Globalization;
using Ample.Audio.Voice;

namespace Ample.Audio.Engine.Sfz;

/// <summary>
/// The filter of an SFZ region on the filters of the voice engine (plan instrument-depth ID03, the SFZ path): one mapping of the SFZ filter opcodes
/// (<c>fil_type</c>, <c>cutoff</c>, <c>resonance</c>, <c>fil_gain</c>, <c>fil_keytrack</c>, <c>fil_keycenter</c>, <c>fil_veltrack</c>, <c>fileg_depth</c>) to a
/// <see cref="FilterSpec"/>. Nothing plays it yet: the SFZ path of <c>sampler</c> 1.x keeps its own low-pass so no song changes; the switch comes with
/// ID11 (SFZ on the new filter and envelopes, <c>sampler</c> 2.0).
/// </summary>
public static class SfzFilter
{
    // fil_type -> (type, slope); the _sv forms are the state-variable versions of the same response
    private static readonly Dictionary<string, (string Type, int Slope)> Types = new(StringComparer.OrdinalIgnoreCase)
    {
        ["lpf_1p"] = ("lowpass", 6),
        ["hpf_1p"] = ("highpass", 6),
        ["bpf_1p"] = ("bandpass", 12),
        ["brf_1p"] = ("notch", 12),
        ["apf_1p"] = ("allpass", 6),
        ["lpf_2p"] = ("lowpass", 12),
        ["hpf_2p"] = ("highpass", 12),
        ["bpf_2p"] = ("bandpass", 12),
        ["brf_2p"] = ("notch", 12),
        ["lpf_2p_sv"] = ("lowpass", 12),
        ["hpf_2p_sv"] = ("highpass", 12),
        ["bpf_2p_sv"] = ("bandpass", 12),
        ["brf_2p_sv"] = ("notch", 12),
        ["lpf_4p"] = ("lowpass", 24),
        ["hpf_4p"] = ("highpass", 24),
        ["lpf_6p"] = ("lowpass", 36),
        ["hpf_6p"] = ("highpass", 36),
        ["pkf_2p"] = ("peak", 12),
        ["peq"] = ("peak", 12),
        ["lsh"] = ("lowshelf", 12),
        ["hsh"] = ("highshelf", 12),
        ["comb"] = ("comb+", 12),
    };

    /// <summary>The filter of a region, or null when it has no <c>cutoff</c>; what cannot be mapped goes to <paramref name="warnings"/>.</summary>
    /// <param name="opcodes">The opcodes of the region (with its group and global ones).</param>
    /// <param name="warnings">The warnings.</param>
    /// <returns>The filter, or null.</returns>
    public static FilterSpec? SpecOf(IReadOnlyDictionary<string, string> opcodes, List<string> warnings) => SpecOf(opcodes, warnings, 1);

    /// <summary>The filter 1 (<c>cutoff</c>, <c>fil_type</c>, ...) or the second filter of a region (<c>cutoff2</c>, <c>fil2_type</c>,
    /// <c>resonance2</c>, <c>fil2_keytrack</c> ...); only the first has <c>fileg_depth</c>.</summary>
    /// <param name="opcodes">The opcodes of the region.</param>
    /// <param name="warnings">The warnings.</param>
    /// <param name="which">1 or 2.</param>
    /// <returns>The filter, or null.</returns>
    public static FilterSpec? SpecOf(IReadOnlyDictionary<string, string> opcodes, List<string> warnings, int which)
    {
        string two = which == 2 ? "2" : string.Empty, fil = which == 2 ? "fil2_" : "fil_";
        ArgumentNullException.ThrowIfNull(opcodes);
        ArgumentNullException.ThrowIfNull(warnings);
        double? Number(string name) => opcodes.TryGetValue(name, out string? text)
            && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value) ? value : null;

        if (Number("cutoff" + two) is not double cutoff || cutoff <= 0) return null;
        string filType = opcodes.GetValueOrDefault(fil + "type", "lpf_2p");
        if (!Types.TryGetValue(filType, out (string Type, int Slope) shape))
        {
            warnings.Add($"{fil}type '{filType}' has no filter of the voice engine; no filter is applied.");
            return null;
        }

        // resonance: the peak at the cutoff in dB; the last stage of the clean filter has a peak of 1/k with k = 2 - 1.98 * resonance
        double resonanceDb = Math.Clamp(Number("resonance" + two) ?? 0, 0, 40);
        double resonance = PeakResonance(resonanceDb);

        // fil_keytrack: cents per key (100 follows the key); the voice filter tracks from key 60, so another fil_keycenter moves the written cutoff
        double keytrack = Number(fil + "keytrack") ?? 0;
        double keycenter = Number(fil + "keycenter") ?? 60;
        if (keytrack < 0 || keytrack > 1200) warnings.Add($"{fil}keytrack {keytrack} is outside 0 to 1200 cents; it is clamped.");
        keytrack = Math.Clamp(keytrack, 0, 1200);
        double tracking = Math.Min(keytrack, 100);   // the voice filter follows at most an octave per octave
        if (keytrack > 100) warnings.Add($"{fil}keytrack {keytrack} follows faster than the key; the voice filter follows at most 100 cents per key.");
        cutoff *= EngineMath.Exp2((60 - keycenter) * tracking / 1200);

        // fil_veltrack and fileg_depth: cents at full velocity and at the envelope's top; the voice filter moves up to four octaves (4800 cents) at 100 %
        double veltrack = Number(fil + "veltrack") ?? 0;
        if (veltrack < 0) warnings.Add($"{fil}veltrack {veltrack} closes the filter with velocity; the voice filter only opens it, so it is left out.");
        double depth = which == 1 ? Number("fileg_depth") ?? 0 : 0;
        return new FilterSpec(
            Type: shape.Type,
            Model: "clean",
            Slope: shape.Slope,
            Cutoff: cutoff,
            Resonance: resonance,
            GainDb: Math.Clamp(Number(fil + "gain") ?? 0, -24, 24),
            KeyTracking: tracking,
            Velocity: Math.Clamp(veltrack / 48, 0, 100),
            EnvelopeAmount: Math.Clamp(depth / 48, -100, 100));
    }

    /// <summary>
    /// The band <c>eqN_*</c> (N 1 to 3) of a region on a peak or shelf filter of the voice engine, or null when its gain is 0: <c>eqN_freq</c> (Hz; 50, 500 and 5000 when not
    /// written), <c>eqN_bw</c> (octaves, default 1), <c>eqN_gain</c> (dB) and <c>eqN_type</c> (peak, lshelf or hshelf). The bandwidth sets the resonance so the peak is as wide as written.
    /// </summary>
    /// <param name="opcodes">The opcodes of the region.</param>
    /// <param name="n">The band, 1 to 3.</param>
    /// <param name="warnings">The warnings.</param>
    /// <param name="modulated">Whether an LFO or envelope moves the band: it then exists even at a gain of 0.</param>
    /// <returns>The filter, or null.</returns>
    public static FilterSpec? EqOf(IReadOnlyDictionary<string, string> opcodes, int n, List<string> warnings, bool modulated = false)
    {
        ArgumentNullException.ThrowIfNull(opcodes);
        ArgumentNullException.ThrowIfNull(warnings);
        double? Number(string name) => opcodes.TryGetValue(name, out string? text)
            && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value) ? value : null;
        string p = $"eq{n}_";
        double gain = Math.Clamp(Number(p + "gain") ?? 0, -24, 24);
        if (gain == 0 && !modulated) return null;
        string kind = opcodes.GetValueOrDefault(p + "type", "peak").ToLowerInvariant();
        string? type = kind switch { "peak" => "peak", "lshelf" => "lowshelf", "hshelf" => "highshelf", _ => null };
        if (type is null)
        {
            warnings.Add($"{p}type '{kind}' is not peak, lshelf or hshelf; the band is left out.");
            return null;
        }

        double freq = Math.Clamp(Number(p + "freq") ?? new[] { 50.0, 500, 5000 }[n - 1], 20, 20000);
        double bw = Math.Clamp(Number(p + "bw") ?? 1, 0.001, 4);
        return new FilterSpec(Type: type, Model: "clean", Slope: 12, Cutoff: freq, Resonance: BandResonance(bw), GainDb: gain);
    }

    /// <summary>The resonance (percent) of a band that is <paramref name="bw"/> octaves wide: 1/Q of the band is (2^bw - 1) / sqrt(2^bw).</summary>
    /// <param name="bw">The width in octaves.</param>
    /// <returns>The resonance, 0..100.</returns>
    public static double BandResonance(double bw)
    {
        double octave = EngineMath.Exp2(Math.Clamp(bw, 0.001, 4));
        return Math.Clamp((2 - ((octave - 1) / Math.Sqrt(octave))) / 1.98 * 100, 0, 100);
    }

    /// <summary>The peak in dB (0 to 40) that gives a resonance of <paramref name="resonance"/> percent: the inverse of <see cref="PeakResonance"/>.</summary>
    /// <param name="resonance">The resonance, 0..100.</param>
    /// <returns>The peak in dB.</returns>
    public static double ResonanceDb(double resonance) => Math.Clamp(-8.685889638065035 * EngineMath.Log(Math.Max(1e-9, 2 - (0.0198 * Math.Clamp(resonance, 0, 100)))), 0, 40);

    /// <summary>The width in octaves (0.001 to 4) of the band that gives a resonance of <paramref name="resonance"/> percent: the inverse of <see cref="BandResonance"/>.</summary>
    /// <param name="resonance">The resonance, 0..100.</param>
    /// <returns>The width.</returns>
    public static double ResonanceBandwidth(double resonance)
    {
        double k = 2 - (0.0198 * Math.Clamp(resonance, 0, 100));
        double t = (k + Math.Sqrt((k * k) + 4)) / 2;   // t = sqrt(2^bw), k = t - 1/t
        return Math.Clamp(2 * EngineMath.Log(t) * 1.4426950408889634, 0.001, 4);
    }

    /// <summary>The resonance (percent) of a filter whose peak at the cutoff is <paramref name="db"/> dB.</summary>
    /// <param name="db">The peak in dB, 0 to 40.</param>
    /// <returns>The resonance, 0..100.</returns>
    public static double PeakResonance(double db) => Math.Clamp((2 - EngineMath.Exp10(-Math.Clamp(db, 0, 40) / 20)) / 1.98 * 100, 0, 100);
}
