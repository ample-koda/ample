using System.Globalization;
using Ample.Audio.Stk;

namespace Ample.Audio.Tests;

/// <summary>
/// Runs the cases of spec-tests/physical/stk-cases.txt on the C# port, as tools/stk-reference/harness.cpp runs them on STK: the same
/// voices, the same controls at the same samples (controls, then note-offs, then note-ons), the same seed.
/// </summary>
internal static class StkCaseRunner
{
    internal sealed record Case(string Name, string Model, int Rate, int Voices, uint Seed, int Length,
        List<(long On, long Off, double Midi, double Velocity)> Notes, List<(long At, int Number, double Value)> Controls);

    public static List<Case> Read(string path)
    {
        List<Case> cases = [];
        Case? c = null;
        foreach (string raw in File.ReadAllLines(path))
        {
            string[] w = raw.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (w.Length == 0 || w[0].StartsWith('#')) continue;
            double D(int i) => double.Parse(w[i], CultureInfo.InvariantCulture);
            switch (w[0])
            {
                case "case": c = new Case(w[1], string.Empty, 48000, 1, 1, 0, [], []); break;
                case "model": c = c! with { Model = w[1] }; break;
                case "rate": c = c! with { Rate = (int)D(1) }; break;
                case "voices": c = c! with { Voices = (int)D(1) }; break;
                case "seed": c = c! with { Seed = uint.Parse(w[1], CultureInfo.InvariantCulture) }; break;
                case "length": c = c! with { Length = (int)D(1) }; break;
                case "note": c!.Notes.Add(((long)D(1), (long)D(2), D(3), D(4))); break;
                case "cc": c!.Controls.Add(((long)D(1), (int)D(2), D(3))); break;
                case "ccramp":
                    {
                        long from = (long)D(1), to = (long)D(2), step = (long)D(3);
                        double v0 = D(5), v1 = D(6);
                        for (long t = from; t < to; t += step) c!.Controls.Add((t, (int)D(4), v0 + ((v1 - v0) * (t - from) / (to - from))));
                        break;
                    }

                case "end": cases.Add(c!); break;
            }
        }

        return cases;
    }

    /// <summary>Renders a case: mono samples.</summary>
    public static double[] Render(Case c)
    {
        StkRandom random = new(1);
        IStkPoly voicer;
        if (c.Model == "guitar")
        {
            voicer = new StkGuitar(c.Rate, random, c.Voices);   // its noise burst is made before srand, from the generator's first state
        }
        else
        {
            IStkInstrument[] voices = new IStkInstrument[c.Voices];
            for (int i = 0; i < voices.Length; i++) voices[i] = Make(c.Model, c.Rate, random);
            voicer = new StkVoicer(voices, c.Rate);
        }

        random.Seed(c.Seed);   // srand(seed) after the voices are made, as the harness does
        List<(long At, int Kind, int Index, int Order)> events = [];
        int order = 0;
        for (int n = 0; n < c.Notes.Count; n++)
        {
            events.Add((c.Notes[n].On, 2, n, order++));
            events.Add((c.Notes[n].Off, 1, n, order++));
        }

        for (int n = 0; n < c.Controls.Count; n++) events.Add((c.Controls[n].At, 0, n, order++));
        events = [.. events.OrderBy(e => e.At).ThenBy(e => e.Kind).ThenBy(e => e.Order)];
        long[] tags = new long[c.Notes.Count];
        double[] output = new double[c.Length];
        int next = 0;
        for (int i = 0; i < c.Length; i++)
        {
            while (next < events.Count && events[next].At == i)
            {
                (_, int kind, int index, _) = events[next++];
                if (kind == 2) tags[index] = voicer.NoteOn(c.Notes[index].Midi, c.Notes[index].Velocity);
                else if (kind == 1) voicer.NoteOff(tags[index], 64.0);
                else if (voicer is StkVoicer v) v.ControlChange(c.Controls[index].Number, c.Controls[index].Value);
                else ((StkGuitar)voicer).ControlChange(c.Controls[index].Number, c.Controls[index].Value);
            }

            output[i] = voicer.Tick();
        }

        return output;
    }

    // the instruments as the harness makes them (the same lowest frequencies)
    private static IStkInstrument Make(string model, int rate, StkRandom random) => model switch
    {
        "clarinet" => new StkClarinet(rate, random),
        "stifkarp" => new StkStifKarp(rate, random),
        "shakers" => new StkShakers(rate, random),
        "flute" => new StkFlute(rate, random, 8.0),
        "saxofony" => new StkSaxofony(rate, random, 8.0),
        "brass" => new StkBrass(rate, 8.0),
        "recorder" => new StkRecorder(rate, random),
        "blowbotl" => new StkBlowBotl(rate, random),
        "blowhole" => new StkBlowHole(rate, random, 8.0),
        "whistle" => new StkWhistle(rate, random),
        "bowed" => new StkBowed(rate, 8.0),
        "plucked" => new StkPlucked(rate, random, 10.0),
        "mandolin" => new StkMandolin(rate, 8.0),
        "sitar" => new StkSitar(rate, random, 8.0),
        _ => throw new ArgumentException(model),
    };
}
