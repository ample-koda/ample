using System.Globalization;

namespace Ample.Audio.Engine;

/// <summary>
/// Miauw, a synthesizer that meows (AMPLE's own, MIT; no code, sound or picture of any other cat synthesizer is used).
/// Per voice: a band limited saw (and a little noise) goes through two resonant band passes that move like the mouth in "m-i-a-ou", then through a resonant low pass
/// that opens and closes. Vibrato in step with the tempo comes in slowly. One stereo chorus over the sum. With <c>say</c> the cat says a name instead.
/// The functions of <see cref="EngineMath"/> make it give the same bits on every machine.
/// </summary>
internal sealed class Miauw
{
    /// <summary>The names of <c>voice</c> (0 to 3) and of <c>say</c> (1 to 4; 0 is nothing).</summary>
    internal static readonly string[] Names = ["Molly", "Milo", "Luna", "Bruno"];

    private const int MaxVoices = 12;

    private readonly Dictionary<string, double> p = new(StringComparer.Ordinal)
    {
        ["attack"] = 0.06,
        ["decay"] = 0.9,
        ["meow"] = 0.7,
        ["resonance"] = 0.65,
        ["vibrato"] = 0.3,
        ["vibratoDelay"] = 0.35,
        ["speed"] = 2,
        ["chorus"] = 0.35,
        ["noise"] = 0.04,
        ["poly"] = 1,
        ["glide"] = 0.08,
        ["bend"] = 0.4,
        ["gain"] = 0.7,
        ["voice"] = 0,
        ["say"] = 0,
    };

    private readonly List<Voice> voices = [];
    private readonly List<(int Note, int Velocity)> held = [];
    private readonly float[] delay = new float[1 << 14];
    private readonly int rate;
    private readonly double tempo;
    private int write;
    private readonly Dictionary<string, double[]> sampleCurves = new(StringComparer.Ordinal);
    private readonly Dictionary<string, double[]> noteCurves = new(StringComparer.Ordinal);
    private int frame;
    private double chorusPhase;
    private uint random;

    internal Miauw(int sampleRate, double tempo, ulong seed)
    {
        rate = sampleRate;
        this.tempo = Math.Clamp(tempo, 20, 400);
        random = (uint)(seed * 2654435761u) | 1;
    }

    /// <summary>The parameters that exist, each with its default.</summary>
    internal static IReadOnlyCollection<string> Parameters { get; } = new Miauw(44100, 120, 1).p.Keys.ToArray();

