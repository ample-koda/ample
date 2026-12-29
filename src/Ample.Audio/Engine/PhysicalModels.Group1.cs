using Ample.Audio.Stk;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>
/// Group 1 of the physical models: the winds, the bowed string and the plucked strings of STK. An option changes the STK instrument only
/// when it is written with a value other than its default, so the defaults are the instrument as STK builds it.
/// </summary>
internal static partial class PhysicalModels
{
    /// <summary>The defaults of the group 1 options that are the same for every model that reads them: the template's defaults, as numbers.</summary>
    internal static readonly IReadOnlyDictionary<string, double> OptionDefaults = new Dictionary<string, double>
    {
        ["jet"] = 50,
        ["jet-reflection"] = 50,
        ["end-reflection"] = 50,
        ["breath-sustain"] = 80,
        ["aperture"] = 50,
        ["blow-position"] = 20,
        ["lip"] = 50,
        ["slide"] = 50,
        ["softness"] = 50,
        ["tonehole"] = 100,
        ["vent"] = 0,
        ["fipple-pitch"] = 50,
        ["fipple-gain"] = 50,
        ["blow-pitch"] = 50,
        ["bow-pressure"] = 50,
        ["bow-position"] = 12.7236,
        ["pickup"] = 40,
        ["sustain"] = 83.3,
        ["body"] = 50,
        ["detune"] = 5,
        ["coupling"] = 66.7,
        ["breath-cutoff"] = 500,
    };

