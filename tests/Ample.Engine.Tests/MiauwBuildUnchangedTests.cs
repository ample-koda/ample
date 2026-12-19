using System.Globalization;
using Ample.Audio.Engine;

namespace Ample.Core.Tests;

/// <summary>
/// A2 of plan/live-all changed <c>Miauw.cs</c>, which Build uses (a pool for the voices, loops for the lambdas, a render offset, Rewind and a saved state). These cases hold the cat
/// to the algorithm of the release before the change, copied here (<see cref="MiauwOld"/>, the meow path; <c>say</c> is untouched and not copied): the same notes give the same
/// doubles bit for bit, with more than the twelve voices of the cat, legato (poly off), releases and curves; and a rewound or restored cat renders as the one that never stopped.
/// </summary>
public sealed class MiauwBuildUnchangedTests
{
    private const int Rate = 8000;
    private const int Length = Rate * 6;

    private static readonly (int At, bool On, int Note, int Velocity)[] Crowd = [.. Enumerable.Range(0, 20).Select(i => (500 + (i * 300), true, 50 + ((i * 5) % 24), 40 + (i * 4))),
        .. Enumerable.Range(0, 20).Select(i => (9000 + (i * 700), false, 50 + ((i * 5) % 24), 0)), (20000, true, 60, 100), (20400, true, 60, 90), (30000, false, 60, 0)];

    private static readonly (int At, bool On, int Note, int Velocity)[] Legato =
        [(100, true, 60, 100), (4000, true, 64, 90), (6000, true, 67, 80), (9000, false, 67, 0), (12000, false, 64, 0), (15000, false, 60, 0), (20000, true, 62, 70), (26000, false, 62, 0)];

    public static TheoryData<string> Shapes => new()
    {
        string.Empty,
        "poly 0",
        "voice 3",
        "voice 2;chorus 0.8;speed 3",
        "decay 0.3;attack 0.01;glide 0;bend 1",
    };

