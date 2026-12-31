using System.IO;
using System.Text.Json;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The mixer and the menus of its controls (issues 1, 34, 76, 77, 79).</summary>
public sealed class NectarMixerTests
{
    private static readonly string Root = global::Ample.Testing.RepoRoot.Folder;
    private static readonly SpecData Spec = SpecRoot.At(Root).LoadSpecData();

    private const string Song = """
        composition "t" { ample 1  tempo 100  master-seed 5 }

        midi-clip c at 1 for 2 {
          notes "1:0:1:60:100"
        }

        synth lead {
          from c.notes -> notes
        }

        mixer mix {
          from lead.audio -> audio1
        }

        peq tone {
          from mix.audio -> audio
        }

        limiter last {
          from tone.audio -> audio
        }

        master out {
          from last.audio -> audio
        }
        """;

    [Fact]
    public void The_song_of_these_tests_has_no_errors() =>
        Assert.DoesNotContain(Parser.Parse(Song, Spec).Diagnostics, d => d.Severity == Severity.Error);   // a cable to an input that is not there gives a chain without effects

    private static JsonElement Shared(string name) => JsonDocument.Parse(File.ReadAllText(Path.Combine(Root, "spec-tests", "nectar", name + ".json"))).RootElement;

    private static List<string> Words(JsonElement list) => [.. list.EnumerateArray().Select(e => e.GetString()!)];