    static partial void AddGroup1(Dictionary<string, PhysicalModel> models)
    {
        void Add(string name, Func<Func<string, string>, int, StkRandom, IStkInstrument> make) =>
            models.Add(name, new PhysicalModel(name, (text, rate, random) => WithExact(make(text, rate, random), ExactOf(text))));
        Add("flute", (text, rate, random) =>
        {
            StkFlute f = new(rate, random);
            // with a preset every written value is applied, its default and 0 ms too (it sets the preset's value back); without one a written default
            // leaves the flute as STK builds it, as in ample 1 and 2
            bool all = FlutePreset(text("preset"), f, rate, text(HighNotes.Parameter) != HighNotes.Legacy);
            Jet(text, f, all);                                                                       // jet delay 0.08 + 0.48 x value (0.32)
            Cc(text, "jet-reflection", OptionDefaults["jet-reflection"], f.SetJetReflection, all);  // STK 0.5
            Cc(text, "end-reflection", OptionDefaults["end-reflection"], f.SetEndReflection, all);  // STK 0.5
            Cc(text, "breath-sustain", OptionDefaults["breath-sustain"], f.SetBreathSustain, all);  // STK 0.8
            if (text("legato") == "on") f.Legato = true;
            if (text("legato") == "off") f.Legato = false;
            if (MsOf(text, "glide", rate, all) is { } glide) f.GlideSamples = glide;
            if (MsOf(text, "breath-attack", rate, all) is { } attack) f.AttackSamples = attack;
            if (MsOf(text, "noise-delay", rate, all) is { } delay) f.NoiseDelaySamples = delay;
            if (MsOf(text, "noise-fade", rate, all, 2000) is { } fade) f.NoiseFadeSamples = fade;
            Cc(text, "noise", 37.5, v => f.ControlChange(4, v * 128), all);      // noise gain 0.4 x value (0.15)
            Cc(text, "vibrato", 12.5, v => f.ControlChange(1, v * 128), all);    // vibrato gain 0.4 x value (0.05)
            Hz(text, "vibrato-rate", 5.925, f.SetVibratoFrequency, all: all);
            return f;
        });
        Add("saxofony", (text, rate, random) =>
        {
            StkSaxofony s = new(rate, random);
            Cc(text, "reed", 50, v => s.ControlChange(2, v * 128));             // reed slope 0.1 + 0.4 x value (0.3)
            Cc(text, "aperture", OptionDefaults["aperture"], v => s.ControlChange(26, v * 128));         // reed offset 0.4 + 0.6 x value (0.7)
            Cc(text, "blow-position", OptionDefaults["blow-position"], v => s.ControlChange(11, v * 128));    // where on the bore the reed sits (0.2)
            Cc(text, "noise", 50, v => s.ControlChange(4, v * 128));             // noise gain 0.4 x value (0.2)
            Cc(text, "vibrato", 20, v => s.ControlChange(1, v * 128));           // vibrato gain 0.5 x value (0.1)
            Hz(text, "vibrato-rate", 5.735, s.SetVibratoFrequency);
            return s;
        });
        Add("brass", (text, rate, random) =>
        {
            StkBrass b = new(rate);
            Cc(text, "vibrato", 0, v => b.ControlChange(1, v * 128));            // vibrato gain 0.4 x value (0)
            Hz(text, "vibrato-rate", 6.137, b.SetVibratoFrequency);
            List<(int Number, double Value)> each = [];
            Cc(text, "lip", OptionDefaults["lip"], v => each.Add((2, v * 128)));                    // lip frequency x 4^(2 x value - 1)
            Cc(text, "slide", OptionDefaults["slide"], v => each.Add((4, v * 128)));                  // slide length x (0.5 + value)
            return each.Count == 0 ? b : new EachNote(b, [.. each]);
        });
        Add("recorder", (text, rate, random) =>
        {
            StkRecorder r = new(rate, random);
            Cc(text, "softness", OptionDefaults["softness"], v => r.ControlChange(2, v * 128));          // psi 2 x value (1)
            Cc(text, "noise", 20, v => r.ControlChange(4, v * 128));             // noise gain = value (0.2)
            Cc(text, "vibrato", 0, v => r.ControlChange(1, v * 128));            // vibrato gain 0.4 x value (0)
            Hz(text, "vibrato-rate", 4, r.SetVibratoFrequency);
            Hz(text, "breath-cutoff", OptionDefaults["breath-cutoff"], r.SetBreathCutoff, 2000);
            return r;
        });
        Add("blowbotl", (text, rate, random) =>
        {
            StkBlowBotl b = new(rate, random);
            Cc(text, "noise", 200 / 3.0, v => b.ControlChange(4, v * 128));      // noise gain 30 x value (20)
            Cc(text, "vibrato", 0, v => b.ControlChange(1, v * 128));            // vibrato gain 0.4 x value (0)
            Hz(text, "vibrato-rate", 5.925, b.SetVibratoFrequency);
            return b;
        });
        Add("blowhole", (text, rate, random) =>
        {
            StkBlowHole b = new(rate, random);
            Cc(text, "reed", 14 / 0.26, v => b.ControlChange(2, v * 128));       // reed slope -0.44 + 0.26 x value (-0.3)
            Cc(text, "noise", 50, v => b.ControlChange(4, v * 128));             // noise gain 0.4 x value (0.2)
            Cc(text, "tonehole", OptionDefaults["tonehole"], v => b.ControlChange(11, v * 128));        // 0 %: closed, 100 %: open
            Cc(text, "vent", OptionDefaults["vent"], v => b.ControlChange(1, v * 128));               // 0 %: closed, 100 %: open
            return b;
        });
        Add("whistle", (text, rate, random) =>
        {
            StkWhistle w = new(rate, random);
            Cc(text, "noise", 50, v => w.ControlChange(4, v * 128));             // noise gain 0.25 x value (0.125)
            Cc(text, "fipple-pitch", OptionDefaults["fipple-pitch"], v => w.ControlChange(11, v * 128));     // how much the pea moves the pitch
            Cc(text, "fipple-gain", OptionDefaults["fipple-gain"], v => w.ControlChange(1, v * 128));       // how much the pea moves the level
            Cc(text, "blow-pitch", OptionDefaults["blow-pitch"], v => w.ControlChange(2, v * 128));        // how much the breath moves the pitch (0.5 x value)
            return w;
        });
        Add("bowed", (text, rate, random) =>
        {
            StkBowed b = new(rate);
            Cc(text, "bow-pressure", OptionDefaults["bow-pressure"], v => b.ControlChange(2, v * 128));      // bow table slope 5 - 4 x value; 0 lifts the bow
            Cc(text, "bow-position", OptionDefaults["bow-position"], v => b.ControlChange(4, v * 128)); // beta: bridge part of the string
            Cc(text, "vibrato", 0, v => b.ControlChange(1, v * 128));            // vibrato gain 0.4 x value (0)
            Hz(text, "vibrato-rate", 6.12723, b.SetVibratoFrequency);
            return b;
        });
        Add("plucked", (text, rate, random) => new StkPlucked(rate, random));
        Add("sitar", (text, rate, random) => new StkSitar(rate, random));
        Add("mandolin", (text, rate, random) =>
        {
            StkMandolin m = new(rate);
            Cc(text, "pickup", OptionDefaults["pickup"], v => m.ControlChange(4, v * 128));            // pluck position (0.4)
            Cc(text, "sustain", OptionDefaults["sustain"], v => m.ControlChange(11, v * 128));        // loop gain 0.97 + 0.03 x value (0.995)
            Cc(text, "body", OptionDefaults["body"], v => m.ControlChange(2, v * 128));              // body wave rate x 2 x value
            Cc(text, "detune", OptionDefaults["detune"], v => m.ControlChange(1, v * 128));             // second string x (1 - 0.1 x value) (0.995)
            string mic = text("mic");
            if (mic is not "" and not "1") m.Mic = (int)Math.Clamp(PhysicalRenderer.Number(mic, 1), 1, 12) - 1;
            return m;
        });
        models.Add("guitar", new PhysicalModel(
            "guitar",
            (text, rate, random) => throw new InvalidOperationException("guitar hands out its notes itself"),
            Poly: (text, rate, random, voices) =>
            {
                StkGuitar g = WithExact(new StkGuitar(rate, random, Math.Max(voices, 1)), ExactOf(text));
                Cc(text, "pickup", OptionDefaults["pickup"], v => g.ControlChange(4, v * 128));        // pluck position (0.4)
                Cc(text, "coupling", OptionDefaults["coupling"], v => g.ControlChange(2, v * 128));     // body coupling 0.015 x value (0.01)
                return g;
            }));
    }

