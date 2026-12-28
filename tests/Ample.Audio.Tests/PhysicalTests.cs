using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Audio.Stk;

namespace Ample.Audio.Tests;

/// <summary>The physical block (STK clarinet, stifkarp, shakers): options against numbers worked out by hand from the STK formulas.</summary>
public sealed class PhysicalTests
{
    private const int Rate = 44100;
    private static readonly JsonElement Template = JsonDocument.Parse(File.ReadAllText(Path.Combine(FindRoot(), "spec", "templates", "physical.json"))).RootElement;

    // tuning is left out: the renderer gives each voice the tuning of its song's version (PhysicalTuningPinTests); a model made alone plays STK's lengths
    private static Dictionary<string, string> Defaults() =>
        Template.GetProperty("parameters").EnumerateArray()
            .Where(p => p.GetProperty("name").GetString() != "tuning")
            .ToDictionary(p => p.GetProperty("name").GetString()!, p => p.GetProperty("default").GetString()!);

    // the text of a block with every default written, then the given options
    private static Func<string, string> Text(params (string Name, string Value)[] written)
    {
        Dictionary<string, string> d = Defaults();
        foreach ((string name, string value) in written) d[name] = value;
        return n => d.GetValueOrDefault(n, string.Empty);
    }

    private static IStkInstrument Voice(Func<string, string> text) => PhysicalModels.All[text("model")].Make(text, Rate, new StkRandom(1));

    private static double[] Play(Func<string, string> text, ulong seed = 1, double seconds = 1.0, double[]? pressure = null, params PhysicalRenderer.Note[] notes)
    {
        double[] y = new double[(int)(seconds * Rate)];
        PhysicalRenderer.Render(PhysicalRenderer.Knobs.Of(text), text, notes.Length > 0 ? notes : [new PhysicalRenderer.Note(0, Rate / 2, 62, 100)], Rate, seed, y, pressure);
        return y;
    }

    private static double Rms(double[] a, int from, int count) => Math.Sqrt(a.Skip(from).Take(count).Sum(v => v * v) / count);

    private static int FirstDifference(double[] a, double[] b)
    {
        for (int i = 0; i < Math.Min(a.Length, b.Length); i++)
        {
            if (BitConverter.DoubleToInt64Bits(a[i]) != BitConverter.DoubleToInt64Bits(b[i])) return i;
        }

        return a.Length == b.Length ? -1 : Math.Min(a.Length, b.Length);
    }

    [Theory]
    [InlineData("clarinet")]
    [InlineData("stifkarp")]
    [InlineData("shakers")]
    public void Writing_every_default_is_the_same_as_leaving_it_out(string model)
    {
        Func<string, string> written = Text(("model", model)), empty = n => n == "model" ? model : string.Empty;
        Assert.Equal(PhysicalRenderer.Knobs.Of(empty), PhysicalRenderer.Knobs.Of(written));
        Assert.Equal(-1, FirstDifference(Play(written), Play(empty)));
    }

    [Fact]
    public void The_template_and_the_renderer_name_the_same_shaker_instruments_and_models()
    {
        JsonElement[] p = [.. Template.GetProperty("parameters").EnumerateArray()];
        Assert.Equal(PhysicalModels.ShakerInstruments, p.Single(x => x.GetProperty("name").GetString() == "instrument").GetProperty("options")
            .EnumerateArray().Select(o => o.GetString()!));
        Assert.Equal(PhysicalModels.All.Keys.Order(), p.Single(x => x.GetProperty("name").GetString() == "model").GetProperty("options")
            .EnumerateArray().Select(o => o.GetString()!).Order());
        Assert.Equal(PhysicalRenderer.Type, Template.GetProperty("id").GetString());
    }

    [Fact]
    public void Clarinet_options_are_the_stk_controls()
    {
        StkClarinet c = (StkClarinet)Voice(Text(("reed", "75 %"), ("noise", "25 %"), ("vibrato", "50 %")));
        Assert.Equal(-0.245, c.ReedSlope, 1e-15);   // -0.44 + 0.26 x 0.75
        Assert.Equal(0.1, c.NoiseGain, 1e-15);      // 0.4 x 0.25
        Assert.Equal(0.25, c.VibratoGain, 1e-15);   // 0.5 x 0.5
    }

    [Fact]
    public void Auto_is_the_clarinet_s_own_setting()
    {
        StkClarinet c = (StkClarinet)Voice(Text());
        Assert.Equal(-0.2996, c.ReedSlope, 1e-15);  // reed 54 %: -0.44 + 0.26 x 0.54
        Assert.Equal(0.2, c.NoiseGain, 1e-15);      // noise 50 %
        Assert.Equal(0.1, c.VibratoGain, 1e-15);    // vibrato 20 %
    }

    [Fact]
    public void Stifkarp_options_are_the_stk_controls()
    {
        StkStifKarp s = (StkStifKarp)Voice(Text(("model", "stifkarp"), ("pickup", "25 %"), ("sustain", "90 %"), ("stiffness", "40 %")));
        Assert.Equal(0.25, s.PickupPosition, 1e-15);
        Assert.Equal(0.997, s.BaseLoopGain, 1e-15);   // 0.97 + 0.03 x 0.9
        Assert.Equal(0.96, s.Stretching, 1e-15);      // 0.9 + 0.1 x (1 - 0.4)
        s.NoteOn(440, 0.5);
        Assert.Equal(0.997 + (440 * 0.000005), s.LoopGain, 1e-15);
        s.NoteOff(0.5);
        Assert.Equal(0.25, s.LoopGain, 1e-15);        // (1 - 0.5) x 0.5
    }

