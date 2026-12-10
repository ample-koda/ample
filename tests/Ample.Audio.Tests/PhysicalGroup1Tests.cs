using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Audio.Stk;

namespace Ample.Audio.Tests;

/// <summary>
/// The physical block, group 1 (STK flute, saxofony, brass, recorder, blowbotl, blowhole, whistle, bowed, plucked, sitar, mandolin, guitar):
/// options against numbers worked out by hand from the STK formulas, defaults against the instruments as STK builds them.
/// </summary>
public sealed class PhysicalGroup1Tests
{
    private const int Rate = 44100;
    private static readonly string[] Models = ["flute", "saxofony", "brass", "recorder", "blowbotl", "blowhole", "whistle", "bowed", "plucked", "sitar", "mandolin", "guitar"];
    private static readonly string[] Breath = ["flute", "saxofony", "brass", "recorder", "blowbotl", "blowhole", "whistle", "bowed"];
    private static readonly JsonElement Template = JsonDocument.Parse(File.ReadAllText(Path.Combine(FindRoot(), "spec", "templates", "physical.json"))).RootElement;

    public static TheoryData<string> AllModels() => [.. Models];

    public static TheoryData<string> BreathModels() => [.. Breath];

    [Theory]
    [MemberData(nameof(AllModels))]
    public void Writing_every_default_is_the_same_as_leaving_it_out(string model)
    {
        Func<string, string> written = Text(("model", model)), empty = n => n == "model" ? model : string.Empty;
        Assert.Equal(PhysicalRenderer.Knobs.Of(empty), PhysicalRenderer.Knobs.Of(written));
        Assert.Equal(-1, FirstDifference(Play(written), Play(empty)));
    }

    [Theory]
    [MemberData(nameof(AllModels))]
    public void Every_model_sounds_finite_and_repeats_with_its_seed(string model)
    {
        Func<string, string> text = Text(("model", model));
        double[] a = Play(text, 5), b = Play(text, 5);
        Assert.Equal(-1, FirstDifference(a, b));
        Assert.True(Rms(a, 0, Rate / 2) > 1e-4, model);
        Assert.All(a, v => Assert.True(double.IsFinite(v)));
    }

    [Theory]
    [InlineData("flute")]
    [InlineData("recorder")]
    [InlineData("plucked")]
    [InlineData("sitar")]
    [InlineData("guitar")]
    public void A_model_with_noise_differs_with_another_seed(string model)
    {
        Func<string, string> text = Text(("model", model));
        Assert.NotEqual(-1, FirstDifference(Play(text, 5), Play(text, 6)));
    }

    [Theory]
    [MemberData(nameof(BreathModels))]
    public void A_pressure_curve_of_zero_keeps_every_breath_model_silent(string model)
    {
        double[] y = Play(Text(("model", model)), 1, 0.5, [.. Enumerable.Repeat(0.0, Rate / 2)]);
        Assert.Equal(0, y.Max(Math.Abs));
    }

    [Fact]
    public void The_template_lists_every_model_of_the_renderer()
    {
        JsonElement model = Template.GetProperty("parameters").EnumerateArray().Single(p => p.GetProperty("name").GetString() == "model");
        string[] listed = [.. model.GetProperty("options").EnumerateArray().Select(o => o.GetString()!)];
        Assert.All(Models, m => Assert.Contains(m, listed));
        Assert.All(Models, m => Assert.True(PhysicalModels.All.ContainsKey(m), m));
    }