    // a percent option: applied when it is written and differs from the default (auto and empty leave the instrument as STK builds it)
    /// <summary>The jet of the flute: up to 100 % through STK control 2 (0.08 + 0.48 x value); above it, the same line on to 1.04 at 200 % (ChucK's
    /// jetDelay takes the ratio itself).</summary>
    private static void Jet(Func<string, string> text, StkFlute f, bool all)
    {
        string written = text("jet");
        if (written is "" or "auto") return;
        double percent = Math.Clamp(PhysicalRenderer.Number(written, OptionDefaults["jet"]), 0, 200);
        if (percent == OptionDefaults["jet"] && !all) return;
        if (percent <= 100) f.ControlChange(2, percent / 100.0 * 128);
        else f.SetJetDelay(0.08 + (0.48 * (percent / 100.0)));
    }

    /// <summary>A time option of the flute in samples (0 to 200 ms), or null when it is not written, auto, or 0 ms (its default) without a preset
    /// (all: false); with one (all: true) 0 ms is applied.</summary>
    private static int? MsOf(Func<string, string> text, string name, int rate, bool all, double max = 200)
    {
        string written = text(name).Trim();
        if (written is "" or "auto") return null;
        if (written.EndsWith("ms", StringComparison.Ordinal)) written = written[..^2];
        double ms = Math.Clamp(PhysicalRenderer.Number(written, 0), 0, max);
        return ms == 0 && !all ? null : (int)Math.Round(ms * rate / 1000.0, MidpointRounding.AwayFromZero);
    }

    // the tuning of the tones of the flute presets (the JS twin's TUNING_9 and TUNING_3): pairs of a note's frequency in Hz and its correction in cents,
    // measured every two semitones from C4 to E6 at 44.1 kHz; below and above, the end values
    private static readonly double[] Tuning9 =
    [
        261.626, -45.0, 293.665, -39.0, 329.628, -33.0, 369.994, -28.0, 415.305, -24.0,
        466.164, -20.0, 523.251, -17.0, 587.330, -13.0, 659.255, -10.0, 739.989, -7.0,
        830.609, -5.0, 932.328, -2.0, 1046.502, 0.0, 1174.659, 3.0, 1318.510, -30.0,
    ];

    // from ample 4 on (HighNotes): the -30 cents at e6 were measured on a note without a tone
    private static readonly double[] Tuning9Held = [.. Tuning9[..^1], 0.0];

    private static readonly double[] Tuning3 =
    [
        261.626, 8.0, 293.665, 9.0, 329.628, 13.0, 369.994, 16.0, 415.305, 18.0,
        466.164, 21.0, 523.251, 23.0, 587.330, 24.0, 659.255, 25.0, 739.989, 26.0,
        830.609, 26.0, 932.328, 26.0, 1046.502, 27.0, 1174.659, 26.0, 1318.510, 26.0,
    ];

    /// <summary>
    /// The flute presets: ChucK's Flute controls (jetDelay, jetReflection, endReflection, noiseGain, vibratoFreq, vibratoGain, pressure) as ChucK maps them,
    /// then the noise (a factor), the fade of the noise in ms (0: it stays) and the tuning; every preset plays legato with a glide of 20 ms, a first
    /// attack of 30 ms, the noise 50 ms late and reflections that add up to 0.8 after the note-off. The JS twin's FLUTE_PRESETS holds the same literals; a rename is
    /// the key here, there and in spec/templates/physical.json.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, FlutePresetValues> FlutePresets = new Dictionary<string, FlutePresetValues>(StringComparer.Ordinal)
    {
        ["velvet"] = new([0.635095, 0.128101, 0.955012, 0.502305, 3.329017, 0.020460, 0.139014], 1.0, 200.0, Tuning9, 0.35, 0.6),
        ["velvet-pure"] = new([0.635095, 0.128101, 0.955012, 0.502305, 3.329017, 0.020460, 0.139014], 0.0, 0.0, Tuning9, 0.35, 0.6),
        ["crystal"] = new([0.715627, 0.886769, 0.367547, 0.098785, 8.386506, 0.312175, 0.091329], 1.0, 0.0, Tuning3, 2.85, 0.0),
    };

