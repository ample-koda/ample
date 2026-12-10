using Ample.Audio.Stk;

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
        void Add(string name, Func<Func<string, string>, int, StkRandom, IStkInstrument> make) => models.Add(name, new PhysicalModel(name, make));
        Add("flute", (text, rate, random) =>
        {
            StkFlute f = new(rate, random);
            Cc(text, "jet", OptionDefaults["jet"], v => f.ControlChange(2, v * 128));               // jet delay 0.08 + 0.48 x value (0.32)
            Cc(text, "noise", 37.5, v => f.ControlChange(4, v * 128));           // noise gain 0.4 x value (0.15)
            Cc(text, "vibrato", 12.5, v => f.ControlChange(1, v * 128));         // vibrato gain 0.4 x value (0.05)
            Hz(text, "vibrato-rate", 5.925, f.SetVibratoFrequency);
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
                StkGuitar g = new(rate, random, Math.Max(voices, 1));
                Cc(text, "pickup", OptionDefaults["pickup"], v => g.ControlChange(4, v * 128));        // pluck position (0.4)
                Cc(text, "coupling", OptionDefaults["coupling"], v => g.ControlChange(2, v * 128));     // body coupling 0.015 x value (0.01)
                return g;
            }));
    }

    // a percent option: applied when it is written and differs from the default (auto and empty leave the instrument as STK builds it)
    private static void Cc(Func<string, string> text, string name, double defaultPercent, Action<double> apply)
    {
        string written = text(name);
        if (written is "" or "auto") return;
        double percent = Math.Clamp(PhysicalRenderer.Number(written, defaultPercent), 0, 100);
        if (percent != defaultPercent) apply(percent / 100.0);
    }

    // an option in Hz: applied when it is written and differs from the default
    private static void Hz(Func<string, string> text, string name, double defaultHz, Action<double> apply, double max = 20)
    {
        string written = text(name);
        if (written is "" or "auto") return;
        double hz = Math.Clamp(PhysicalRenderer.Number(written, defaultHz), 0, max);
        if (hz != defaultHz) apply(hz);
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
