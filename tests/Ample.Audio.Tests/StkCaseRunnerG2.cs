using System.Globalization;
using Ample.Audio.Stk;

namespace Ample.Audio.Tests;

/// <summary>
/// Runs the cases of spec-tests/physical/stk-cases-g2.txt (FM, modal, reverbs) on the C# port, as tools/stk-reference/harness-g2.cpp runs them on
/// STK: the same voices, controls at the same samples (controls, then note-offs, then note-ons), the same seed.
/// </summary>
internal static class G2Runner
{
    // the reverb cases: T60 in seconds, the effect mix (below 0: STK's own) and the input (impulse, or a burst of 4000 noise samples)
    private static readonly Dictionary<string, (double T60, double Mix, string Input)> ReverbCases = [];

    /// <summary>Gets the models that are reverbs: a case of one renders left and right interleaved.</summary>
    public static string[] Reverbs { get; } = ["jcrev", "nrev", "prcrev"];

    public static List<StkCaseRunner.Case> Read(string path)
    {
        string name = string.Empty;
        foreach (string raw in File.ReadAllLines(path))
        {
            string[] w = raw.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (w.Length < 2) continue;
            double D(int i) => double.Parse(w[i], CultureInfo.InvariantCulture);
            if (w[0] == "case") name = w[1];
            else if (w[0] == "reverb") ReverbCases[name] = (D(1), D(2), ReverbCases.GetValueOrDefault(name, (1, -1, "impulse")).Input);
            else if (w[0] == "input") ReverbCases[name] = ReverbCases.GetValueOrDefault(name, (1, -1, "impulse")) with { Input = w[1] };
        }

        return StkCaseRunner.Read(path);
    }

    /// <summary>A reverb of STK at a rate and T60.</summary>
    public static StkReverb MakeReverb(string model, int rate, double t60) => model switch
    {
        "jcrev" => new StkJCRev(rate, t60),
        "nrev" => new StkNRev(rate, t60),
        "prcrev" => new StkPRCRev(rate, t60),
        _ => throw new ArgumentException($"unknown reverb {model}", nameof(model)),
    };

    // a reverb case as the harness runs it: srand(seed), the input, then left and right of each sample
    private static double[] RenderReverb(StkCaseRunner.Case c)
    {
        (double t60, double mix, string input) = ReverbCases[c.Name];
        StkReverb reverb = MakeReverb(c.Model, c.Rate, t60);
        if (mix >= 0) reverb.Mix = mix;
        StkRandom random = new(c.Seed);
        double[] output = new double[c.Length * 2];
        for (int i = 0; i < c.Length; i++)
        {
            double x = input == "impulse" ? (i == 0 ? 1.0 : 0.0) : i < 4000 ? random.Noise() : 0.0;
            output[2 * i] = reverb.Tick(x);
            output[(2 * i) + 1] = reverb.Right;
        }

        return output;
    }

    /// <summary>A voice of a model as STK makes it (no control is sent).</summary>
    public static IStkInstrument Make(string model, int rate, StkRandom random) => model switch
    {
        "rhodey" => new StkRhodey(rate),
        "wurley" => new StkWurley(rate),
        "tubebell" => new StkTubeBell(rate),
        "beethree" => new StkBeeThree(rate),
        "hevymetl" => new StkHevyMetl(rate),
        "percflut" => new StkPercFlut(rate),
        "fmvoices" => new StkFmVoices(rate),
        "modalbar" => new StkModalBar(rate),
        "bandedwg" => new StkBandedWG(rate),
        "voicform" => new StkVoicForm(rate, random),
        "mesh2d" => new StkMesh2D(10, 10),
        "resonate" => new StkResonate(rate, random),
        _ => throw new ArgumentException($"unknown model {model}", nameof(model)),
    };

    /// <summary>Renders a case: mono samples.</summary>
    public static double[] Render(StkCaseRunner.Case c)
    {
        if (Reverbs.Contains(c.Model)) return RenderReverb(c);
        StkRandom random = new(1);
        IStkInstrument[] voices = new IStkInstrument[c.Voices];
        for (int i = 0; i < voices.Length; i++) voices[i] = Make(c.Model, c.Rate, random);
        random.Seed(c.Seed);   // srand(seed) after the voices are made, as the harness does
        StkVoicer voicer = new(voices, c.Rate);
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
                else voicer.ControlChange(c.Controls[index].Number, c.Controls[index].Value);
            }

            output[i] = voicer.Tick();
        }

        return output;
    }
}
