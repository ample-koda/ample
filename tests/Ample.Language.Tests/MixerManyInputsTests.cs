namespace Ample.Language.Tests;

/// <summary>A mixer or bus takes up to 512 inputs: the names audio17 to audio512, gain17 and pan17 and up, the wider template, and the edits that grow a mixer.</summary>
public sealed class MixerManyInputsTests
{
    private static readonly SongEditContext Context = new(Corpus.Spec, Parse, () => new ParseOptions());

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Corpus.Spec, new ParseOptions { RequireProjectLine = false });

    private const string Head = "composition \"t\" { ample 4  tempo 120  master-seed 5 }\n\n";

    private static string Sounds(int count) => string.Concat(Enumerable.Range(1, count).Select(i => $"synth s{i} {{\n}}\n\n"));

    private static string Song(int sounds, string mixerLines = "", string type = "mixer", int cables = -1) => Head + Sounds(sounds)
        + $"{type} m {{\n{mixerLines}" + string.Concat(Enumerable.Range(1, cables < 0 ? sounds : cables).Select(i => $"  from s{i}.audio -> audio{i}\n")) + "}\n\nmaster out {\n  from m.audio -> audio\n}\n";

    [Theory]
    [InlineData("mixer")]
    [InlineData("bus")]
    public void The_names_audio17_to_audio512_are_inputs(string type)
    {
        AmpleDocument doc = Parse(Head + "synth a {\n}\n\n" + $"{type} m {{\n  from a.audio -> audio17\n  from a.audio -> audio100\n  from a.audio -> audio512\n}}\n");
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        BlockNode m = doc.Blocks.Single(b => b.Name == "m");
        Assert.Equal(512, MixChannels.Inputs(m));
        Assert.Equal([16, 99, 511], m.Froms.Select(f => PortNames.LaneOf(f.Input)).ToArray());
        Assert.Equal(["in17", "in100", "in512"], m.Froms.Select(f => f.Input).ToArray());   // the document keeps the name of the template
    }

    [Fact]
    public void An_input_beyond_512_is_refused_with_a_clear_message()
    {
        AmpleDocument doc = Parse(Head + "synth a {\n}\n\nmixer m {\n  from a.audio -> audio513\n}\n");
        Diagnostic refused = Assert.Single(doc.Diagnostics, d => d.Code == "AMP2006");
        Assert.Equal(Severity.Error, refused.Severity);
        Assert.Contains("audio513", refused.Message, StringComparison.Ordinal);
        Assert.Contains("audio1 to audio512", refused.Hint, StringComparison.Ordinal);
    }

    [Fact]
    public void Inputs_512_is_a_mixer_of_512_and_the_gain_of_the_last_is_a_parameter_of_its_own()
    {
        AmpleDocument doc = Parse(Head + "synth a {\n}\n\nmixer m {\n  inputs 512\n  gain512 -6 dB\n  pan300 l\n  from a.audio -> audio1\n}\n");
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Code is "AMP2120" or "AMP2003");
        BlockNode m = doc.Blocks.Single(b => b.Name == "m");
        Assert.Equal(512, MixChannels.Inputs(m));
        Assert.Equal(512, MixChannels.Top(m));
    }

    [Theory]
    [InlineData("mixer m {\n  inputs 4\n  gain17 -6 dB\n  from s.audio -> audio1\n}\n", true)]
    [InlineData("mixer m {\n  inputs 4\n  pan40 l\n  from s.audio -> audio1\n}\n", true)]
    [InlineData("mixer m {\n  gain17 -6 dB\n  from s.audio -> audio17\n}\n", false)]   // a cable goes to input 17
    [InlineData("bus m {\n  inputs 20\n  gain19 -6 dB\n  from s.audio -> audio1\n}\n", false)]
    public void A_gain_of_an_input_that_is_not_there_gives_the_warning_and_no_error(string mixer, bool warns)
    {
        AmpleDocument doc = Parser.Parse("composition \"t\" { ample 4  tempo 120  master-seed 5 }\n\nsynth s {\n}\n\n" + mixer, Corpus.Spec);
        Assert.Equal(warns, doc.Diagnostics.Any(d => d.Code == "AMP2120" && d.Severity == Severity.Warning));
        Assert.DoesNotContain(doc.Diagnostics, d => d.Code == "AMP2003");
    }

    [Theory]
    [InlineData("gain513")]
    [InlineData("pan1000")]
    public void A_gain_of_an_input_beyond_512_is_an_unknown_parameter(string name)
    {
        Diagnostic unknown = Parse(Head + $"mixer m {{\n  {name} 0\n}}\n").Diagnostics.Single(d => d.Code == "AMP2003");
        Assert.Contains("up to gain512", unknown.Hint, StringComparison.Ordinal);
    }

    [Fact]
    public void The_template_of_sixteen_inputs_or_fewer_is_the_one_of_the_spec_and_a_wider_one_adds_the_names()
    {
        AmpleDocument doc = Parse(Song(20, cables: 20));
        BlockNode wide = doc.Blocks.Single(b => b.Name == "m");
        TemplateSpec spec = Corpus.Spec.Templates["mixer"];
        TemplateSpec template = BlockTemplates.Of(doc, wide, Corpus.Spec)!;
        Assert.NotSame(spec, template);
        Assert.Equal(32, template.Inputs.Count(p => p.Type == "audio"));   // made for 32, then 48 ... (a step of 16)
        Assert.Contains(template.Inputs, p => p.Name == "in20" && p.Stream == "audio20");
        Assert.Contains("gain20", template.Parameters.Keys);
        Assert.Contains("pan32", template.Parameters.Keys);
        Assert.DoesNotContain("gain33", template.Parameters.Keys);
        Assert.Contains("input 20 (audio20)", template.ParameterSpecs["gain20"].Documentation, StringComparison.Ordinal);
        Assert.Contains("item 20 of gains", template.ParameterSpecs["gain20"].Documentation, StringComparison.Ordinal);
        Assert.Contains(template.ControlInputs, c => c.Name == "gain20");
        Assert.Same(template, BlockTemplates.Of(doc, wide, Corpus.Spec));   // made once, kept
        Assert.Equal(512, spec.Wide(512).Inputs.Count(p => p.Type == "audio"));
        Assert.Equal(512, spec.Wide(9999).Inputs.Count(p => p.Type == "audio"));
        foreach (int small in new[] { 0, 2, 4, 16 })
        {
            Assert.Same(spec, spec.Wide(small));
            Assert.Equal(16, spec.Inputs.Count(p => p.Type == "audio"));
        }

        Assert.Same(Corpus.Spec.Templates["synth"], Corpus.Spec.Templates["synth"].Wide(100));   // another block is left as it is
        Assert.Equal(512, Corpus.Spec.Templates["mixer"].ParameterSpecs["inputs"].Max);
        Assert.Equal(16, spec.Parameters.Keys.Count(k => k.StartsWith("gain", StringComparison.Ordinal) && char.IsDigit(k[^1])));   // the listed names stay 16
    }

    [Fact]
    public void The_names_of_the_parameters_up_to_an_input()
    {
        Assert.Equal(32, MixChannels.Names("mixer").Count());
        Assert.Equal(1024, MixChannels.Names("bus", 512).Count());
        Assert.Equal(4, MixChannels.Names("send", 512).Count());
        BlockNode m = new() { Type = "mixer", Name = "m" };
        Assert.Equal(32, MixChannels.NamesOf(m).Count());
        m.Parameters.Add(new Parameter("gain30", "0", 0));
        Assert.Equal(60, MixChannels.NamesOf(m).Count());
        Assert.Equal(("gain", 512), MixChannels.Of("gain512"));
        Assert.Null(MixChannels.Of("gain513"));
    }

    [Theory]
    [InlineData("mixer")]
    [InlineData("bus")]
    public void A_port_of_a_wide_mixer_is_found_as_a_search_through_the_list_finds_it(string type)
    {
        TemplateSpec wide = Corpus.Spec.Templates[type].Wide(512);
        IReadOnlyList<PortSpec> ports = wide.CableInputs();
        Assert.Equal([.. wide.Inputs, .. wide.ControlInputs.Where(c => !wide.Inputs.Any(i => i.Name == c.Name))], ports);
        Assert.Same(ports, wide.CableInputs());   // made once, not per cable
        string[] names = [.. ports.Select(p => p.Name), "audio1", "audio17", "audio512", "audio513", "audio", "in", "input", "out", "gain", "Audio17", ""];
        foreach (string name in names)
        {
            PortSpec? searched = ports.FirstOrDefault(p => p.Name == name) ?? ports.FirstOrDefault(p => PortNames.Public(p, ports, false) == name);
            Assert.Same(searched, PortNames.Find(ports, name, false));
        }

        Assert.Equal("in512", PortNames.Resolve(ports, "audio512", false));
        Assert.Null(PortNames.Find(ports, "audio513", false));
    }

    [Fact]
    public void A_connection_to_input_17_and_up_is_made_by_name()
    {
        string song = Head + Sounds(2) + "mixer m {\n  inputs 4\n}\n";
        AmpleDocument doc = Parse(song);
        EditResult made = Edits.Connect(doc, Corpus.Spec, "s1", "audio", "m", "audio300");
        Assert.True(made.Ok, made.Error);
        EditResult refused = Edits.Connect(doc, Corpus.Spec, "s1", "audio", "m", "audio513");
        Assert.False(refused.Ok);
    }

    [Fact]
    public void Route_auto_connects_the_seventeenth_sound_and_the_mixer_grows()
    {
        string song = Song(16, "  inputs 16\n") + "synth extra {\n}\n";
        SongEditResult made = RouteEdits.Auto(song, Context, "extra", "m");
        Assert.True(made.Ok, made.Error);
        AmpleDocument doc = Parse(made.Text!);
        BlockNode m = doc.Blocks.Single(b => b.Name == "m");
        Assert.Contains("  from extra.audio -> audio17\n", made.Text, StringComparison.Ordinal);
        Assert.Equal(17, MixChannels.Inputs(m));
        Assert.Equal("17", m.Parameters.Last(p => p.Name == "inputs").Value);
        Assert.Equal(17, m.Parameters.Last(p => p.Name == "gains").Value.Trim('"').Split(' ').Length);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void Route_auto_stops_at_512()
    {
        string song = Song(512, "  inputs 512\n") + "synth extra {\n}\n";
        SongEditResult refused = RouteEdits.Auto(song, Context, "extra", "m");
        Assert.False(refused.Ok);
        Assert.Equal("Every input of m is taken (512 at most).", refused.Error);
        SongEditResult moved = RouteEdits.Input(Song(3, "  inputs 4\n"), Context, "m", 0, 511);
        Assert.True(moved.Ok, moved.Error);
        Assert.Equal(512, MixChannels.Inputs(Parse(moved.Text!).Blocks.Single(b => b.Name == "m")));
        Assert.False(RouteEdits.Input(Song(3, "  inputs 4\n"), Context, "m", 0, 512).Ok);
    }

    /// <summary>The shared cases show a mixer of sixteen that grows; the refusals of a full one need 512 cables, so they are here.</summary>
    [Theory]
    [InlineData("""{"type":"line.add","source":"synth","bus":"m","bars":4}""", "Every input of m is taken.")]
    [InlineData("""{"type":"line.send","from":"extra","to":"m"}""", "Every input of m is taken.")]
    [InlineData("""{"type":"clip.to-line","block":"extra","part":0,"bus":"m","alone":true}""", "Every input of m is taken.")]
    [InlineData("""{"type":"route.auto","block":"extra"}""", "Every input of m is taken (512 at most).")]
    [InlineData("""{"type":"send.level","mixer":"m","lane":0,"kind":"reverb","level":-20}""", "The mixer has no free input for the return of the bus (512 at most).")]
    public void A_mixer_with_512_sounds_refuses_one_more(string op, string error)
    {
        string song = Song(512, "  inputs 512\n") + "synth extra at 1 for 4 {\n}\n";
        using System.Text.Json.JsonDocument edit = System.Text.Json.JsonDocument.Parse(op);
        SongEditResult refused = SongEdits.Run(song, edit.RootElement, Context);
        Assert.Equal(error, refused.Error);
        Assert.Null(refused.Text);
    }

    [Fact]
    public void A_copy_into_a_mixer_with_512_sounds_stays_without_a_cable()
    {
        string song = Song(512, "  inputs 512\n") + "synth extra at 1 for 4 {\n}\n";
        using System.Text.Json.JsonDocument edit = System.Text.Json.JsonDocument.Parse("""{"type":"clip.copy-block","block":"extra","bus":"m"}""");
        SongEditResult copied = SongEdits.Run(song, edit.RootElement, Context);
        Assert.Null(copied.Error);
        AmpleDocument doc = Parse(copied.Text!);
        Assert.Contains(doc.Blocks, b => b.Name == "extra-copy");
        Assert.Equal(512, doc.Blocks.Single(b => b.Name == "m").Froms.Count);
    }

    [Fact]
    public void A_list_of_512_items_is_kept_whole_when_an_item_is_written()
    {
        string gains = "\"" + string.Join(' ', Enumerable.Repeat("0", 512)) + "\"";
        string song = Song(3, $"  inputs 512\n  gains {gains}\n");
        EditSteps steps = new(song, Context);
        SendEdits.SetItem(steps, "m", "gains", 500, "-6");
        Assert.Null(steps.Error);
        BlockNode m = steps.Doc.Blocks.Single(b => b.Name == "m");
        string[] items = m.Parameters.Last(p => p.Name == "gains").Value.Trim('"').Split(' ');
        Assert.Equal(512, items.Length);
        Assert.Equal("-6", items[500]);
        Assert.Equal("0", items[511]);
    }

    [Fact]
    public void A_send_to_a_bus_works_on_a_mixer_with_more_than_sixteen_inputs()
    {
        string song = Song(17, "  inputs 17\n");
        SongEditResult made = SendEdits.Level(song, Context, "m", 16, "reverb", -6);
        Assert.True(made.Ok, made.Error);
        AmpleDocument doc = Parse(made.Text!);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        BlockNode m = doc.Blocks.Single(b => b.Name == "m");
        Assert.Equal(18, MixChannels.Inputs(m));   // the bus of the reverb comes back on input 18
    }

    [Fact]
    public void Units_and_curves_of_the_later_names_are_those_of_the_first_ones()
    {
        Assert.True(CurveParameters.IsParameter("mixer", "gain300"));
        Assert.True(CurveParameters.IsParameter("bus", "pan512"));
        Assert.False(CurveParameters.IsParameter("mixer", "gain513"));
        Assert.False(CurveParameters.IsParameter("mixer", "level17"));
        Assert.False(CurveParameters.IsParameter("send", "gain17"));
        Assert.Equal("dB", BlockUnits.UnitOf("mixer", "gain300"));
        Assert.Equal("dB", BlockUnits.UnitOf("bus", "gain17"));
        Assert.Equal("dB", BlockUnits.UnitOf("bus", "gain"));
        Assert.Null(BlockUnits.UnitOf("mixer", "pan300"));
        Assert.Null(BlockUnits.UnitOf("synth", "gain300"));
        Assert.Equal("-6", UnitValues.Bare(UnitValues.Normalize("-6 dB", BlockUnits.UnitOf("mixer", "gain300")), "dB"));
    }

    [Fact]
    public void The_message_of_the_hint_names_the_range()
    {
        Assert.Equal(", gain1 to gain16, pan1 to pan16 (up to gain512 and pan512)", MixChannels.Range("mixer"));
    }

    [Fact]
    public void A_pasted_line_goes_to_the_seventeenth_input_and_the_mixer_grows()
    {
        string song = Head + string.Concat(Enumerable.Range(1, 16).Select(i => $"volume v{i} {{\n}}\n\n")) + "mixer mix {\n  inputs 16\n"
            + string.Concat(Enumerable.Range(1, 16).Select(i => $"  from v{i}.audio -> audio{i}\n")) + "}\n\nmaster out {\n  from mix.audio -> audio\n}\n";
        BlockPastePlan plan = BlockPaste.Plan(song, Context, new(Parse(song), ["v1"]), BlockPasteChoices.SameSong);
        Assert.True(plan.Ok, plan.Error);
        Assert.Contains("  from v1-2.audio -> audio17\n", plan.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(plan.Notes, n => n.Kind == "lane" && n.Text.Contains("no free input", StringComparison.Ordinal));
        BlockNode mix = Parse(plan.Text!).Blocks.Single(b => b.Name == "mix");
        Assert.Equal(17, MixChannels.Inputs(mix));
    }
}