    private static void Set(Miauw a, MiauwOld b, string shape)
    {
        foreach (string pair in shape.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] kv = pair.Split(' ');
            a.Set(kv[0], kv[1]);
            b.Set(kv[0], kv[1]);
        }
    }

    // the same events through both cats, in pieces between the events as MiauwRenderer plays them
    private static void Play(Miauw a, MiauwOld b, (int At, bool On, int Note, int Velocity)[] events, double[] la, double[] ra, double[] lb, double[] rb)
    {
        int done = 0;
        foreach ((int at, bool on, int note, int velocity) in events.OrderBy(e => e.At))
        {
            int when = Math.Clamp(at, done, Length);
            a.Render(la, ra, done, when);
            b.Render(lb, rb, done, when);
            done = when;
            a.At(when);
            b.At(when);
            if (on)
            {
                a.NoteOn(note, velocity);
                b.NoteOn(note, velocity);
            }
            else
            {
                a.NoteOff(note);
                b.NoteOff(note);
            }
        }

        a.Render(la, ra, done, Length);
        b.Render(lb, rb, done, Length);
    }

    private static void Identical(double[] want, double[] got, string what)
    {
        for (int i = 0; i < want.Length; i++)
        {
            if (BitConverter.DoubleToInt64Bits(want[i]) != BitConverter.DoubleToInt64Bits(got[i]))
            {
                Assert.Fail($"{what} differs first at frame {i}: {want[i].ToString("R", CultureInfo.InvariantCulture)} against {got[i].ToString("R", CultureInfo.InvariantCulture)}");
            }
        }
    }

    [Theory]
    [MemberData(nameof(Shapes))]
    public void The_cat_renders_what_the_release_before_the_change_rendered(string shape)
    {
        // pins: the voice pool (Take/Give) reuses a voice after more than 12 notes, the loops replace the lambdas, the offset overload is the old loop
        foreach ((int At, bool On, int Note, int Velocity)[] events in new[] { Crowd, Legato })
        {
            Miauw cat = new(Rate, 120, 7);
            MiauwOld old = new(Rate, 120, 7);
            Set(cat, old, shape);
            double[] la = new double[Length], ra = new double[Length], lb = new double[Length], rb = new double[Length];
            Play(cat, old, events, la, ra, lb, rb);
            Assert.Contains(lb, v => v != 0);
            Identical(lb, la, "left");
            Identical(rb, ra, "right");
        }
    }

    [Fact]
    public void A_curve_on_the_sound_and_on_the_note_start_is_read_as_before()
    {
        double[] gain = [.. Enumerable.Range(0, Length).Select(i => 0.2 + (0.7 * i / Length))];
        double[] attack = [.. Enumerable.Range(0, Length).Select(i => 0.01 + (0.5 * i / Length))];
        Miauw cat = new(Rate, 120, 7);
        MiauwOld old = new(Rate, 120, 7);
        cat.Follow("gain", gain, perSample: true);
        old.Follow("gain", gain, perSample: true);
        cat.Follow("attack", attack, perSample: false);
        old.Follow("attack", attack, perSample: false);
        double[] la = new double[Length], ra = new double[Length], lb = new double[Length], rb = new double[Length];
        Play(cat, old, Crowd, la, ra, lb, rb);
        Identical(lb, la, "left");
        Identical(rb, ra, "right");
    }

    [Fact]
    public void A_rewound_cat_is_a_new_cat_and_a_restored_state_goes_on_as_the_cat_that_never_stopped()
    {
        Miauw cat = new(Rate, 120, 7);
        cat.Set("chorus", "0.6");
        cat.Freeze();
        double[] first = new double[Length], rightFirst = new double[Length];
        PlayAlone(cat, Crowd, first, rightFirst);

        cat.Rewind();
        double[] again = new double[Length], rightAgain = new double[Length];
        PlayAlone(cat, Crowd, again, rightAgain);
        Identical(first, again, "left after Rewind");
        Identical(rightFirst, rightAgain, "right after Rewind");

        // save in the middle of the notes (voices, released voices, the chorus line, the random stream), keep going, and restore into another cat
        cat.Rewind();
        double[] sink = new double[Length], sinkRight = new double[Length];
        int done = 0;
        Miauw.State state = new();
        Miauw.State seen = state;
        foreach ((int at, bool on, int note, int velocity) in Crowd.OrderBy(e => e.At))
        {
            if (at > 12000 && ReferenceEquals(seen, state))
            {
                cat.Render(sink, sinkRight, done, 12000);
                done = 12000;
                Assert.True(cat.Save(state));
                seen = new Miauw.State();
            }

            int when = Math.Clamp(at, done, Length);
            cat.Render(sink, sinkRight, done, when);
            done = when;
            cat.At(when);
            if (on) cat.NoteOn(note, velocity);
            else cat.NoteOff(note);
        }

        cat.Render(sink, sinkRight, done, Length);
        Identical(first, sink, "left of the cat with a save in the middle");

        Miauw other = new(Rate, 120, 7);
        other.Set("chorus", "0.6");
        other.Freeze();
        other.Restore(state);
        double[] tail = new double[Length], tailRight = new double[Length];
        int next = 0, at2 = 12000;
        (int At, bool On, int Note, int Velocity)[] later = [.. Crowd.OrderBy(e => e.At).Where(e => e.At >= 12000)];
        foreach ((int at, bool on, int note, int velocity) in later)
        {
            int when = Math.Clamp(at, at2, Length);
            other.Render(tail, tailRight, at2, when);
            at2 = when;
            other.At(when);
            if (on) other.NoteOn(note, velocity);
            else other.NoteOff(note);
            next++;
        }

        other.Render(tail, tailRight, at2, Length);
        Assert.Equal(later.Length, next);
        for (int i = 12000; i < Length; i++) Assert.True(BitConverter.DoubleToInt64Bits(first[i]) == BitConverter.DoubleToInt64Bits(tail[i]), $"restored cat differs at frame {i}");
    }

    private static void PlayAlone(Miauw cat, (int At, bool On, int Note, int Velocity)[] events, double[] l, double[] r)
    {
        int done = 0;
        foreach ((int at, bool on, int note, int velocity) in events.OrderBy(e => e.At))
        {
            int when = Math.Clamp(at, done, Length);
            cat.Render(l, r, done, when);
            done = when;
            cat.At(when);
            if (on) cat.NoteOn(note, velocity);
            else cat.NoteOff(note);
        }

        cat.Render(l, r, done, Length);
    }

    /// <summary>The cat of the release before A2 (the meow path), as it was: lambdas, a new voice for every note and an array made for every render.</summary>
    internal sealed class MiauwOld
    {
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

        public MiauwOld(int sampleRate, double tempo, ulong seed)
        {
            rate = sampleRate;
            this.tempo = Math.Clamp(tempo, 20, 400);
            random = (uint)(seed * 2654435761u) | 1;
        }

        public void Set(string id, string text)
        {
            if (!p.ContainsKey(id) || string.IsNullOrWhiteSpace(text)) return;
            string t = text.Trim().Trim('"').Trim();
            double value;
            int named = Array.FindIndex(Miauw.Names, n => string.Equals(n, t, StringComparison.OrdinalIgnoreCase));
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

        public void Follow(string id, double[] curve, bool perSample)
        {
            if (!p.ContainsKey(id)) return;
            (perSample ? sampleCurves : noteCurves)[id] = curve;
        }

        public void At(int sample) => frame = sample;

        public void NoteOn(int note, int velocity)
        {
            foreach ((string id, double[] curve) in noteCurves) p[id] = curve[Math.Clamp(frame, 0, curve.Length - 1)];
            held.RemoveAll(h => h.Note == note);
            held.Add((note, velocity));
            if (p["poly"] < 0.5)
            {
                Voice? sounding = voices.FirstOrDefault(v => !v.Released);
                if (sounding is not null)
                {
                    sounding.Target = note;
                    sounding.Note = note;
                    return;
                }

                foreach (Voice v in voices) v.Released = true;
            }

            if (voices.Count >= MaxVoices) voices.RemoveAt(0);
            voices.Add(new Voice { Note = note, Target = note, Pitch = note, Velocity = Math.Clamp(velocity, 1, 127) / 127.0 });
        }

        public void NoteOff(int note)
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

        public void Render(double[] left, double[] right, int from, int to)
        {
            double[] cycles = [4, 3, 2, 1.5, 1];
            double vibratoHz = tempo / 60.0 * cycles[(int)Math.Round(p["speed"])];
            double glide = p["glide"] <= 0 ? 1 : 1 - EngineMath.Exp(-1.0 / (p["glide"] * 0.12 * rate));
            for (int i = from; i < to; i++)
            {
                foreach ((string id, double[] curve) in sampleCurves) p[id] = curve[i];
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
            double t = Math.Min(1, v.Age / (p["decay"] * 0.9));
            double vibrato = EngineMath.Sin(v.VibratoPhase * 2 * Math.PI);
            v.VibratoPhase = (v.VibratoPhase + (vibratoHz * dt)) % 1;
            double depth = p["vibrato"] * Math.Clamp((v.Age - p["vibratoDelay"]) / 0.3, 0, 1);
            double scoop = p["bend"] * ((-2.0 * EngineMath.Exp(-v.Age / 0.07)) + (0.9 * EngineMath.Sin(Math.PI * t)) - (2.2 * t * t) - (v.Released ? 1.5 * v.Fall : 0));
            double hz = 440 * EngineMath.Exp2((v.Pitch + scoop + (depth * 0.6 * vibrato) - 69) / 12);
            double step = Math.Min(0.45, hz / rate);
            double saw = (2 * v.Phase) - 1 - Blep(v.Phase, step);
            v.Phase = (v.Phase + step) % 1;
            double source = saw + (p["noise"] * Noise());
            if (p["voice"] >= 2.5)
            {
                v.Sub = (v.Sub + (step * 0.5)) % 1;
                source = (source * (0.82 + (0.18 * EngineMath.Sin(2 * Math.PI * 26 * v.Age)))) + (0.45 * EngineMath.Sin(2 * Math.PI * v.Sub));
            }
            else if (p["voice"] >= 1.5)
            {
                source = (source * 0.9) + (0.25 * EngineMath.Sin(2 * Math.PI * v.Phase));
            }

            double target = v.Released ? 0 : v.Age < p["attack"] ? 1 : 0.35 + (0.65 * EngineMath.Exp(-(v.Age - p["attack"]) / (p["decay"] * 0.8)));
            double time = v.Released ? 0.09 : v.Age < p["attack"] ? p["attack"] / 3 : 0.02;
            v.Level += (target - v.Level) * (1 - EngineMath.Exp(-dt / time));
            if (v.Released) v.Fall = Math.Min(1, v.Fall + (dt / 0.15));
            double m = p["meow"];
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

        private sealed class Voice
        {
            public int Note;
            public double Target, Pitch, Velocity, Phase, Level, Age, VibratoPhase, Fall, Sub;
            public bool Released;
            public OldFilter One, Two, Low;
        }

        private struct OldFilter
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
}