    [Fact]
    public void Shaker_options_are_the_stk_controls()
    {
        StkShakers s = (StkShakers)Voice(Text(("model", "shakers"), ("decay", "75 %"), ("objects", "100")));
        Assert.Equal(0, s.Type);
        Assert.Equal(0.999485, s.SystemDecay, 1e-15);                   // 0.999 + 2 x 0.25 x 0.97 x (1 - 0.999)
        Assert.Equal(Math.Log(100) * 4.0 / 100, s.CurrentGain, 1e-12);  // ln(objects) x gain of the maracas / objects
        s.NoteOn(StkVoicer.Frequency(StkShakers.TypeNote(0)), 1.0);
        Assert.Equal(0.1, s.Energy, 1e-15);                              // a note of amplitude 1 (velocity 128 / 128) adds 0.1
    }

    [Fact]
    public void Each_instrument_keeps_its_type_through_its_notes_and_sounds()
    {
        for (int t = 0; t < PhysicalModels.ShakerInstruments.Count; t++)
        {
            StkShakers s = new(Rate, new StkRandom(3), t);
            s.NoteOn(StkVoicer.Frequency(StkShakers.TypeNote(t)), 1.0);
            Assert.Equal(t, s.Type);
            // water drips at random with 10 objects: two notes stay dry for about 4 seeds in 10 (as in STK); 100 objects drip on every seed tried
            string objects = PhysicalModels.ShakerInstruments[t] == "water" ? "100" : "auto";
            double[] y = Play(Text(("model", "shakers"), ("instrument", PhysicalModels.ShakerInstruments[t]), ("energy", "1000 %"), ("objects", objects)), 1, 1.0, null,
                new PhysicalRenderer.Note(0, Rate, 60, 127), new PhysicalRenderer.Note(Rate / 4, Rate / 2, 60, 127));
            Assert.True(y.Max(Math.Abs) > 1e-4, PhysicalModels.ShakerInstruments[t]);
            Assert.All(y, v => Assert.True(double.IsFinite(v)));
        }
    }

    [Theory]
    [InlineData("clarinet")]
    [InlineData("stifkarp")]
    [InlineData("shakers")]
    public void A_seed_repeats_and_another_seed_differs(string model)
    {
        Func<string, string> k = Text(("model", model));
        double[] a = Play(k, 5), b = Play(k, 5), c = Play(k, 6);
        Assert.Equal(-1, FirstDifference(a, b));
        Assert.NotEqual(-1, FirstDifference(a, c));
        Assert.True(Rms(a, 0, Rate / 2) > 1e-4);
    }

    [Fact]
    public void A_pressure_curve_holds_the_breath_of_every_held_note()
    {
        Func<string, string> k = Text();
        double[] none = Play(k, 1, 1.0, [.. Enumerable.Repeat(0.0, Rate)]), full = Play(k, 1, 1.0, [.. Enumerable.Repeat(80.0, Rate)]);
        Assert.Equal(0, none.Max(Math.Abs));   // no breath: no sound
        Assert.True(Rms(full, Rate / 8, Rate / 4) > 0.05);
    }

    [Fact]
    public void A_fixed_pressure_differs_from_the_pressure_of_the_velocity()
    {
        double[] velocity = Play(Text()), fixedPressure = Play(Text(("pressure", "95 %")));
        Assert.NotEqual(-1, FirstDifference(velocity, fixedPressure));
        Assert.Null(PhysicalRenderer.Knobs.Of(Text(("pressure", "auto(1:50, 2:90)"))).Pressure);   // a curve is read per sample by the block, not as a fixed pressure
        Assert.Equal(0.95, PhysicalRenderer.Knobs.Of(Text(("pressure", "95 %"))).Pressure);
    }

    [Fact]
    public void A_voice_is_free_and_silent_two_tenths_of_a_second_after_its_note()
    {
        double[] y = Play(Text(("model", "stifkarp")), 1, 1.0, null, new PhysicalRenderer.Note(0, Rate / 4, 50, 100));
        Assert.True(Rms(y, 0, Rate / 4) > 1e-3);
        Assert.Equal(0, y.Skip((Rate / 4) + (Rate / 5) + 1).Max(Math.Abs));
    }

    [Fact]
    public void Rendering_allocates_nothing_per_sample()
    {
        Func<string, string> text = Text(("voices", "8"));
        PhysicalRenderer.Knobs k = PhysicalRenderer.Knobs.Of(text);
        PhysicalRenderer.Note[] notes = [.. Enumerable.Range(0, 8).Select(i => new PhysicalRenderer.Note(i * 1000, Rate * 3, 50 + i, 100))];
        double[] shortRun = new double[Rate], longRun = new double[4 * Rate];
        PhysicalRenderer.Render(k, text, notes, Rate, 1, shortRun);
        long before = GC.GetAllocatedBytesForCurrentThread();
        PhysicalRenderer.Render(k, text, notes, Rate, 1, shortRun);
        long one = GC.GetAllocatedBytesForCurrentThread() - before;
        before = GC.GetAllocatedBytesForCurrentThread();
        PhysicalRenderer.Render(k, text, notes, Rate, 1, longRun);
        long four = GC.GetAllocatedBytesForCurrentThread() - before;
        // a collection beside it can add a piece of 8 KB to each count (AudioThreadBytes); one byte a sample would be 132,300
        Assert.True(Math.Abs(four - one) < 4 * global::Ample.Testing.AudioThreadBytes.Quantum, $"1 s: {one} bytes, 4 s: {four} bytes");
    }

    private static string FindRoot()
    {
        return global::Ample.Testing.RepoRoot.Folder;
    }
}