    [Fact]
    public void The_effects_and_their_groups_are_those_of_the_shared_file()
    {
        JsonElement shared = Shared("effects");
        Assert.Equal(Words(shared.GetProperty("quick")), EffectList.Quick.Select(q => q.Type));
        Assert.Equal(shared.GetProperty("groups").EnumerateArray().Select(g => g.GetProperty("name").GetString()), EffectList.Groups.Select(g => g.Name));
        foreach ((JsonElement want, (string name, IReadOnlyList<string> types)) in shared.GetProperty("groups").EnumerateArray().Zip(EffectList.Groups))
        {
            Assert.True(Words(want.GetProperty("types")).SequenceEqual(types), name);
        }

        Assert.Equal(shared.GetProperty("leftOut").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!), EffectList.LeftOut);
    }

    [Fact]
    public void A_click_on_the_value_of_a_knob_types_it_and_only_where_a_number_can_be_written()
    {
        WpfThread.Run(() =>
        {
            Assert.Equal(new System.Windows.Rect(5, 66, 62, 17), ControlMenu.ValueBox(72));   // where the knob draws its value
            Knob knob = new("Level", -6, -60, 12, "dB", 1);
            ControlFacts Facts(double? value, bool off) => new("Level", () => "text", () => value, _ => { }) { Disabled = off };
            Assert.False(ControlMenu.TypeOn(null, knob, null));
            Assert.False(ControlMenu.TypeOn(Facts(null, false), knob, null));   // it follows a curve or a control
            Assert.False(ControlMenu.TypeOn(Facts(-6, true), knob, null));
        });
    }

    [Fact]
    public void Every_effect_that_fits_is_offered_once_and_the_search_takes_every_word()
    {
        List<string> offered = [.. EffectList.Of(Spec).Where(g => g.Group != "Favourites").SelectMany(g => g.Effects).Select(e => e.Id)];
        Assert.Equal(offered.Count, offered.Distinct().Count());
        Assert.Equal(Spec.Templates.Values.Where(EffectList.Fits).Select(t => t.Id).Order(StringComparer.Ordinal), offered.Order(StringComparer.Ordinal));
        Assert.Equal(["compressor"], EffectList.Of(Spec, "compr").SelectMany(g => g.Effects).Select(e => e.Id).Distinct());
        Assert.Equal("tape", EffectList.Of(Spec, null, ["tape"])[0].Effects[0].Id);
        Assert.Empty(EffectList.Of(Spec, "no such effect"));
    }

    [Fact]
    public void Every_effect_can_be_put_on_an_input_and_in_front_of_the_master()
    {
        SongEditContext context = new(Spec, t => Parser.Parse(t, Spec), () => new ParseOptions());
        foreach (string type in Spec.Templates.Values.Where(EffectList.Fits).Select(t => t.Id))
        {
            SongEditResult lane = ChainEdits.Add(Song, context, "mix", 0, type);
            Assert.True(lane.Ok, $"{type} on the input: {lane.Error}");
            SongEditResult master = ChainEdits.Append(Song, context, "last", type);
            Assert.True(master.Ok, $"{type} on the master: {master.Error}");
            MasterChain chain = MasterChain.Of(Parser.Parse(master.Text!, Spec), Spec)!;
            Assert.True(chain.Effects.Count == 3 && chain.Effects[0] == "tone" && chain.Effects[1] == "last", $"{type}: {string.Join(" > ", chain.Effects)}");
        }
    }

    [Fact]
    public void The_effects_of_the_master_are_the_line_in_front_of_it_and_move_and_go()
    {
        MasterChain chain = MasterChain.Of(Parser.Parse(Song, Spec), Spec)!;
        Assert.Equal(("out", "mix"), (chain.Master, chain.From));
        Assert.Equal(["tone", "last"], chain.Effects);
        SongEditContext context = new(Spec, t => Parser.Parse(t, Spec), () => new ParseOptions());
        SongEditResult moved = LineEdits.MoveEffect(Song, context, ["mix", "tone", "last"], "last", -1);
        Assert.True(moved.Ok, moved.Error);
        Assert.Equal(["last", "tone"], MasterChain.Of(Parser.Parse(moved.Text!, Spec), Spec)!.Effects);
        SongEditResult gone = LineEdits.RemoveEffect(Song, context, "tone");
        Assert.Equal(["last"], MasterChain.Of(Parser.Parse(gone.Text!, Spec), Spec)!.Effects);
    }

    [Fact]
    public void The_menu_of_a_control_copies_only_onto_the_same_unit_and_types_only_what_fits()
    {
        double value = -6;
        ControlFacts fader = new("Volume of lead", () => "-6 dB", () => value, v => value = v)
        {
            Unit = "dB",
            Min = -60,
            Max = 12,
            Default = 0,
            NoCurve = "An input of a mixer cannot follow a curve."
        };
        IReadOnlyList<ControlMenuLine> lines = ControlMenu.Lines(fader);
        Assert.Equal("Volume of lead: -6 dB", lines[0].Header);
        Assert.False(lines.Single(l => l.Header == "Create automation clip").Enabled);
        lines.Single(l => l.Header == "Reset to default").Run!();
        Assert.Equal(0, value);
        Assert.False(ControlMenu.Lines(fader).Single(l => l.Header == "Reset to default").Enabled);
        Assert.True(ControlMenu.Pasteable((1, "dB"), "dB"));
        Assert.False(ControlMenu.Pasteable((40, "%"), "Hz"));
        Assert.Equal((-3.5, null), ControlMenu.Read("-3,5 dB", fader));
        Assert.NotNull(ControlMenu.Read("99", fader).Error);
        Assert.NotNull(ControlMenu.Read("loud", fader).Error);
        Assert.Equal("-6 dB", ControlMenu.CopiedText(-6.00001, "dB"));
    }

    [Fact]
    public void The_sounds_are_those_of_the_shared_file_and_valid_and_the_controls_stand_in_groups()
    {
        List<JsonElement> shared = [.. Shared("instrument-panel").GetProperty("synth").EnumerateArray()];
        Assert.Equal(shared.Select(s => s.GetProperty("name").GetString()), InstrumentPanel.SynthSounds.Select(s => s.Name));
        TemplateSpec synth = Spec.Templates["synth"];
        foreach ((JsonElement want, InstrumentSound sound) in shared.Zip(InstrumentPanel.SynthSounds))
        {
            Assert.Equal(want.GetProperty("values").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!), sound.Values.ToDictionary(v => v.Name, v => v.Value));
            Assert.Equal(sound.Name, InstrumentPanel.SoundOf(InstrumentPanel.SynthSounds, name => sound.Values.First(v => v.Name == name).Value));
            foreach ((string name, string value) in sound.Values) Assert.Equal(OptionValueState.Valid, OptionValues.Judge(OptionLimits.Of("synth", synth.ParameterSpecs[name]), value).State);
        }

        Assert.Equal(["sound", "envelope", "advanced"], InstrumentPanel.Of(synth).Select(g => g.Group));
        Assert.Equal(["attack", "decay", "sustain", "release"], InstrumentPanel.Of(synth)[1].Parameters.Select(p => p.Name));
        Assert.Empty(InstrumentPanel.Of(Spec.Templates["reverb"]));
        Assert.Equal(["file", "root", "mode", "gain"], InstrumentPanel.Of(Spec.Templates["sampler"])[0].Parameters.Select(p => p.Name));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(10)]
    [InlineData(250)]
    [InlineData(10000)]
    public void A_point_of_the_envelope_that_is_dragged_to_where_it_is_keeps_its_time(double ms) => Assert.Equal(ms, SynthWindow.EnvelopeTime(SynthWindow.EnvelopeWidth(ms)));

    [Fact]
    public void A_scroll_that_ends_on_a_knob_stays_a_scroll_until_the_wheel_rests()
    {
        WheelScroll.Scrolled(1000);
        Assert.True(WheelScroll.Holds(1200));
        Assert.True(WheelScroll.Holds(1450));    // every notch makes it last longer
        Assert.False(WheelScroll.Holds(1750));   // it rested 300 ms: this one is for the knob
        Assert.False(WheelScroll.Holds(1800));
    }

    [Fact]
    public void A_sound_of_your_own_is_kept_and_a_name_of_AMPLE_is_refused()
    {
        try
        {
            InstrumentPanel.Own = [];
            string Value(string name) => name == "attack" ? "33 ms" : InstrumentPanel.SynthSounds[0].Values.First(v => v.Name == name).Value;
            Assert.NotNull(InstrumentPanel.Keep(" ", Value));
            Assert.NotNull(InstrumentPanel.Keep("warm pad", Value));
            Assert.Null(InstrumentPanel.Keep(" Mine ", Value));
            Assert.Equal("Mine", InstrumentPanel.AllSounds()[^1].Name);
            Assert.Equal("Mine", InstrumentPanel.SoundOf(InstrumentPanel.AllSounds(), Value));
        }
        finally
        {
            InstrumentPanel.Own = [];
        }
    }

    [Fact]
    public void Before_a_synth_gets_sections_the_question_says_what_will_not_sound_the_same()
    {
        static BlockNode Synth(params (string Name, string Value)[] values)
        {
            BlockNode made = new() { Type = "synth", Name = "lead", CloseLine = 1 };
            foreach ((string name, string value) in values) made.Parameters.Add(new Parameter(name, value, 0));
            return made;
        }

        Assert.True(SynthSectionEdits.Can(Synth()));
        Assert.Empty(SynthSectionEdits.Differs(Synth(("cutoff", "auto(1:200, 5:4000)"))));
        IReadOnlyList<string> said = SynthSectionEdits.Differs(Synth(("wave", "noise"), ("attack", "auto(1:5, 2:50)"), ("gain", "auto(1:-6, 2:0)")));
        Assert.Equal(3, said.Count);
        Assert.Equal("attack follows a curve: it keeps the first value of it.", said[1]);
        Assert.Contains("can change a little", SynthWindow.SectionsQuestion(Synth()), StringComparison.Ordinal);
    }

    [Fact]
    public void A_turn_of_the_wheel_over_the_tempo_waits_and_a_playing_song_with_later_tempos_is_locked()
    {
        WpfThread.Run(() =>
        {
            TempoBox box = new();
            List<double> written = [];
            box.TempoCommitted += written.Add;
            box.Show(120, false, null);
            box.Step(true, false);
            box.Step(true, false);
            Assert.Equal(122, box.Shown);
            Assert.Empty(written);   // only the number moves until the wheel rests
            box.Show(120, true, null);
            Assert.True(box.CanChange);
            box.ShowPlaying(140);
            Assert.False(box.CanChange);   // a song with later tempos has no one tempo while it plays
        });
    }
}