    /// <summary>Sets one parameter: a number, or for voice and say a name (Molly, Milo, Luna, Bruno; say also "nothing"), for poly on or off. Others are ignored.</summary>
    internal void Set(string id, string text)
    {
        if (!p.ContainsKey(id) || string.IsNullOrWhiteSpace(text)) return;
        string t = text.Trim().Trim('"').Trim();
        double value;
        int named = Array.FindIndex(Names, n => string.Equals(n, t, StringComparison.OrdinalIgnoreCase));
        if (id is "voice" && named >= 0) value = named;
        else if (id is "say" && named >= 0) value = named + 1;
        else if (id is "say" && string.Equals(t, "nothing", StringComparison.OrdinalIgnoreCase)) value = 0;
        else if (id is "poly" && t is "on" or "off") value = t == "on" ? 1 : 0;
        else if (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out value) || !double.IsFinite(value)) return;
        (double min, double max) = id switch
        {
            "voice" => (0.0, 3.0),
            "say" => (0.0, 4.0),
            "attack" => (0.001, 1.0),
            "decay" => (0.05, 5.0),
            "speed" => (0.0, 4.0),
            "vibratoDelay" => (0.0, 2.0),
            _ => (0.0, 1.0),
        };
        p[id] = Math.Clamp(value, min, max);
    }

    /// <summary>The ranges of the parameters that can follow a curve (the same as in <see cref="Set"/>).</summary>
    internal static (double Min, double Max) RangeOf(string id) => id switch
    {
        "attack" => (0.001, 1.0),
        "decay" => (0.05, 5.0),
        "speed" => (0.0, 4.0),
        "vibratoDelay" => (0.0, 2.0),
        _ => (0.0, 1.0),
    };

    /// <summary>Gives a parameter a curve per sample (the sample rate of the render): <paramref name="perSample"/> true follows it at every sample, false reads it at each note start.</summary>
    internal void Follow(string id, double[] curve, bool perSample)
    {
        if (!p.ContainsKey(id))
        {
            return;
        }

        (perSample ? sampleCurves : noteCurves)[id] = curve;
    }

    /// <summary>Sets the sample the next note or render starts at (the curves are read there).</summary>
    internal void At(int sample) => frame = sample;

    internal void NoteOn(int note, int velocity)
    {
        foreach ((string id, double[] curve) in noteCurves)
        {
            p[id] = curve[Math.Clamp(frame, 0, curve.Length - 1)];   // attack, decay and glide change from note to note, not inside a note
        }

        held.RemoveAll(h => h.Note == note);
        held.Add((note, velocity));
        if (p["poly"] < 0.5)
        {
            Voice? sounding = voices.FirstOrDefault(v => !v.Released);
            if (sounding is not null)
            {
                sounding.Target = note;   // legato: the pitch glides, the meow goes on
                sounding.Note = note;
                return;
            }

            foreach (Voice v in voices) v.Released = true;
        }

        if (voices.Count >= MaxVoices) voices.RemoveAt(0);
        voices.Add(new Voice { Note = note, Target = note, Pitch = note, Velocity = Math.Clamp(velocity, 1, 127) / 127.0 });
    }

    internal void NoteOff(int note)
    {
        held.RemoveAll(h => h.Note == note);
        foreach (Voice v in voices.Where(v => v.Note == note && !v.Released))
        {
            if (p["poly"] < 0.5 && held.Count > 0)
            {
                v.Note = held[^1].Note;
                v.Target = v.Note;
                continue;
            }

            v.Released = true;
        }
    }

    /// <summary>Writes the next frames into <paramref name="left"/> and <paramref name="right"/> from <paramref name="from"/> up to (not including) <paramref name="to"/>.</summary>
    internal void Render(double[] left, double[] right, int from, int to)
    {
        double[] cycles = [4, 3, 2, 1.5, 1];   // vibrato cycles per quarter note
        double vibratoHz = tempo / 60.0 * cycles[(int)Math.Round(p["speed"])];
        double glide = p["glide"] <= 0 ? 1 : 1 - EngineMath.Exp(-1.0 / (p["glide"] * 0.12 * rate));
        for (int i = from; i < to; i++)
        {
            foreach ((string id, double[] curve) in sampleCurves)
            {
                p[id] = curve[i];
            }

            double sum = 0;
            for (int k = voices.Count - 1; k >= 0; k--)
            {
                Voice v = voices[k];
                sum += Step(v, vibratoHz, glide);
                if (v.Released && v.Level < 0.0002) voices.RemoveAt(k);
            }

            sum *= p["gain"] * 0.55;
            delay[write] = (float)sum;
            chorusPhase = (chorusPhase + (0.8 / rate)) % 1;
            double l = Tap(0.012 + (0.004 * EngineMath.Sin(2 * Math.PI * chorusPhase)));
            double r = Tap(0.017 + (0.004 * EngineMath.Sin(2 * Math.PI * (chorusPhase + 0.25))));
            double wet = p["chorus"] * 0.7;
            left[i] = (float)EngineMath.Tanh(sum + (wet * (l - (sum * 0.3))));
            right[i] = (float)EngineMath.Tanh(sum + (wet * (r - (sum * 0.3))));
            write = (write + 1) & (delay.Length - 1);
        }
    }

    private double Tap(double seconds)
    {
        double at = write - (seconds * rate);
        while (at < 0) at += delay.Length;
        int a = (int)at;
        double f = at - a;
        return (delay[a & (delay.Length - 1)] * (1 - f)) + (delay[(a + 1) & (delay.Length - 1)] * f);
    }

    private double Step(Voice v, double vibratoHz, double glide)
    {
        double dt = 1.0 / rate;
        v.Age += dt;
        v.Pitch += (v.Target - v.Pitch) * glide;

        // the contour of one meow, 0 at the start, 1 when the mouth has closed again
        double t = Math.Min(1, v.Age / (p["decay"] * 0.9));
        double vibrato = EngineMath.Sin(v.VibratoPhase * 2 * Math.PI);
        v.VibratoPhase = (v.VibratoPhase + (vibratoHz * dt)) % 1;
        double depth = p["vibrato"] * Math.Clamp((v.Age - p["vibratoDelay"]) / 0.3, 0, 1);

        int word = (int)Math.Round(p["say"]);
        if (word > 0) return Speak(v, word);

        // a cat's pitch rises a little and falls at the end
        double scoop = p["bend"] * ((-2.0 * EngineMath.Exp(-v.Age / 0.07)) + (0.9 * EngineMath.Sin(Math.PI * t)) - (2.2 * t * t) - (v.Released ? 1.5 * v.Fall : 0));
        double hz = 440 * EngineMath.Exp2((v.Pitch + scoop + (depth * 0.6 * vibrato) - 69) / 12);
        double step = Math.Min(0.45, hz / rate);

        double saw = (2 * v.Phase) - 1 - Blep(v.Phase, step);
        v.Phase = (v.Phase + step) % 1;
        double source = saw + (p["noise"] * Noise());
        if (p["voice"] >= 2.5)
        {
            // the tom: a sound an octave lower under the note and a purring flutter of 26 times a second
            v.Sub = (v.Sub + (step * 0.5)) % 1;
            source = (source * (0.82 + (0.18 * EngineMath.Sin(2 * Math.PI * 26 * v.Age)))) + (0.45 * EngineMath.Sin(2 * Math.PI * v.Sub));
        }
        else if (p["voice"] >= 1.5)
        {
            source = (source * 0.9) + (0.25 * EngineMath.Sin(2 * Math.PI * v.Phase));   // the female cat: a sweeter, rounder tone
        }

        // the envelope: attack, then a fall to a held level; a quick release
        double target = v.Released ? 0 : v.Age < p["attack"] ? 1 : 0.35 + (0.65 * EngineMath.Exp(-(v.Age - p["attack"]) / (p["decay"] * 0.8)));
        double time = v.Released ? 0.09 : v.Age < p["attack"] ? p["attack"] / 3 : 0.02;
        v.Level += (target - v.Level) * (1 - EngineMath.Exp(-dt / time));
        if (v.Released) v.Fall = Math.Min(1, v.Fall + (dt / 0.15));

        // the mouth: m (closed) -> i -> a -> o/u; two formants of a small head, mixed with the plain tone by "meow"
        double m = p["meow"];
        // voices: 0 "miauw" (m-i-a-ou), 1 "meow" (m-e-a-ow, rounder), 2 a female cat (a smaller head: higher formants), 3 a tom (a bigger head, rough)
        int voice = (int)Math.Round(p["voice"]);
        double head = voice == 2 ? 1.22 : voice == 3 ? 0.74 : 1;
        double f1 = head * (voice == 1 ? Path(t, 300, 620, 950, 600, 380) : Path(t, 350, 450, 1100, 750, 480));
        double f2 = head * (voice == 1 ? Path(t, 850, 2000, 1450, 950, 700) : Path(t, 900, 2900, 2200, 1500, 1000));
        double q = 2 + (p["resonance"] * 9);
        double band1 = v.One.Band(source, f1, q, rate);
        double band2 = v.Two.Band(source, f2, q * 1.2, rate);
        double voiced = (source * (1 - m) * 0.6) + (m * ((band1 * 1.5) + band2) * 1.1) + (source * m * 0.08);

        double open = Path(t, 0.15, 0.75, 1.0, 0.55, 0.2) * (0.5 + (0.5 * v.Velocity));
        double cutoff = (hz * 1.5) + 250 + (open * 6500 * (voice == 2 ? 1.35 : voice == 3 ? 0.6 : 1));
        double low = v.Low.Low(voiced, cutoff, 0.8 + (p["resonance"] * 2.5), rate);
        return low * v.Level * (0.25 + (0.75 * v.Velocity * v.Velocity));
    }

    /// <summary>
    /// A name, roughly: the saw as the vocal cords through three sharp resonances side by side that follow the sounds of the word, silences before the p and
    /// the b, a soft hiss that fades in and out for the s, and a rolled r. No meow filter over it: that took the sounds apart less.
    /// </summary>
    private double Speak(Voice v, int word)
    {
        double dt = 1.0 / rate;
        double length = Math.Max(0.4, p["decay"]);
        double t = v.Age / length;
        (double F1, double F2, double F3, double Voiced, double Hiss, double Roll) now = Words.At(word, v.Age, length);
        int voice = (int)Math.Round(p["voice"]);
        double head = voice == 2 ? 1.18 : voice == 3 ? 0.84 : 1;

        // a little of a cat in the tune: up at the start, down at the end
        double tune = p["bend"] * ((1.6 * EngineMath.Sin(Math.PI * Math.Min(1, t))) - (2.0 * Math.Min(1, t * t)));
        double hz = 440 * EngineMath.Exp2((v.Pitch + tune - 69) / 12);
        double step = Math.Min(0.45, hz / rate);
        double saw = (2 * v.Phase) - 1 - Blep(v.Phase, step);
        v.Phase = (v.Phase + step) % 1;
        double noise = Noise();
        double cords = saw + (p["noise"] * noise);

        double a = v.One.Band(cords, now.F1 * head, Math.Max(2, now.F1 * head / 90), rate);
        double b = v.Two.Band(cords, now.F2 * head, Math.Max(3, now.F2 * head / 120), rate);
        double c = v.Low.Band(cords, now.F3 * head, Math.Max(4, now.F3 * head / 180), rate);
        double roll = 1 - (now.Roll * (0.5 + (0.5 * EngineMath.Sin(2 * Math.PI * 24 * v.Age))));
        double sound = ((a * 1.3) + (b * 1.5) + (c * 1.1)) * now.Voiced * roll;
        sound += now.Hiss * 0.03 * v.High.Band(noise, 4200, 1.5, rate);

        // the end of the word is the end of the sound: nothing keeps hissing or humming after it
        double target = v.Released || t >= 1 ? 0 : 1;
        v.Level += (target - v.Level) * (1 - EngineMath.Exp(-dt / (target > v.Level ? 0.006 : 0.03)));
        if (t >= 1 && v.Level < 0.0002) v.Released = true;
        return sound * v.Level * (0.35 + (0.65 * v.Velocity * v.Velocity));
    }

    private double Noise()
    {
        random ^= random << 13;
        random ^= random >> 17;
        random ^= random << 5;
        return (random / (double)uint.MaxValue * 2) - 1;
    }

    private static double Path(double t, double a, double b, double c, double d, double e)
    {
        ReadOnlySpan<double> at = [0, 0.14, 0.42, 0.72, 1];
        ReadOnlySpan<double> value = [a, b, c, d, e];
        int i = 1;
        while (i < 4 && t > at[i]) i++;
        double x = Math.Clamp((t - at[i - 1]) / (at[i] - at[i - 1]), 0, 1);
        x = x * x * (3 - (2 * x));
        return value[i - 1] + ((value[i] - value[i - 1]) * x);
    }

    private static double Blep(double phase, double step)
    {
        if (phase < step)
        {
            double x = phase / step;
            return x + x - (x * x) - 1;
        }

        if (phase > 1 - step)
        {
            double x = (phase - 1) / step;
            return (x * x) + x + x + 1;
        }

        return 0;
    }

    /// <summary>The names the cat can say, as a few sounds each: where the mouth is, how loud the voice is, how much hiss, and a rolled r.</summary>
    private static class Words
    {
        // each sound: weight of its time, three formants, loudness of the voice, hiss, roll. English names, none with an s or an f.
        private static readonly double[][][] All =
        [
            // Molly: m, o, l, ee
            [[1.5, 260, 1000, 2200, 0.35, 0, 0], [2.6, 600, 950, 2500, 1, 0, 0], [1.0, 370, 1000, 2700, 0.55, 0, 0], [2.4, 300, 2300, 3000, 1, 0, 0]],
            // Milo: m, a-ee, l, o-oo
            [[1.4, 260, 1000, 2200, 0.35, 0, 0], [1.6, 750, 1250, 2500, 1, 0, 0], [1.2, 330, 2200, 2900, 1, 0, 0], [1.0, 370, 1000, 2700, 0.55, 0, 0],
                [1.4, 520, 950, 2450, 1, 0, 0], [1.2, 350, 800, 2300, 0.9, 0, 0]],
            // Luna: l, oo, n, a
            [[1.3, 360, 1100, 2700, 0.55, 0, 0], [2.6, 310, 870, 2250, 1, 0, 0], [1.2, 270, 1600, 2600, 0.3, 0, 0], [2.4, 700, 1300, 2500, 1, 0, 0]],
            // Bruno: (hum) b, r, oo, n, o-oo
            [[0.6, 220, 800, 2200, 0.15, 0, 0], [0.12, 400, 900, 2200, 0.5, 0.3, 0], [1.0, 420, 1200, 1800, 0.8, 0, 0.9], [2.2, 310, 870, 2250, 1, 0, 0],
                [1.1, 270, 1600, 2600, 0.3, 0, 0], [1.5, 520, 950, 2450, 1, 0, 0], [1.2, 350, 800, 2300, 0.9, 0, 0]],
        ];

        public static (double F1, double F2, double F3, double Voiced, double Hiss, double Roll) At(int word, double age, double length)
        {
            double[][] w = All[Math.Clamp(word, 1, All.Length) - 1];
            double total = 0;
            foreach (double[] sound in w) total += sound[0];
            double at = Math.Clamp(age / length, 0, 0.9999) * total, start = 0;
            int i = 0;
            while (i < w.Length - 1 && at >= start + w[i][0]) start += w[i++][0];
            double[] now = w[i], before = w[Math.Max(0, i - 1)];
            double into = (at - start) / total * length, left = (start + now[0] - at) / total * length;
            // the mouth glides from the sound before in 45 ms; a hiss fades in and out
            double x = Math.Clamp(into / 0.045, 0, 1);
            double Mix(int k) => before[k] + ((now[k] - before[k]) * x);
            double fade = Math.Clamp(Math.Min(into, left) / 0.035, 0, 1);
            double hiss = now[0] < 0.2 ? now[5] : now[5] * fade;
            return (Mix(1), Mix(2), Mix(3), Mix(4), hiss, now[6]);
        }
    }

    private sealed class Voice
    {
        public int Note;
        public double Target, Pitch, Velocity, Phase, Level, Age, VibratoPhase, Fall, Sub;
        public bool Released;
        public Filter One, Two, Low, High;
    }

    /// <summary>A state variable filter that stays stable up to a high cutoff (trapezoidal).</summary>
    private struct Filter
    {
        private double s1, s2;

        public double Band(double x, double hz, double q, int rate) => Run(x, hz, q, rate).Band / q * 2;

        public double Low(double x, double hz, double q, int rate) => Run(x, hz, q, rate).Low;

        private (double Band, double Low) Run(double x, double hz, double q, int rate)
        {
            double g = EngineMath.Tan(Math.PI * Math.Clamp(hz, 20, rate * 0.45) / rate), k = 1 / q;
            double a = 1 / (1 + (g * (g + k)));
            double band = a * (s1 + (g * (x - s2)));
            double low = s2 + (g * band);
            s1 = (2 * band) - s1;
            s2 = (2 * low) - s2;
            return (band, low);
        }
    }
}