    [Fact]
    public void Auto_and_the_defaults_are_the_instruments_as_stk_builds_them()
    {
        StkFlute f = (StkFlute)Voice(Text(("model", "flute")));
        Assert.Equal((0.15, 0.05, 0.32), (f.NoiseGain, f.VibratoGain, f.JetRatio));
        StkSaxofony s = (StkSaxofony)Voice(Text(("model", "saxofony")));
        Assert.Equal((0.3, 0.7, 0.2, 0.2, 0.1), (s.ReedSlope, s.ReedOffset, s.Position, s.NoiseGain, s.VibratoGain));
        StkRecorder r = (StkRecorder)Voice(Text(("model", "recorder")));
        Assert.Equal((0.2, 0.0, 1.0, 500.0), (r.NoiseGain, r.VibratoGain, r.Softness, r.BreathCutoff));
        StkBlowBotl b = (StkBlowBotl)Voice(Text(("model", "blowbotl")));
        Assert.Equal((20.0, 0.0), (b.NoiseGain, b.VibratoGain));
        StkBlowHole h = (StkBlowHole)Voice(Text(("model", "blowhole")));
        Assert.Equal((-0.3, 0.2, 0.0), (h.ReedSlope, h.NoiseGain, h.VentGain));
        StkWhistle w = (StkWhistle)Voice(Text(("model", "whistle")));
        Assert.Equal((0.125, 0.5, 0.5, 0.25), (w.NoiseGain, w.FippleFreqMod, w.FippleGainMod, w.BlowFreqMod));
        StkBowed bow = (StkBowed)Voice(Text(("model", "bowed")));
        Assert.Equal((false, 3.0, 0.127236, 0.0), (bow.BowDown, bow.BowSlope, bow.BetaRatio, bow.VibratoGain));   // the bow is down from the first note on
        StkMandolin m = (StkMandolin)Voice(Text(("model", "mandolin")));
        Assert.Equal((0, 0.995, 0.995, 0.4), (m.Mic, m.Detuning, m.LoopGain, m.PluckPosition));
        StkGuitar g = Guitar(Text(("model", "guitar")));
        Assert.Equal((0.01, 0.4), (g.CouplingGain, g.PluckPosition));
    }

    [Fact]
    public void Wind_options_are_the_stk_controls()
    {
        StkFlute f = (StkFlute)Voice(Text(("model", "flute"), ("jet", "75 %"), ("noise", "50 %"), ("vibrato", "25 %")));
        Assert.Equal(0.44, f.JetRatio, 1e-15);         // 0.08 + 0.48 x 0.75
        Assert.Equal(0.2, f.NoiseGain, 1e-15);         // 0.4 x 0.5
        Assert.Equal(0.1, f.VibratoGain, 1e-15);       // 0.4 x 0.25
        StkSaxofony s = (StkSaxofony)Voice(Text(("model", "saxofony"), ("reed", "75 %"), ("aperture", "0 %"), ("blow-position", "50 %")));
        Assert.Equal(0.4, s.ReedSlope, 1e-15);         // 0.1 + 0.4 x 0.75
        Assert.Equal(0.4, s.ReedOffset, 1e-15);        // 0.4 + 0.6 x 0
        Assert.Equal(0.5, s.Position, 1e-15);
        StkRecorder r = (StkRecorder)Voice(Text(("model", "recorder"), ("softness", "25 %"), ("breath-cutoff", "1000 Hz"), ("noise", "60 %")));
        Assert.Equal((0.5, 1000.0), (r.Softness, r.BreathCutoff));   // psi 2 x 0.25
        Assert.Equal(0.6, r.NoiseGain, 1e-15);
        StkBlowBotl b = (StkBlowBotl)Voice(Text(("model", "blowbotl"), ("noise", "50 %")));
        Assert.Equal(15.0, b.NoiseGain, 1e-12);        // 30 x 0.5
        StkBlowHole h = (StkBlowHole)Voice(Text(("model", "blowhole"), ("vent", "100 %"), ("tonehole", "0 %"), ("reed", "100 %")));
        Assert.Equal(-347.23 / (347.23 + (2.0 * Rate * 0.105)), h.VentGain, 1e-9);   // psi = 2 rb^2 te / r_rh^2 = 0.105
        Assert.Equal(0.9995, h.ToneholeCoefficient, 1e-15);
        Assert.Equal(-0.18, h.ReedSlope, 1e-15);       // -0.44 + 0.26
        StkWhistle w = (StkWhistle)Voice(Text(("model", "whistle"), ("blow-pitch", "100 %"), ("fipple-pitch", "10 %"), ("fipple-gain", "90 %")));
        Assert.Equal((0.5, 0.1, 0.9), (w.BlowFreqMod, w.FippleFreqMod, w.FippleGainMod));
    }

