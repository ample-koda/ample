using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Audio.Stk;

namespace Ample.Audio.Tests;

/// <summary>The physical block, group 2 (STK FM, modal, reverbs): defaults, option mappings and numbers worked out by hand from the STK formulas.</summary>
public sealed class PhysicalGroup2Tests
{
    private const int Rate = 44100;
    private static readonly JsonElement Template = JsonDocument.Parse(File.ReadAllText(Path.Combine(FindRoot(), "spec", "templates", "physical.json"))).RootElement;

    private static readonly string[] Fm = ["rhodey", "wurley", "tubebell", "beethree", "hevymetl", "percflut", "fmvoices"];

    private static readonly string[] Modal = ["modalbar", "bandedwg", "voicform", "mesh2d", "resonate"];

    public static TheoryData<string> FmModels() => [.. Fm];

    public static TheoryData<string> ModalModels() => [.. Modal];

    private static Dictionary<string, string> Defaults() =>
        Template.GetProperty("parameters").EnumerateArray().ToDictionary(p => p.GetProperty("name").GetString()!, p => p.GetProperty("default").GetString()!);

    // the text of a block with every default written, then the given options
    private static Func<string, string> Text(params (string Name, string Value)[] written)
    {
        Dictionary<string, string> d = Defaults();
        foreach ((string name, string value) in written) d[name] = value;
        return n => d.GetValueOrDefault(n, string.Empty);
    }

    private static double[] Play(Func<string, string> text, params PhysicalRenderer.Note[] notes)
    {
        double[] y = new double[Rate];
        PhysicalRenderer.Render(PhysicalRenderer.Knobs.Of(text), text, notes.Length > 0 ? notes : [new PhysicalRenderer.Note(0, Rate / 2, 62, 100)], Rate, 1, y);
        return y;
    }

    // one voice of STK's own, a note of 62 at velocity 100 held for half a second (the Voicer: frequency of the note, amplitude velocity / 128)
    private static double[] Stk(IStkInstrument voice)
    {
        StkVoicer voicer = new([voice], Rate);
        double[] y = new double[Rate];
        long tag = 0;
        for (int i = 0; i < y.Length; i++)
        {
            if (i == 0) tag = voicer.NoteOn(62, 100);
            if (i == Rate / 2) voicer.NoteOff(tag, 64);
            y[i] = voicer.Tick();
        }

        return y;
    }

    private static int FirstDifference(double[] a, double[] b)
    {
        for (int i = 0; i < Math.Min(a.Length, b.Length); i++)
        {
            if (BitConverter.DoubleToInt64Bits(a[i]) != BitConverter.DoubleToInt64Bits(b[i])) return i;
        }

        return a.Length == b.Length ? -1 : Math.Min(a.Length, b.Length);
    }

    [Theory]
    [MemberData(nameof(FmModels))]
    [MemberData(nameof(ModalModels))]
    public void Writing_every_default_is_the_same_as_leaving_it_out_and_is_stks_own_voice(string model)
    {
        Func<string, string> written = Text(("model", model), ("voices", "1")), empty = n => n switch { "model" => model, "voices" => "1", _ => string.Empty };
        double[] ours = Play(written);
        Assert.Equal(-1, FirstDifference(ours, Play(empty)));
        Assert.Equal(-1, FirstDifference(ours, Stk(G2Runner.Make(model, Rate, new StkRandom(1)))));   // auto sends no control: STK's own voice
        Assert.Contains(ours, v => Math.Abs(v) > 0.01);
    }

    [Theory]
    [InlineData("rhodey", "modulation", "50 %")]
    [InlineData("hevymetl", "crossfade", "50 %")]
    [InlineData("beethree", "modulation", "50 %")]
    public void Fifty_percent_is_stks_own_control(string model, string option, string value)
    {
        // control 2 and 4 of FM: value / 128 x 2, so 64 (50 %) is the 1.0 STK starts with
        Func<string, string> auto = Text(("model", model), ("voices", "1")), half = Text(("model", model), ("voices", "1"), (option, value));
        Assert.Equal(-1, FirstDifference(Play(auto), Play(half)));
    }

    [Theory]
    [InlineData("modulation", 2)]
    [InlineData("crossfade", 4)]
    [InlineData("vibrato", 1)]
    public void A_written_fm_option_is_its_stk_control(string option, int control)
    {
        StkRhodey stk = new(Rate);
        stk.ControlChange(control, 0.3 * 128);
        double[] ours = Play(Text(("model", "rhodey"), ("voices", "1"), (option, "30 %")));
        Assert.Equal(-1, FirstDifference(ours, Stk(stk)));
        Assert.NotEqual(-1, FirstDifference(ours, Play(Text(("model", "rhodey"), ("voices", "1")))));
    }

    [Fact]
    public void The_fm_gain_levels_and_the_first_attack_step_are_the_stk_formulas()
    {
        // FM: fmGains_[99] = 1, each level down 0.933033 times the one above: level 90 is 0.933033^9; an ADSR attack of 1 ms at 48 kHz is 1/48 per sample
        Assert.Equal(0.535886775016, FmLevel(90), 12);
        StkAdsr adsr = new(48000);
        adsr.SetAllTimes(0.001, 1.5, 0.0, 0.04);
        adsr.KeyOn();
        Assert.Equal(0.0208333333333, adsr.Tick(), 12);
        Assert.Equal(0.0416666666667, adsr.Tick(), 12);
    }