    /// <summary>A flute preset: ChucK's seven controls, the noise factor, the fade of the noise in ms, the tuning table (or null) and a level that brings
    /// it near the plain flute (measured on one phrase: about -9 dB and +9 dB), and the jet reflection at the start of a note from silence (0: none; it
    /// goes back over 60 ms, and the breath goes straight to its level: velvet speaks in about 50 ms instead of 0.5 s on A4 and 1 s on C4).</summary>
    internal sealed record FlutePresetValues(double[] Controls, double Noise, double NoiseFadeMs, double[]? Tuning, double Level, double Speak);

    // true when the name is a flute preset (then set on the flute)
    private static bool FlutePreset(string name, StkFlute f, int rate, bool highNotes)
    {
        if (!FlutePresets.TryGetValue(name, out FlutePresetValues? preset)) return false;
        double[] p = preset.Controls;
        f.SetJetDelay(p[0]);
        f.SetJetReflection(p[1]);
        f.SetEndReflection(p[2]);
        f.NoiseGain = p[3] * 0.4 * preset.Noise;
        f.SetVibratoFrequency(p[4]);
        f.VibratoGain = p[5] * 0.4;
        f.SetBreathSustain(p[6]);
        f.NoiseFadeSamples = (int)Math.Round(preset.NoiseFadeMs * rate / 1000.0, MidpointRounding.AwayFromZero);
        if (highNotes && name is "velvet" or "velvet-pure")
        {
            // measured: with these a held note keeps its tone up to b6 (HighNotes)
            f.HighBreath = 1.25;
            f.HighReflection = 0.3;
        }

        f.TuneTable = highNotes && preset.Tuning == Tuning9 ? Tuning9Held : preset.Tuning;
        f.OutputTrim = preset.Level;
        if (preset.Speak > 0.0)
        {
            f.SpeakReflection = preset.Speak;
            f.SpeakSamples = (int)Math.Round(60.0 * rate / 1000.0, MidpointRounding.AwayFromZero);
            f.BlowToSustain = true;
            f.PrimeLevel = 0.4;
        }
        f.ReleaseDamp = Math.Min(1.0, 0.8 / (p[1] + p[2]));    // the two reflections add up to 0.8 after the note-off: the bore dies away in about 0.1 s
        f.ChuckLoop = true;
        f.Legato = true;
        f.GlideSamples = (int)Math.Round(20.0 * rate / 1000.0, MidpointRounding.AwayFromZero);
        f.AttackSamples = (int)Math.Round(30.0 * rate / 1000.0, MidpointRounding.AwayFromZero);
        f.NoiseDelaySamples = (int)Math.Round(50.0 * rate / 1000.0, MidpointRounding.AwayFromZero);
        return true;
    }

    // a percent option: applied when it is written and differs from the default, or (all) whenever it is written
    private static void Cc(Func<string, string> text, string name, double defaultPercent, Action<double> apply, bool all = false)
    {
        string written = text(name);
        if (written is "" or "auto") return;
        double percent = Math.Clamp(PhysicalRenderer.Number(written, defaultPercent), 0, 100);
        if (percent != defaultPercent || all) apply(percent / 100.0);
    }

    // an option in Hz: applied when it is written and differs from the default
    private static void Hz(Func<string, string> text, string name, double defaultHz, Action<double> apply, double max = 20, bool all = false)
    {
        string written = text(name);
        if (written is "" or "auto") return;
        double hz = Math.Clamp(PhysicalRenderer.Number(written, defaultHz), 0, max);
        if (hz != defaultHz || all) apply(hz);
    }

    /// <summary>An instrument whose controls are sent again after every note-on (Brass sets its lip and slide from the note's frequency).</summary>
    private sealed class EachNote(IStkInstrument inner, (int Number, double Value)[] controls) : IStkInstrument, IStkBreath
    {
        public IStkInstrument Inner => inner;

        public void NoteOn(double frequency, double amplitude)
        {
            inner.NoteOn(frequency, amplitude);
            foreach ((int number, double value) in controls) inner.ControlChange(number, value);
        }

        public void NoteOff(double amplitude) => inner.NoteOff(amplitude);

        public void ControlChange(int number, double value) => inner.ControlChange(number, value);

        public double Tick() => inner.Tick();

        public void StartBlowing(double amplitude, double rate) => (inner as IStkBreath)?.StartBlowing(amplitude, rate);

        public void SetPressure(double value) => (inner as IStkBreath)?.SetPressure(value);
    }
}
