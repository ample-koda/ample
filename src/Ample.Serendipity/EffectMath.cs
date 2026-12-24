using System.Globalization;

namespace Ample.Serendipity;

/// <summary>
/// The display models of the effect panels (plan/native-studio-gaps.md F4), the same formulas as the web's <c>web/lib/studio-math.js</c>: the response of the eq, the
/// filter and the parametric eq, the transfer curve of the compressor and the distortion, the gain of the duck over a bar, the echo taps of the delay and the tail of
/// the reverb. They are pictures of what the effect does, not the engine.
/// </summary>
public static class EffectMath
{
    /// <summary>The six bands of the parametric eq.</summary>
    public static readonly IReadOnlyList<int> PeqBands = [1, 2, 3, 4, 5, 6];

    private static readonly (string Type, double Hz)[] PeqDefaults = [("lowshelf", 80), ("peak", 250), ("peak", 800), ("peak", 2500), ("peak", 6000), ("highshelf", 12000)];

    /// <summary>The number in a parameter text such as "-12 dB", "4760 Hz" or "50%"; the fallback when there is none (also for an automation).</summary>
    /// <param name="values">The parameters as written.</param>
    /// <param name="name">The parameter.</param>
    /// <param name="fallback">The value without one.</param>
    public static double Number(IReadOnlyDictionary<string, string> values, string name, double fallback)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (!values.TryGetValue(name, out string? text) || text is null) return fallback;
        string t = text.Trim().Trim('"').Trim();
        int end = 0;
        while (end < t.Length && (char.IsDigit(t[end]) || t[end] is '.' or '-' or '+')) end++;
        if (end < t.Length && t[end] == '(') return fallback;
        return double.TryParse(t[..end], NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v) ? v : fallback;
    }

    /// <summary>A value between min and max.</summary>
    public static double Clamp(double value, double min, double max) => Math.Max(min, Math.Min(max, value));

    /// <summary>The place of a value in its range, 0 to 1 (on a log scale when asked and the range is above 0).</summary>
    public static double Normalize(double value, double min, double max, bool log)
    {
        if (!(max > min)) return 0;
        double bounded = Clamp(value, min, max);
        return log && min > 0 ? Math.Log(bounded / min) / Math.Log(max / min) : (bounded - min) / (max - min);
    }

    /// <summary>The value at a place of its range, 0 to 1.</summary>
    public static double Denormalize(double position, double min, double max, bool log)
    {
        double p = Clamp(position, 0, 1);
        return log && min > 0 ? min * Math.Pow(max / min, p) : min + (p * (max - min));
    }

    /// <summary>The output level of the compressor for an input level (dB), as the web's model.</summary>
    public static double CompressorOutput(double inputDb, double thresholdDb, double ratio)
    {
        if (inputDb <= thresholdDb) return inputDb;
        double threshold = Math.Pow(10, thresholdDb / 20), input = Math.Pow(10, inputDb / 20);
        return 20 * Math.Log10(threshold + ((input - threshold) / Math.Max(1, ratio)));
    }

    /// <summary>The magnitude in dB of a biquad (RBJ cookbook) at a frequency: lowpass, highpass, bandpass, notch, peaking, lowshelf or highshelf.</summary>
    public static double BiquadMagnitude(string type, double frequency, double cutoff, double q = 0.7071067811865476, double gainDb = 0, double sampleRate = 48000)
    {
        double w = 2 * Math.PI * Math.Min(frequency, sampleRate / 2) / sampleRate;
        double cw = Math.Cos(w), sw = Math.Sin(w);
        double w0 = 2 * Math.PI * Clamp(cutoff, 1, sampleRate / 2) / sampleRate;
        double c0 = Math.Cos(w0), s0 = Math.Sin(w0), a = s0 / (2 * Math.Max(0.001, q));
        double b0, b1, b2, a0, a1, a2;
        switch (type)
        {
            case "lowpass": b0 = (1 - c0) / 2; b1 = 1 - c0; b2 = b0; a0 = 1 + a; a1 = -2 * c0; a2 = 1 - a; break;
            case "bandpass": b0 = a; b1 = 0; b2 = -a; a0 = 1 + a; a1 = -2 * c0; a2 = 1 - a; break;
            case "notch": b0 = 1; b1 = -2 * c0; b2 = 1; a0 = 1 + a; a1 = -2 * c0; a2 = 1 - a; break;
            case "highpass": b0 = (1 + c0) / 2; b1 = -(1 + c0); b2 = b0; a0 = 1 + a; a1 = -2 * c0; a2 = 1 - a; break;
            default:
                double big = Math.Pow(10, gainDb / 40), alpha = s0 / (2 * Math.Max(0.001, q));
                if (type == "peaking")
                {
                    b0 = 1 + (alpha * big); b1 = -2 * c0; b2 = 1 - (alpha * big); a0 = 1 + (alpha / big); a1 = -2 * c0; a2 = 1 - (alpha / big);
                }
                else
                {
                    double beta = 2 * Math.Sqrt(big) * alpha;
                    if (type == "lowshelf")
                    {
                        b0 = big * (big + 1 - ((big - 1) * c0) + beta); b1 = 2 * big * (big - 1 - ((big + 1) * c0)); b2 = big * (big + 1 - ((big - 1) * c0) - beta);
                        a0 = big + 1 + ((big - 1) * c0) + beta; a1 = -2 * (big - 1 + ((big + 1) * c0)); a2 = big + 1 + ((big - 1) * c0) - beta;
                    }
                    else
                    {
                        b0 = big * (big + 1 + ((big - 1) * c0) + beta); b1 = -2 * big * (big - 1 + ((big + 1) * c0)); b2 = big * (big + 1 + ((big - 1) * c0) - beta);
                        a0 = big + 1 - ((big - 1) * c0) + beta; a1 = 2 * (big - 1 - ((big + 1) * c0)); a2 = big + 1 - ((big - 1) * c0) - beta;
                    }
                }

                break;
        }

        double nr = b0 + (b1 * cw) + (b2 * Math.Cos(2 * w)), ni = (-b1 * sw) - (b2 * Math.Sin(2 * w));
        double dr = a0 + (a1 * cw) + (a2 * Math.Cos(2 * w)), di = (-a1 * sw) - (a2 * Math.Sin(2 * w));
        double magnitude = Math.Sqrt((nr * nr) + (ni * ni)) / Math.Max(1e-12, Math.Sqrt((dr * dr) + (di * di)));
        return 20 * Math.Log10(Math.Max(1e-12, magnitude));
    }

    /// <summary>How many filter passes a slope in dB per octave means (12 is 1, 24 is 2, 36 is 3, 48 is 4).</summary>
    public static int FilterPasses(string? slope) => (slope ?? "12").Trim() switch { "24" => 2, "36" => 3, "48" => 4, _ => 1 };

    /// <summary>The response in dB of the three-band eq at a frequency (a low shelf, a peak between the corners and a high shelf).</summary>
    public static double EqualizerResponse(double frequency, IReadOnlyDictionary<string, string> values, Ample.Audio.Voice.EqPatch? patch = null)
    {
        // an eq 2.0 (with sections) runs as biquads: the curve is the response of the same biquads the engine runs
        if (patch is not null) return Ample.Audio.Voice.PeqResponse.Db(Ample.Audio.Voice.PeqResponse.EqBands(values, patch), frequency) + patch.OutputGainDb;
        double low = Number(values, "low_hz", 250), high = Number(values, "high_hz", 3000);
        if (low <= 0) low = 250;
        if (high <= 0) high = 3000;
        return BiquadMagnitude("lowshelf", frequency, low, 0.7071067811865476, Number(values, "low", 0))
            + BiquadMagnitude("peaking", frequency, Math.Sqrt(low * high), 0.8, Number(values, "mid", 0))
            + BiquadMagnitude("highshelf", frequency, high, 0.7071067811865476, Number(values, "high", 0));
    }

    /// <summary>The response in dB of the filter at a frequency: its type, cutoff and slope.</summary>
    public static double FilterResponse(double frequency, IReadOnlyDictionary<string, string> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        string type = values.TryGetValue("type", out string? t) ? t.Trim().Trim('"') : "lowpass";
        return BiquadMagnitude(type, frequency, Number(values, "cutoff", 1000)) * FilterPasses(values.GetValueOrDefault("slope"));
    }

    /// <summary>One band of the parametric eq (a missing value has the template's default).</summary>
    public static (bool Enabled, string Type, double Hz, double Gain, double Q) BandOf(IReadOnlyDictionary<string, string> values, int index)
    {
        ArgumentNullException.ThrowIfNull(values);
        (string type, double hz) = PeqDefaults[Math.Clamp(index, 1, 6) - 1];
        string Text(string name, string fallback) => values.TryGetValue($"band{index}_{name}", out string? v) ? v.Trim().Trim('"') : fallback;
        return (Text("enabled", "on") != "off", Text("type", type), Number(values, $"band{index}_hz", hz), Number(values, $"band{index}_gain", 0), Number(values, $"band{index}_q", 1));
    }

    /// <summary>True for a band type without a gain (a cut, a notch, a band-pass).</summary>
    public static bool IsCut(string type) => type is "lowcut" or "highcut" or "notch" or "bandpass";

    /// <summary>The response in dB of the bands together at a frequency, worked out with the biquads the engine runs (<see cref="Ample.Audio.Voice.PeqResponse"/>).</summary>
    /// <param name="frequency">The frequency.</param>
    /// <param name="values">The parameters as written.</param>
    /// <param name="patch">The sections of a peq 2.0, or null.</param>
    public static double PeqResponse(double frequency, IReadOnlyDictionary<string, string> values, Ample.Audio.Voice.PeqPatch? patch = null) =>
        Ample.Audio.Voice.PeqResponse.Db(Ample.Audio.Voice.PeqResponse.Bands(values, patch), frequency) + (patch?.OutputGainDb ?? 0);

    /// <summary>The gain (0 to 1) of the duck at a step of the bar (0 to 16) for a pattern of x and dots.</summary>
    public static double DuckGain(double step, string pattern, double depthDb, double releaseSteps)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        int upTo = (int)Math.Max(0, Math.Min(15, Math.Floor(step)));
        int active = upTo < pattern.Length ? pattern.LastIndexOf('x', upTo) : pattern.LastIndexOf('x');
        if (active < 0) return 1;
        double elapsed = step - active;
        if (elapsed < 0 || elapsed > releaseSteps) return 1;
        double minimum = Math.Pow(10, -Clamp(depthDb, 0, 40) / 20);
        return minimum + ((1 - minimum) * Clamp(elapsed / Math.Max(0.001, releaseSteps), 0, 1));
    }

    /// <summary>How many steps of a 16-step bar a release covers at a tempo and meter.</summary>
    public static double ReleaseInSteps(double releaseMs, double tempo, double beatsPerBar, int steps = 16)
    {
        double stepMs = beatsPerBar * 60000 / Math.Max(1, tempo > 0 ? tempo : 120) / Math.Max(1, steps);
        return Math.Max(0, releaseMs) / stepMs;
    }

    /// <summary>The output of the distortion for an input sample (-1 to 1).</summary>
    public static double DistortionSample(double input, double driveDb, string mode)
    {
        double driven = Clamp(input * Math.Pow(10, Clamp(driveDb, 0, 36) / 20), -8, 8);
        return mode == "hard" ? Clamp(driven, -1, 1) : Math.Tanh(driven);
    }

    /// <summary>The level of an echo of the delay (tap 0 is the first).</summary>
    public static double DelayTapGain(double feedbackPercent, int tap) => Math.Pow(Clamp(feedbackPercent, 0, 90) / 100, Math.Max(0, tap));

    /// <summary>The RT60 the reverb panel shows: the <c>room time</c> of a reverb 2.0 when it is written (seconds), else the estimate from size and decay.</summary>
    /// <param name="sizePercent">The size.</param>
    /// <param name="decayPercent">The flat decay.</param>
    /// <param name="roomTime">The value of room.time as written (for example "2.8 s"), or null.</param>
    /// <returns>Seconds.</returns>
    public static double Rt60(double sizePercent, double decayPercent, string? roomTime)
    {
        if (roomTime is not null && Number(new Dictionary<string, string> { ["t"] = roomTime }, "t", double.NaN) is double t && !double.IsNaN(t)) return Math.Clamp(t, 0.1, 20);
        return EstimatedRt60(sizePercent, decayPercent);
    }

    /// <summary>
    /// The T60 of the measured reverb (<c>room { model nectar }</c>) as a room time ("2.58 s"), from the written <c>nectar.decay</c> and <c>nectar.size</c> or
    /// their defaults; null when the reverb is not that model.
    /// </summary>
    /// <param name="sections">The written section options (path to value).</param>
    /// <returns>The time or null.</returns>
    public static string? NectarRoomTime(IReadOnlyDictionary<string, string> sections)
    {
        ArgumentNullException.ThrowIfNull(sections);
        if (sections.GetValueOrDefault("room.model")?.Trim().Trim('"') != "nectar") return null;
        Ample.Audio.Voice.NectarKnobs defaults = new();
        double Knob(string name, double fallback) => sections.TryGetValue("nectar." + name, out string? text) && SectionRows.Number(text) is double v ? Math.Clamp(v, 0, 1) : fallback;
        double seconds = Ample.Audio.Engine.NectarReverb.Seconds(Knob("decay", defaults.Decay), Knob("size", defaults.Size));
        return seconds.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + " s";
    }

    /// <summary>
    /// The low-frequency T60 of Freeverb (<c>room { model freeverb }</c>) as a room time ("1.24 s"): the time the combs (mean length 1380.5 samples at
    /// 44.1 kHz) take to fall by 60 dB at their feedback 0.7 + 0.28 x room-size (the stk flavour starts at 0.75); damping only shortens the highs. Null when the
    /// reverb is not that model.
    /// </summary>
    /// <param name="sections">The written section options (path to value).</param>
    /// <returns>The time or null.</returns>
    public static string? FreeverbRoomTime(IReadOnlyDictionary<string, string> sections)
    {
        ArgumentNullException.ThrowIfNull(sections);
        if (sections.GetValueOrDefault("room.model")?.Trim().Trim('"') != "freeverb") return null;
        double room = sections.TryGetValue("freeverb.room-size", out string? text) && SectionRows.Number(text) is double v
            ? Math.Clamp(v, 0, 1)
            : sections.GetValueOrDefault("freeverb.flavour")?.Trim().Trim('"') == "stk"
                ? Ample.Audio.Voice.FreeverbKnobs.StkRoomSize
                : new Ample.Audio.Voice.FreeverbKnobs().RoomSize;
        return FreeverbSeconds(room).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + " s";
    }

    /// <summary>The low-frequency T60 of Freeverb in seconds at a room-size knob (0..1).</summary>
    /// <param name="roomSize">The knob.</param>
    /// <returns>Seconds.</returns>
    public static double FreeverbSeconds(double roomSize)
    {
        double feedback = 0.7 + (0.28 * Math.Clamp(roomSize, 0, 1));
        return 3 * (1380.5 / 44100) / -Math.Log10(feedback);
    }

    /// <summary>An estimate of the reverb's RT60 in seconds from its size and decay.</summary>
    public static double EstimatedRt60(double sizePercent, double decayPercent) =>
        Math.Max(0.1, 0.2 + (Clamp(sizePercent, 1, 100) / 100 * 2.8)) * (0.2 + (Clamp(decayPercent, 0, 95) / 95 * 2.8));

    /// <summary>
    /// The sentence under the delay, as the web's <c>delayTimingText</c>: the time that is really used, its length in quarter notes, and whether Sync decides (a note
    /// value 1/N, t for a triplet) and Time is not used.
    /// </summary>
    public static string DelayTiming(double milliseconds, string? sync, double tempo)
    {
        string s = (sync ?? "off").Trim().Trim('"');
        double bpm = tempo > 0 ? tempo : 120;
        double beatMs = 60000 / Math.Max(1, bpm);
        string value = s.EndsWith(" step", StringComparison.Ordinal) ? s[..^" step".Length] : s;   // how it follows a tempo change says nothing about its length
        bool triplet = value.EndsWith('t');
        string fraction = triplet ? value[..^1] : value;
        double? quarters = fraction.StartsWith("1/", StringComparison.Ordinal)
            && int.TryParse(fraction[2..], NumberStyles.None, CultureInfo.InvariantCulture, out int under) && under >= 1
            ? 4.0 / under * (triplet ? 2.0 / 3 : 1)
            : null;
        double ms = quarters is { } q ? q * beatMs : Math.Max(0, milliseconds);
        double shown = Math.Round((quarters ?? (ms / beatMs)) * 100) / 100;
        string notes = string.Create(CultureInfo.InvariantCulture, $"{shown:0.##} quarter note{(shown == 1 ? string.Empty : "s")}");
        string text = string.Create(CultureInfo.InvariantCulture, $"{Math.Round(ms):0} ms · {notes} at {bpm:0.##} BPM");
        return quarters is null ? text : text + $" · Sync {s} decides, Time is not used";
    }
}