    [Fact]
    public void The_lip_and_the_slide_of_brass_follow_every_note()
    {
        IStkInstrument voice = Voice(Text(("model", "brass"), ("lip", "75 %"), ("slide", "100 %")));
        voice.NoteOn(220.0, 0.8);
        StkBrass b = Assert.IsType<StkBrass>(voice.GetType().GetProperty("Inner")!.GetValue(voice));
        Assert.Equal(440.0, b.Lip, 1e-9);                                  // 220 x 4^(2 x 0.75 - 1)
        Assert.Equal(((Rate / 220.0 * 2.0) + 3.0) * 1.5, b.Slide, 1e-9);  // the note's length x (0.5 + 1)
        voice.NoteOn(330.0, 0.8);
        Assert.Equal(660.0, b.Lip, 1e-9);
    }

    [Fact]
    public void String_options_are_the_stk_controls()
    {
        StkBowed bow = (StkBowed)Voice(Text(("model", "bowed"), ("bow-pressure", "0 %"), ("bow-position", "50 %"), ("vibrato", "50 %")));
        Assert.False(bow.BowDown);                     // 0 % lifts the bow
        Assert.Equal((5.0, 0.5, 0.2), (bow.BowSlope, bow.BetaRatio, bow.VibratoGain));
        StkMandolin m = (StkMandolin)Voice(Text(("model", "mandolin"), ("detune", "50 %"), ("mic", "5"), ("sustain", "50 %"), ("pickup", "25 %")));
        Assert.Equal((4, 0.25), (m.Mic, m.PluckPosition));
        Assert.Equal(0.95, m.Detuning, 1e-15);         // 1 - 0.1 x 0.5
        Assert.Equal(0.985, m.LoopGain, 1e-15);        // 0.97 + 0.03 x 0.5
        StkGuitar g = Guitar(Text(("model", "guitar"), ("coupling", "100 %"), ("pickup", "25 %")));
        Assert.Equal(0.015, g.CouplingGain, 1e-15);    // 1.5 x 0.01 x 1
        Assert.Equal(0.25, g.PluckPosition);
    }

    [Fact]
    public void Guitar_notes_go_to_the_strings_in_turn_and_a_replucked_string_ignores_the_old_note_off()
    {
        StkGuitar g = new(Rate, new StkRandom(1), 2);
        long a = g.NoteOn(40, 100), b = g.NoteOn(45, 100);
        Assert.Equal((a, b), (g.Tag(0), g.Tag(1)));
        long c = g.NoteOn(50, 100);                    // string 0 again
        Assert.Equal(c, g.Tag(0));
        g.NoteOff(a, 64);                              // a no longer plays: string 0 keeps ringing
        Assert.True(g.IsHeld(0));
        g.NoteOff(c, 64);
        Assert.False(g.IsHeld(0));
        Assert.True(g.IsHeld(1));
        Assert.Null(g.Voice(0));
    }

    private static Dictionary<string, string> Defaults() =>
        Template.GetProperty("parameters").EnumerateArray().ToDictionary(p => p.GetProperty("name").GetString()!, p => p.GetProperty("default").GetString()!);

    private static Func<string, string> Text(params (string Name, string Value)[] written)
    {
        Dictionary<string, string> d = Defaults();
        foreach ((string name, string value) in written) d[name] = value;
        return n => d.GetValueOrDefault(n, string.Empty);
    }

    private static IStkInstrument Voice(Func<string, string> text) => PhysicalModels.All[text("model")].Make(text, Rate, new StkRandom(1));

    private static StkGuitar Guitar(Func<string, string> text) => (StkGuitar)PhysicalModels.All["guitar"].Poly!(text, Rate, new StkRandom(1), 6);

    private static double[] Play(Func<string, string> text, ulong seed = 1, double seconds = 1.0, double[]? pressure = null)
    {
        double[] y = new double[(int)(seconds * Rate)];
        PhysicalRenderer.Note[] notes = [new PhysicalRenderer.Note(0, Rate / 2, 62, 100), new PhysicalRenderer.Note(Rate / 8, Rate / 4, 69, 90)];
        PhysicalRenderer.Render(PhysicalRenderer.Knobs.Of(text), text, notes, Rate, seed, y, pressure);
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

    private static string FindRoot()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "spec-tests")) && Directory.Exists(Path.Combine(dir.FullName, "src"))) return dir.FullName;
        }

        throw new DirectoryNotFoundException("AMPLE folder not found");
    }
}
