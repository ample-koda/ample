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

    private static readonly double[] VibratoCycles = [4, 3, 2, 1.5, 1];   // vibrato cycles per quarter note

    // the voices are made up front and handed back when a note is gone: a note makes no garbage, so a live twin can start one on the audio thread
    private readonly Voice[] spare = new Voice[MaxVoices + 2];
    private int spares;
    private readonly List<Voice> voices = new(MaxVoices + 1);
    private readonly List<(int Note, int Velocity)> held = new(64);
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
        for (int i = 0; i < spare.Length; i++) spare[spares++] = new Voice();
    }

    private Dictionary<string, double>? initial;
    private uint initialRandom;

    /// <summary>Gets whether the two sides can differ: the chorus is on (a value or a curve).</summary>
    internal bool IsStereo => p["chorus"] > 0 || sampleCurves.ContainsKey("chorus");

    /// <summary>Remembers the values and the random stream as they are now (after <see cref="Set"/> and <see cref="Follow"/>), the state <see cref="Rewind"/> goes back to.</summary>
    internal void Freeze()
    {
        initial = new Dictionary<string, double>(p, StringComparer.Ordinal);
        stateKeys = [.. p.Keys];
        initialRandom = random;
    }

    /// <summary>Back to the state of a new cat at its first frame (after <see cref="Freeze"/>): no voice, an empty chorus line, the first values and random number. Allocates nothing.</summary>
    internal void Rewind()
    {
        foreach (Voice v in voices) Give(v);
        voices.Clear();
        held.Clear();
        Array.Clear(delay);
        write = 0;
        chorusPhase = 0;
        frame = 0;
        random = initialRandom;
        if (initial is null) return;
        foreach (KeyValuePair<string, double> kv in initial) p[kv.Key] = kv.Value;
    }

    // every field of the cat, and what Rewind does with it:
    //   p (the values)            back to the values of Freeze            voices, held       emptied (the voices go back to the pool)
    //   delay, write              cleared, 0                              chorusPhase        0
    //   frame                     0                                       random             the stream of Freeze
    //   spare, spares             pool bookkeeping: every voice is back   rate, tempo        constants of the cat, not state
    //   sampleCurves, noteCurves  the configuration (read only), kept     initial, initialRandom  what Rewind goes back to
    // A State holds every field that changes while it renders: p, voices, held, the part of delay a read can reach, write, chorusPhase, frame and random.
    private static readonly int TapFrames = 2200;   // the chorus taps read at most 0.021 s back (2,020 frames at 96 kHz) and one more for the interpolation
    private string[]? stateKeys;

    /// <summary>The whole state of a cat that renders (see the list above), in memory made once: <see cref="Save"/> and <see cref="Restore"/> allocate nothing.</summary>
    internal sealed class State
    {
        internal readonly double[] Values = new double[16];
        internal readonly Voice[] Voices = new Voice[MaxVoices + 1];
        internal readonly (int Note, int Velocity)[] Held = new (int, int)[64];
        internal readonly float[] Delay = new float[TapFrames];
        internal int VoiceCount, HeldCount, Write, Frame;
        internal double ChorusPhase;
        internal uint Random;

        internal State()
        {
            for (int i = 0; i < Voices.Length; i++) Voices[i] = new Voice();
        }
    }

    /// <summary>Copies the state into <paramref name="into"/> (after <see cref="Freeze"/>); false when it does not fit (more held notes than the state keeps).</summary>
    internal bool Save(State into)
    {
        if (held.Count > into.Held.Length || stateKeys is null || (rate * 0.021) + 3 > TapFrames) return false;
        for (int i = 0; i < stateKeys.Length; i++) into.Values[i] = p[stateKeys[i]];
        into.VoiceCount = voices.Count;
        for (int i = 0; i < voices.Count; i++) into.Voices[i].CopyFrom(voices[i]);
        into.HeldCount = held.Count;
        for (int i = 0; i < held.Count; i++) into.Held[i] = held[i];
        for (int i = 0; i < TapFrames; i++) into.Delay[i] = delay[(write - 1 - i) & (delay.Length - 1)];   // the newest frame first
        into.Write = write;
        into.Frame = frame;
        into.ChorusPhase = chorusPhase;
        into.Random = random;
        return true;
    }

    /// <summary>Puts a saved state back: from here the cat renders as the cat that was saved did.</summary>
    internal void Restore(State from)
    {
        foreach (Voice v in voices) Give(v);
        voices.Clear();
        held.Clear();
        for (int i = 0; i < stateKeys!.Length; i++) p[stateKeys[i]] = from.Values[i];
        for (int i = 0; i < from.VoiceCount; i++)
        {
            Voice v = Take(0, 1);
            v.CopyFrom(from.Voices[i]);
            voices.Add(v);
        }

        for (int i = 0; i < from.HeldCount; i++) held.Add(from.Held[i]);
        Array.Clear(delay);
        for (int i = 0; i < TapFrames; i++) delay[(from.Write - 1 - i) & (delay.Length - 1)] = from.Delay[i];
        write = from.Write;
        frame = from.Frame;
        chorusPhase = from.ChorusPhase;
        random = from.Random;
    }

    /// <summary>A second cat with the same values, curves (shared, read only) and random stream, for a thread that replays the take beside the one that plays.</summary>
    internal Miauw Replica()
    {
        Miauw other = new(rate, tempo, 1);
        foreach (KeyValuePair<string, double> kv in initial ?? p) other.p[kv.Key] = kv.Value;
        foreach (KeyValuePair<string, double[]> kv in sampleCurves) other.sampleCurves[kv.Key] = kv.Value;
        foreach (KeyValuePair<string, double[]> kv in noteCurves) other.noteCurves[kv.Key] = kv.Value;
        other.random = initialRandom;
        other.Freeze();
        return other;
    }

    private Voice Take(int note, int velocity)
    {
        Voice v = spares > 0 ? spare[--spares] : new Voice();
        v.Start(note, velocity);
        return v;
    }

    private void Give(Voice v)
    {
        if (spares < spare.Length) spare[spares++] = v;
    }

    private void ForgetHeld(int note)
    {
        for (int i = held.Count - 1; i >= 0; i--)
        {
            if (held[i].Note == note) held.RemoveAt(i);
        }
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

        ForgetHeld(note);
        held.Add((note, velocity));
        if (p["poly"] < 0.5)
        {
            Voice? sounding = null;
            for (int i = 0; i < voices.Count && sounding is null; i++)
            {
                if (!voices[i].Released) sounding = voices[i];
            }

            if (sounding is not null)
            {
                sounding.Target = note;   // legato: the pitch glides, the meow goes on
                sounding.Note = note;
                return;
            }

            foreach (Voice v in voices) v.Released = true;
        }

        if (voices.Count >= MaxVoices)
        {
            Give(voices[0]);
            voices.RemoveAt(0);
        }

        voices.Add(Take(note, velocity));
    }

    internal void NoteOff(int note)
    {
        ForgetHeld(note);
        for (int k = 0; k < voices.Count; k++)
        {
            Voice v = voices[k];
            if (v.Note != note || v.Released) continue;
            if (p["poly"] < 0.5 && held.Count > 0)
            {
                v.Note = held[^1].Note;
                v.Target = v.Note;
                continue;
            }

            v.Released = true;
        }
    }

    /// <summary>Gets the clock of a song whose tempo changes, from the start of the block, or null.</summary>
    internal Ample.Language.SongClock? Clock { get; init; }

    /// <summary>Writes the next frames into <paramref name="left"/> and <paramref name="right"/> from <paramref name="from"/> up to (not including) <paramref name="to"/>.</summary>
    internal void Render(double[] left, double[] right, int from, int to) => Render(left, right, from, to, 0);

    /// <summary>
    /// The same as <see cref="Render(double[], double[], int, int)"/>, with the output written <paramref name="offset"/> frames earlier (frame <c>i</c> goes to
    /// <c>left[i - offset]</c>); the curves are still read at the frame of the take. A live twin renders a small buffer at a time with it, chunk by chunk,
    /// and gets the very values the whole render gives.
    /// </summary>
    internal void Render(double[] left, double[] right, int from, int to, int offset)
    {
        double vibratoHz = tempo / 60.0 * VibratoCycles[(int)Math.Round(p["speed"])];
        double glide = p["glide"] <= 0 ? 1 : 1 - EngineMath.Exp(-1.0 / (p["glide"] * 0.12 * rate));
        for (int i = from; i < to; i++)
        {
            foreach ((string id, double[] curve) in sampleCurves)
            {
                p[id] = curve[i];
            }

            if (Clock is not null) vibratoHz = Clock.TempoAt(i) / 60.0 * VibratoCycles[(int)Math.Round(p["speed"])];   // the vibrato is a note value: it follows the tempo
            double sum = 0;
            for (int k = voices.Count - 1; k >= 0; k--)
            {
                Voice v = voices[k];
                sum += Step(v, vibratoHz, glide);
                if (v.Released && v.Level < 0.0002)
                {
                    voices.RemoveAt(k);
                    Give(v);
                }
            }

            sum *= p["gain"] * 0.55;
            delay[write] = (float)sum;
            chorusPhase = (chorusPhase + (0.8 / rate)) % 1;
            double l = Tap(0.012 + (0.004 * EngineMath.Sin(2 * Math.PI * chorusPhase)));
            double r = Tap(0.017 + (0.004 * EngineMath.Sin(2 * Math.PI * (chorusPhase + 0.25))));
            double wet = p["chorus"] * 0.7;
            left[i - offset] = (float)EngineMath.Tanh(sum + (wet * (l - (sum * 0.3))));
            right[i - offset] = (float)EngineMath.Tanh(sum + (wet * (r - (sum * 0.3))));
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

    private static readonly double[] PathAt = [0, 0.14, 0.42, 0.72, 1];

    private static double Path(double t, double a, double b, double c, double d, double e)
    {
        // no array made here: this runs per voice and per frame on the audio thread (a collection expression of doubles is a new array on every call)
        double[] at = PathAt;
        int i = 1;
        while (i < 4 && t > at[i]) i++;
        double x = Math.Clamp((t - at[i - 1]) / (at[i] - at[i - 1]), 0, 1);
        x = x * x * (3 - (2 * x));
        double from = i switch { 1 => a, 2 => b, 3 => c, _ => d }, to = i switch { 1 => b, 2 => c, 3 => d, _ => e };
        return from + ((to - from) * x);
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

    internal sealed class Voice
    {
        public int Note;
        public double Target, Pitch, Velocity, Phase, Level, Age, VibratoPhase, Fall, Sub;
        public bool Released;
        public Filter One, Two, Low, High;

        /// <summary>Copies every field of another voice (a saved state).</summary>
        public void CopyFrom(Voice o)
        {
            Note = o.Note;
            Target = o.Target;
            Pitch = o.Pitch;
            Velocity = o.Velocity;
            Phase = o.Phase;
            Level = o.Level;
            Age = o.Age;
            VibratoPhase = o.VibratoPhase;
            Fall = o.Fall;
            Sub = o.Sub;
            Released = o.Released;
            One = o.One;
            Two = o.Two;
            Low = o.Low;
            High = o.High;
        }

        /// <summary>Puts the voice in the state of a new one (a voice is reused: a note makes no garbage).</summary>
        public void Start(int note, int velocity)
        {
            Note = note;
            Target = note;
            Pitch = note;
            Velocity = Math.Clamp(velocity, 1, 127) / 127.0;
            Phase = 0;
            Level = 0;
            Age = 0;
            VibratoPhase = 0;
            Fall = 0;
            Sub = 0;
            Released = false;
            One = default;
            Two = default;
            Low = default;
            High = default;
        }
    }

    /// <summary>A state variable filter that stays stable up to a high cutoff (trapezoidal).</summary>
    internal struct Filter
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

    /// <summary>The text of a parameter of the block: its own line, else the template's default.</summary>
    internal static string Text(RenderRequest r, string name) =>
        r.Block.Parameters.FirstOrDefault(p => p.Name == name)?.Value is { Length: > 0 } v ? v : r.Template.Parameters.GetValueOrDefault(name) ?? string.Empty;

    /// <summary>The names of the parameters that can follow a curve; one list for the build and the live twin.</summary>
    internal static readonly string[] CurveParameters = ["resonance", "vibrato", "gain", "meow", "bend", "speed", "chorus", "noise", "glide", "attack", "decay"];

    /// <summary>
    /// The cat of a block with its values and curves set, as the build plays it: one function for the build and the live twin (a curve per sample for the sound,
    /// read at each note start for attack, decay and glide).
    /// </summary>
    /// <param name="r">The block.</param>
    /// <param name="length">The frames of the take.</param>
    /// <returns>The cat.</returns>
    internal static Miauw MakeCat(RenderRequest r, int length)
    {
        Miauw cat = new(r.SampleRate, r.BaseTempo, r.Seed & long.MaxValue) { Clock = r.Span?.Clock };
        foreach (string id in Miauw.Parameters) cat.Set(id, Text(r, id));
        foreach (string id in CurveParameters)
        {
            (double min, double max) = Miauw.RangeOf(id);
            double[]? curve = CurveReader.PerSample(Text(r, id), r.SamplesPerBar, r.SampleRate, r.FirstBar, length, min, max);
            if (curve is not null)
            {
                cat.Follow(id, curve, perSample: id is not ("glide" or "attack" or "decay"));
            }
        }

        return cat;
    }

    public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest r, CancellationToken cancellationToken)
    {
        int length = checked(r.BarCount * r.SamplesPerBar);
        if (Text(r, "enabled").Trim().Trim('"') == "off")
        {
            return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("audio", InstrumentOut.Silence(length, r.SampleRate, InstrumentOut.Floats("miauw", r), cancellationToken))]);
        }

        Miauw cat = MakeCat(r, length);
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