    [Fact]
    public void The_template_lists_every_group_2_model()
    {
        JsonElement model = Template.GetProperty("parameters").EnumerateArray().Single(x => x.GetProperty("name").GetString() == "model");
        string[] options = [.. model.GetProperty("options").EnumerateArray().Select(o => o.GetString()!)];
        foreach (string m in Fm.Concat(Modal))
        {
            Assert.Contains(m, options);
            Assert.True(PhysicalModels.All.ContainsKey(m), m);
            Assert.Contains(m + ":", model.GetProperty("doc").GetString()!, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("modalbar", "hardness", 2)]
    [InlineData("modalbar", "position", 4)]
    [InlineData("modalbar", "stick", 8)]
    [InlineData("modalbar", "vibrato", 1)]
    [InlineData("bandedwg", "pressure", 2)]
    [InlineData("voicform", "vowel", 4)]
    [InlineData("voicform", "noise", 2)]
    [InlineData("voicform", "vibrato", 1)]
    [InlineData("mesh2d", "position", 1)]
    [InlineData("resonate", "resonance", 4)]
    public void A_written_modal_option_is_its_stk_control(string model, string option, int control)
    {
        IStkInstrument stk = G2Runner.Make(model, Rate, new StkRandom(1));
        stk.ControlChange(control, 0.3 * 128);
        double[] ours = Play(Text(("model", model), ("voices", "1"), (option, "30 %")));
        Assert.Equal(-1, FirstDifference(ours, Stk(stk)));
        Assert.NotEqual(-1, FirstDifference(ours, Play(Text(("model", model), ("voices", "1")))));
    }

    [Fact]
    public void A_preset_is_the_stk_preset_and_a_preset_of_the_other_model_is_auto()
    {
        StkModalBar vibraphone = new(Rate);
        vibraphone.SetPreset(1);
        vibraphone.SetVibratoRate(3);
        Assert.Equal(-1, FirstDifference(Play(Text(("model", "modalbar"), ("voices", "1"), ("preset", "vibraphone"), ("vibrato-rate", "3"))), Stk(vibraphone)));
        StkBandedWG glass = new(Rate);
        glass.SetPreset(2);
        Assert.Equal(-1, FirstDifference(Play(Text(("model", "bandedwg"), ("voices", "1"), ("preset", "glass"))), Stk(glass)));
        Assert.Equal(-1, FirstDifference(Play(Text(("model", "modalbar"), ("voices", "1"), ("preset", "glass"))), Play(Text(("model", "modalbar"), ("voices", "1")))));
    }

    [Fact]
    public void A_mesh_size_writes_both_sides_and_80_percent_is_the_own_10_by_10()
    {
        // size: (ushort)(value x 10 + 2) junctions a side; 80 % gives 10, the size STK's demo makes
        Assert.Equal(-1, FirstDifference(Play(Text(("model", "mesh2d"), ("voices", "1"), ("size", "80 %"))), Play(Text(("model", "mesh2d"), ("voices", "1")))));
        StkMesh2D small = new(10, 10);
        small.ControlChange(2, 0.3 * 128);
        small.ControlChange(4, 0.3 * 128);
        Assert.Equal(-1, FirstDifference(Play(Text(("model", "mesh2d"), ("voices", "1"), ("size", "30 %"))), Stk(small)));
    }

    [Fact]
    public void The_resonance_filter_and_the_stick_hardness_are_the_stk_formulas()
    {
        // BiQuad setResonance(4000 Hz, 0.95, normalize) at 48 kHz: a2 = 0.9025, a1 = -1.9 cos(pi / 6), b0 = 0.5 - 0.5 a2 = 0.04875, b2 = -b0;
        // its impulse response by hand: 0.04875, 0.04875 x 1.64544826719 = 0.0802156030255, -0.04875 + 0.0879937500 = 0.03924375
        StkReso reso = new(48000);
        reso.SetResonance(4000, 0.95, true);
        Assert.Equal(0.04875, reso.Tick(1), 12);
        Assert.Equal(0.0802156030255, reso.Tick(0), 12);
        Assert.Equal(0.03924375, reso.Tick(0), 12);

        // modalbar hardness 50 %: master gain 0.1 + 1.8 x 0.5 = 1, so a struck bar at hardness 50 % is 1 / (0.1 + 1.8 x 0.25) times one at 25 % at the first sample
        StkModalBar half = new(Rate), quarter = new(Rate);
        half.SetStickHardness(0.5);
        quarter.SetStickHardness(0.25);
        half.NoteOn(440, 1.0);
        quarter.NoteOn(440, 1.0);
        double a = half.Tick(), b = quarter.Tick();
        Assert.NotEqual(0.0, a);
        Assert.Equal(1.0 / 0.55, a / b, 9);
    }

    [Fact]
    public void The_reverbs_start_dry_and_scale_their_delays_to_odd_primes()
    {
        // the first sample of an impulse is the dry part only: (1 - mix) x 1; JCRev scales its left output by 0.7 (mix 0.3: 0.49), NRev mix 0.3: 0.7, PRCRev mix 0.5: 0.5
        Assert.Equal(0.49, new StkJCRev(48000).Tick(1.0), 15);
        Assert.Equal(0.7, new StkNRev(48000).Tick(1.0), 15);
        StkPRCRev prc = new(44100);
        Assert.Equal(0.5, prc.Tick(1.0), 15);
        Assert.Equal(0.5, prc.Right, 15);

        // JCRev at 48 kHz: floor(48000 / 44100 x 1116) = 1214, odd 1215 = 5 x 243, next odd prime 1217
        Assert.True(StkReverb.IsPrime(1217));
        Assert.False(StkReverb.IsPrime(1215));
        Assert.False(StkReverb.IsPrime(1219));   // 23 x 53
    }

    private static double FmLevel(int level) => FmProbe.Level(level);

    private sealed class FmProbe(int rate) : StkFm(rate)
    {
        public static double Level(int level) => FmGains[level];

        public override void NoteOn(double frequency, double amplitude)
        {
        }

        public override double Tick() => 0;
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
