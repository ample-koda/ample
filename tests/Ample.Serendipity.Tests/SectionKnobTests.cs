using System.IO;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

public sealed class SectionKnobTests
{
    private const string Song = "composition \"s\" { ample 1  tempo 100  master-seed 1 }\n\nreverb hall {\n  mix 30 %\n  room { type hall  time 2.8 s  predelay 25 ms }\n  tone { colour -20 % }\n}\n\n"
        + "width wide {\n  image { width 400  mono-below 150 Hz }\n}\n";

    private static readonly SpecData Spec = LoadSpec();

    private static SpecData LoadSpec()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return SpecRoot.At(dir ?? throw new DirectoryNotFoundException("spec")).LoadSpecData();
    }

    private static AmpleDocument Parse(string text)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        return Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false });
    }

    [Fact]
    public void A_row_carries_unit_range_and_default_from_the_template()
    {
        BlockNode hall = Parse(Song).Blocks.Single(b => b.Name == "hall");
        IReadOnlyList<SectionRow> rows = SectionRows.Of(hall, Spec.Templates["reverb"]).SelectMany(g => g.Rows).ToList();
        SectionRow time = rows.Single(r => r.Path == "room.time");
        Assert.Equal(("s", 0.1, 20.0, "1.5 s"), (time.Unit, time.Min, time.Max, time.Default));
        Assert.True(time.HasSlider);
        Assert.False(rows.Single(r => r.Path == "room.type").HasSlider);   // a choice has a combo box
        Assert.True(rows.Single(r => r.Path == "tone.colour").HasSlider);
    }

    [Fact]
    public void The_width_of_a_width_block_has_a_slider_when_it_is_a_number_and_mid_shows_its_default()
    {
        BlockNode wide = Parse(Song).Blocks.Single(b => b.Name == "wide");
        IReadOnlyList<SectionRow> rows = SectionRows.Of(wide, Spec.Templates["width"]).SelectMany(g => g.Rows).ToList();
        SectionRow width = rows.Single(r => r.Path == "image.width");
        Assert.True(width.HasSlider);
        Assert.Equal((0.0, 1000.0), (width.Min, width.Max));
        SectionRow mid = rows.Single(r => r.Path == "image.mid");
        Assert.Equal("100 %", mid.Default);
        Assert.Equal(string.Empty, mid.Value);
    }

    [Fact]
    public void A_range_of_hours_has_no_slider()
    {
        const string sampler = "composition \"s\" { ample 1  tempo 100  master-seed 1 }\n\nsampler p {\n  play { start 80 ms }\n}\n";
        BlockNode p = Parse(sampler).Blocks.Single(b => b.Name == "p");
        SectionRow start = SectionRows.Of(p, Spec.Templates["sampler"]).SelectMany(g => g.Rows).Single(r => r.Path == "play.start");
        Assert.False(start.HasSlider);
    }

    [Fact]
    public void A_loop_inside_a_zone_shows_its_options_and_values()
    {
        const string sampler = "composition \"s\" { ample 1  tempo 100  master-seed 1 }\n\nsampler p {\n  zone 1 {\n    file a.wav\n    loop { mode forward  start 200 ms }\n  }\n}\n";
        BlockNode p = Parse(sampler).Blocks.Single(b => b.Name == "p");
        IReadOnlyList<SectionRow> rows = SectionRows.Of(p, Spec.Templates["sampler"]).SelectMany(g => g.Rows).ToList();
        Assert.Contains(rows, r => r.Path == "zone1.loop.mode" && r.Value == "forward");
        Assert.Contains(rows, r => r.Path == "zone1.loop.start" && r.Value == "200 ms");
        Assert.Equal("200 ms", SectionRows.Values(p)["zone1.loop.start"]);
    }

    [Theory]
    [InlineData("36-59", true, 36, 59)]
    [InlineData("60", true, 60, 60)]
    [InlineData("0-127", true, 0, 127)]
    [InlineData("59-36", false, 0, 0)]
    [InlineData("c3-e4", false, 0, 0)]
    [InlineData("1-128", false, 0, 0)]
    public void A_key_or_velocity_range_is_read_from_its_text(string text, bool ok, int low, int high)
    {
        Assert.Equal(ok, OptionCardLogic.TryRange(text, 0, 127, out int a, out int b));
        if (ok) Assert.Equal((low, high), (a, b));
    }

    [Fact]
    public void The_zone_keys_and_velocity_get_a_range_strip()
    {
        SectionRow keys = new("keys", "zone1.keys", "36-59", true, null, string.Empty, Default: "0-127");
        SectionRow other = new("keys", "main.keys", string.Empty, false, null, string.Empty);
        Assert.Equal(OptionControlKind.Range, OptionCardLogic.KindOf(keys));
        Assert.Equal(OptionControlKind.Text, OptionCardLogic.KindOf(other));
    }

    [Theory]
    [InlineData("3 kHz", "Hz", 3000)]
    [InlineData("800 Hz", "Hz", 800)]
    [InlineData("1.5 s", "ms", 1500)]
    [InlineData("250 ms", "s", 0.25)]
    [InlineData("2 kHz", null, 2)]
    [InlineData("40 %", "%", 40)]
    public void A_written_value_is_read_in_the_unit_of_the_option(string text, string? unit, double expected) =>
        Assert.Equal(expected, SectionRows.NumberIn(text, unit)!.Value, 6);

    [Fact]
    public void The_written_values_are_read_by_path()
    {
        IReadOnlyDictionary<string, string> values = SectionRows.Values(Parse(Song).Blocks.Single(b => b.Name == "hall"));
        Assert.Equal("2.8 s", values["room.time"]);
        Assert.Equal("-20 %", values["tone.colour"]);
        Assert.DoesNotContain("room.damping", values.Keys);
    }

    [Theory]
    [InlineData("-12 dB", -12.0)]
    [InlineData("2.8 s", 2.8)]
    [InlineData("400", 400.0)]
    public void A_plain_number_is_read(string text, double expected) => Assert.Equal(expected, SectionRows.Number(text));

    [Theory]
    [InlineData("auto(1:100, 9:400)")]
    [InlineData("1/8d")]
    [InlineData("")]
    public void A_curve_or_note_value_is_not_a_number(string text) => Assert.Null(SectionRows.Number(text));

    [Theory]
    [InlineData(35.0, "%", "35 %")]
    [InlineData(2.8349, "s", "2.83 s")]
    [InlineData(1234.56, "Hz", "1235 Hz")]
    [InlineData(4.0, null, "4")]
    public void A_slider_position_is_written_with_its_unit(double value, string? unit, string expected) => Assert.Equal(expected, SectionRows.Written(value, unit));

    [Theory]
    [InlineData("reverb", "size", true)]
    [InlineData("reverb", "decay", true)]
    [InlineData("reverb", "mix", false)]
    [InlineData("width", "width", true)]
    [InlineData("synth", "cutoff", true)]
    [InlineData("sampler", "release", true)]
    [InlineData("sampler", "gain", false)]
    [InlineData("delay", "time", false)]
    public void Flat_options_that_sections_replace_are_known(string type, string option, bool replaced) => Assert.Equal(replaced, SectionRows.IsFlatReplaced(type, option));

    [Fact]
    public void The_reverb_estimate_follows_room_time_when_it_is_written()
    {
        Assert.Equal(2.8, EffectMath.Rt60(50, 60, "2.8 s"), 6);
        Assert.Equal(20, EffectMath.Rt60(50, 60, "99 s"), 6);
        Assert.Equal(EffectMath.EstimatedRt60(50, 60), EffectMath.Rt60(50, 60, null), 6);
        Assert.Equal(EffectMath.EstimatedRt60(50, 60), EffectMath.Rt60(50, 60, "auto(1:1, 2:3)"), 6);
    }

    private const string Nectar = "composition \"s\" { ample 1  tempo 100  master-seed 1 }\n\nreverb plain {\n  room { model nectar }\n}\n\n"
        + "reverb set {\n  room { model nectar }\n  nectar { decay 0.2  size 0.8 }\n}\n";

    [Fact]
    public void A_nectar_reverb_shows_its_twelve_knobs_the_shape_choice_and_only_the_model_of_the_room()
    {
        AmpleDocument doc = Parse(Nectar);
        foreach (string name in new[] { "plain", "set" })
        {
            IReadOnlyList<SectionGroup> groups = SectionRows.Of(doc.Blocks.Single(b => b.Name == name), Spec.Templates["reverb"]);
            Assert.Equal(["model"], groups.Single(g => g.Path == "room").Rows.Select(r => r.Name));
            SectionGroup nectar = groups.Single(g => g.Path == "nectar");
            Assert.Equal(["low-cut", "high-cut", "predelay", "size", "diffusion", "colour", "decay", "damping", "dry", "wet",
                "modulation-rate", "modulation-depth", "shape"], nectar.Rows.Select(r => r.Name));
            // #2256 added the two moving-line knobs, #2262 the shape (a choice of two words, not a knob)
            Assert.All(nectar.Rows.Where(r => r.Name != "shape"), r => Assert.True(r.HasSlider));
            Assert.Equal(["lines", "tank"], nectar.Rows.Single(r => r.Name == "shape").Choices);
            Assert.Equal("0.086", nectar.Rows.Single(r => r.Name == "decay").Default);
            Assert.Equal(1, groups.ToList().FindIndex(g => g.Path == "nectar") - groups.ToList().FindIndex(g => g.Path == "room"));
        }

        Assert.Equal("0.2", SectionRows.Of(doc.Blocks.Single(b => b.Name == "set"), Spec.Templates["reverb"]).Single(g => g.Path == "nectar").Rows.Single(r => r.Name == "decay").Value);
    }

    [Fact]
    public void A_nectar_reverb_hides_the_flat_mix_and_size_and_an_ample_reverb_keeps_its_mix()
    {
        AmpleDocument doc = Parse(Nectar + "\nreverb hall {\n  room { time 2 s }\n}\n");
        BlockNode plain = doc.Blocks.Single(b => b.Name == "plain"), hall = doc.Blocks.Single(b => b.Name == "hall");
        Assert.True(SectionRows.IsFlatReplaced(plain, "reverb", "mix"));
        Assert.True(SectionRows.IsFlatReplaced(plain, "reverb", "size"));
        Assert.False(SectionRows.IsFlatReplaced(hall, "reverb", "mix"));
        Assert.DoesNotContain(SectionRows.Of(hall, Spec.Templates["reverb"]), g => g.Path == "nectar");
        Assert.Contains(SectionRows.Of(hall, Spec.Templates["reverb"]).Single(g => g.Path == "room").Rows, r => r.Name == "type");
    }

    [Fact]
    public void The_reverb_estimate_of_a_nectar_reverb_is_its_measured_decay()
    {
        Dictionary<string, string> plain = new() { ["room.model"] = "nectar" };
        Assert.Equal("2.58 s", EffectMath.NectarRoomTime(plain));
        Assert.Equal("6.65 s", EffectMath.NectarRoomTime(new Dictionary<string, string> { ["room.model"] = "nectar", ["nectar.decay"] = "0.2267" }));
        Assert.Null(EffectMath.NectarRoomTime(new Dictionary<string, string> { ["room.time"] = "2 s" }));
    }

    private const string Freeverb = "composition \"s\" { ample 1  tempo 100  master-seed 1 }\n\nreverb plain {\n  room { model freeverb }\n}\n\n"
        + "reverb set {\n  room { model freeverb }\n  freeverb { room-size 0.9 }\n}\n";

    [Fact]
    public void A_freeverb_reverb_shows_the_knobs_of_the_original_and_only_the_model_of_the_room()
    {
        AmpleDocument doc = Parse(Freeverb);
        foreach (string name in new[] { "plain", "set" })
        {
            BlockNode block = doc.Blocks.Single(b => b.Name == name);
            IReadOnlyList<SectionGroup> groups = SectionRows.Of(block, Spec.Templates["reverb"]);
            Assert.Equal(["model"], groups.Single(g => g.Path == "room").Rows.Select(r => r.Name));
            SectionGroup free = groups.Single(g => g.Path == "freeverb");
            Assert.Equal(["room-size", "damping", "width", "wet", "dry", "freeze", "flavour", "mix"], free.Rows.Select(r => r.Name));
            Assert.Equal("jezar", free.Rows.Single(r => r.Name == "flavour").Default);
            Assert.Equal("0.5", free.Rows.Single(r => r.Name == "room-size").Default);
            Assert.DoesNotContain(groups, g => g.Path == "nectar");
            Assert.Equal(1, groups.ToList().FindIndex(g => g.Path == "freeverb") - groups.ToList().FindIndex(g => g.Path == "room"));
            Assert.True(SectionRows.IsFlatReplaced(block, "reverb", "mix"));
            Assert.True(SectionRows.IsFlatReplaced(block, "reverb", "size"));
        }
    }

    [Fact]
    public void The_reverb_estimate_of_a_freeverb_reverb_is_the_t60_of_its_combs()
    {
        Assert.Equal("1.24 s", EffectMath.FreeverbRoomTime(new Dictionary<string, string> { ["room.model"] = "freeverb" }));
        Assert.Equal("10.7 s", EffectMath.FreeverbRoomTime(new Dictionary<string, string> { ["room.model"] = "freeverb", ["freeverb.room-size"] = "1" }));
        // the stk flavour starts at room size 0.75 (feedback 0.91)
        Assert.Equal(EffectMath.FreeverbSeconds(0.75).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + " s", EffectMath.FreeverbRoomTime(
            new Dictionary<string, string> { ["room.model"] = "freeverb", ["freeverb.flavour"] = "stk" }));
        Assert.Null(EffectMath.FreeverbRoomTime(new Dictionary<string, string> { ["room.model"] = "nectar" }));
    }
}