/// <summary>The <c>miauw</c> block: the notes on its input meowed (or said) by <see cref="Miauw"/>, played note by note (<see cref="NoteEvents"/>).</summary>
internal sealed class MiauwRenderer : IBlockRenderer
{
    public string BlockType => "miauw";

    public string Id => "builtin.miauw";

    public string Version => "2";

    public string Determinism => "machine-exact";

    public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest r, CancellationToken cancellationToken)
    {
        string Text(string name) => r.Block.Parameters.FirstOrDefault(p => p.Name == name)?.Value is { Length: > 0 } v ? v : r.Template.Parameters.GetValueOrDefault(name) ?? string.Empty;
        int length = checked(r.BarCount * r.SamplesPerBar);
        if (Text("enabled").Trim().Trim('"') == "off")
        {
            return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("audio", InstrumentOut.Silence(length, r.SampleRate, InstrumentOut.Floats("miauw", r), cancellationToken))]);
        }

        double tempo = 60.0 * r.SampleRate * r.BeatsPerBar / r.SamplesPerBar;
        Miauw cat = new(r.SampleRate, tempo, r.Seed & long.MaxValue);
        foreach (string id in Miauw.Parameters) cat.Set(id, Text(id));
        // a curve (auto, lfo or env) on a number parameter: per sample for the sound, at each note start for attack, decay and glide
        foreach (string id in new[] { "resonance", "vibrato", "gain", "meow", "bend", "speed", "chorus", "noise", "glide", "attack", "decay" })
        {
            (double min, double max) = Miauw.RangeOf(id);
            double[]? curve = CurveReader.PerSample(Text(id), r.SamplesPerBar, r.SampleRate, r.FirstBar, length, min, max);
            if (curve is not null)
            {
                cat.Follow(id, curve, perSample: id is not ("glide" or "attack" or "decay"));
            }
        }

        double[] left = new double[length], right = new double[length];
        int done = 0;
        foreach ((int at, bool on, int note, int velocity) in NoteEvents.Of(r, length))
        {
            cancellationToken.ThrowIfCancellationRequested();
            int when = Math.Clamp(at, done, length);
            cat.Render(left, right, done, when);
            done = when;
            cat.At(when);
            if (on) cat.NoteOn(note, velocity);
            else cat.NoteOff(note);
        }

        cat.Render(left, right, done, length);
        if (InstrumentOut.Floats("miauw", r))
        {
            // ample 3: the unit-scale sound as it is (the 32767 of the 16-bit take kept as the level), no rounding, no clip
            float[] fl = [.. left.Select(v => (float)(v * 32767.0 / 32768.0))];
            float[] fr = [.. right.Select(v => (float)(v * 32767.0 / 32768.0))];
            return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("audio", FloatTake.Encode(fl, fl.AsSpan().SequenceEqual(fr) ? null : fr, r.SampleRate))]);
        }

        short[] l = [.. left.Select(v => (short)Math.Clamp(Math.Round(v * 32767), short.MinValue, short.MaxValue))];
        short[] rr = [.. right.Select(v => (short)Math.Clamp(Math.Round(v * 32767), short.MinValue, short.MaxValue))];
        byte[] wav = l.AsSpan().SequenceEqual(rr) ? Wav.Encode(l, r.SampleRate, cancellationToken) : StereoWav.Encode(new StereoBuffer(l, rr), r.SampleRate);
        return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("audio", wav)]);
    }
}
