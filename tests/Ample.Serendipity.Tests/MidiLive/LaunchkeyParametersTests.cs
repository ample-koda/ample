using Ample.Docs;
using Ample.Language;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity.Tests.MidiLive;

/// <summary>What the encoders of the Launchkey turn in a song: the parameters of a block, the volumes and the sends. The values are worked out from the ranges in spec/templates.</summary>
public sealed class LaunchkeyParametersTests
{
    private const string Song = """
        composition "t" { ample 1  tempo 100  master-seed 5 }

        midi-clip c at 1 for 2 {
          notes "1:0:1:60:100"
        }

        synth a {
          from c.notes -> notes
        }

        synth b {
          from c.notes -> notes
        }

        filter tone {
          cutoff 2000 Hz
          type highpass
          from a.audio -> audio
        }

        delay echo {
          from b.audio -> audio
        }

        mixer mix {
          gains "-6 0"
          from tone.audio -> audio1
          from echo.audio -> audio2
        }
        """;

    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();

    [Fact]
    public void The_numbers_that_can_follow_a_curve_come_first_then_the_numbers_then_the_choices()
    {
        string[] names = [.. LaunchkeyParameters.OfBlock(Parse(Song), Spec, "tone").Select(p => p.Knob.Key.Split('\n')[^1])];
        Assert.Equal(["cutoff", "resonance", "drive", "gain"], names.Take(4));
        Assert.True(Array.IndexOf(names, "lfo_depth") < Array.IndexOf(names, "type"));
        Assert.DoesNotContain("crop", names);   // a word for how an old song sounded
        Assert.DoesNotContain("rounding", names);
        Assert.Empty(LaunchkeyParameters.OfBlock(Parse(Song), Spec, "nobody"));
        Assert.Empty(LaunchkeyParameters.OfBlock(Parse(Song), Spec, null));
    }

    // the volume of an input: 0 dB is 60 of the 72 dB from -60 to 12
    [Theory]
    [InlineData("gains \"-6 0\"", "gains", "\"-6 -24\"", 60.0 / 72, "mix")]
    [InlineData("gains \"-6 0\"\n  gain2 -12 dB", "gain2", "-24 dB", 48.0 / 72, "mix")]
    [InlineData("gains \"-6 0\"\n  gain2 auto(1:-12, 9:0)", "gain2", "-24 dB", 48.0 / 72, "Curve")]
    public void The_volume_of_an_input_is_written_where_the_song_has_it(string written, string name, string value, double place, string title)
    {
        AmpleDocument song = Parse(Song.Replace("gains \"-6 0\"", written, StringComparison.Ordinal));
        LaunchkeyParameter second = LaunchkeyParameters.Volumes(song, Spec)[1];
        Assert.Equal((title, place), (second.Knob.Title, Math.Round(second.Knob.Norm, 9) == Math.Round(place, 9) ? place : second.Knob.Norm));
        Assert.Equal(new LaunchkeyWrite("mix", name, value, "-24 dB"), second.At(0.5));
        LaunchkeyParameter learned = SongValues.Find(song, Spec, new LearnTarget("mix", "gain 2"))!;
        Assert.Equal((name, value), (learned.At(0.5).Name, learned.At(0.5).Value));
    }

    [Fact]
    public void An_input_that_a_control_moves_is_left_out_and_a_mixer_has_only_the_inputs_the_song_writes()
    {
        AmpleDocument steered = Parse(Song.Replace("gains \"-6 0\"", "gains \"-6 0\"\n  gain2 -6 + 12 * sweep.level", StringComparison.Ordinal));
        Assert.Single(LaunchkeyParameters.Volumes(steered, Spec));
        Assert.DoesNotContain(LaunchkeyParameters.OfBlock(Parse(Song), Spec, "mix"), p => MixChannels.Of(p.Knob.Key.Split('\n')[^1]) is not null);
        AmpleDocument own = Parse(Song.Replace("gains \"-6 0\"", "gain2 -12 dB", StringComparison.Ordinal));
        Assert.Equal(["gain2"], LaunchkeyParameters.OfBlock(own, Spec, "mix").Select(p => p.Knob.Key.Split('\n')[^1]).Where(n => MixChannels.Of(n) is not null));
    }

    [Fact]
    public void A_frequency_turns_by_the_same_ratio_and_is_written_with_its_unit()
    {
        LaunchkeyParameter cutoff = LaunchkeyParameters.OfBlock(Parse(Song), Spec, "tone")[0];
        Assert.Equal(2.0 / 3, cutoff.Knob.Norm, 9);   // 20 to 20000 Hz is three decades, 2000 Hz is two of them
        Assert.Equal("2000 Hz", cutoff.Knob.Text);
        Assert.Equal(new LaunchkeyWrite("tone", "cutoff", "632.5 Hz", "632.5 Hz"), cutoff.At(0.5));   // 20 * sqrt(1000) = 632.456; the build reads it in hundredths (Fine), a knob writes tenths
        Assert.Equal("20 Hz", cutoff.At(-1).Value);
        Assert.Equal("20000 Hz", cutoff.At(2).Value);
    }

    [Fact]
    public void A_default_that_is_not_written_is_where_the_encoder_stands()
    {
        LaunchkeyParameter feedback = LaunchkeyParameters.OfBlock(Parse(Song), Spec, "echo").Single(p => p.Knob.Key.EndsWith("\nfeedback", StringComparison.Ordinal));
        Assert.Equal(35.0 / 90, feedback.Knob.Norm, 9);   // 0 to 90 %, default 35 %
        Assert.Equal("45%", feedback.At(0.5).Value);
    }

    [Fact]
    public void A_choice_gives_one_of_its_words()
    {
        LaunchkeyParameter sync = LaunchkeyParameters.OfBlock(Parse(Song), Spec, "echo").Single(p => p.Knob.Key.EndsWith("\nsync", StringComparison.Ordinal));
        Assert.Equal((0, "off"), (sync.Knob.Norm, sync.Knob.Text));
        List<string> words = [.. Spec.Templates["delay"].ParameterSpecs["sync"].Options!];   // they lie evenly over the turn
        Assert.Equal("1/2", sync.At(words.IndexOf("1/2") / (words.Count - 1.0)).Value);
        Assert.Equal("\"" + words[^1] + "\"", sync.At(1).Value);   // a word with a space is written in quotes
    }

    [Fact]
    public void A_parameter_that_follows_a_curve_is_left_alone()
    {
        AmpleDocument moving = Parse(Song.Replace("cutoff 2000 Hz", "cutoff \"auto(1:200 2:2000)\"", StringComparison.Ordinal));
        Assert.DoesNotContain(LaunchkeyParameters.OfBlock(moving, Spec, "tone"), p => p.Knob.Key.EndsWith("\ncutoff", StringComparison.Ordinal));
        AmpleDocument gains = Parse(Song.Replace("gains \"-6 0\"", "gains \"auto(1:-6 2:0)\"", StringComparison.Ordinal));
        Assert.Empty(LaunchkeyParameters.Volumes(gains, Spec));
    }

    [Fact]
    public void Every_value_of_every_encoder_of_every_block_type_is_valid()
    {
        List<string> wrong = [];
        foreach (string type in Spec.Templates.Keys)
        {
            AmpleDocument doc = Parse($"composition \"t\" {{ ample 1  tempo 100  master-seed 5 }}\n\n{type} x {{\n}}\n");
            foreach (LaunchkeyParameter p in LaunchkeyParameters.OfBlock(doc, Spec, "x"))
            {
                string name = p.Knob.Key.Split('\n')[^1];
                if (Spec.Templates[type].ParameterSpecs.GetValueOrDefault(name) is not { } spec) continue;
                foreach (int value in new[] { 0, 1, 31, 64, 100, 126, 127 })
                {
                    string written = p.At(value / 127.0).Value;
                    if (OptionValues.Judge(OptionLimits.Of(type, spec), written).State != OptionValueState.Valid) wrong.Add($"{type}.{name} {value}: {written}");
                }
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong.Take(40)));
    }

    // the first trial on the device: bank and program were the first two encoders of a gm block, and one turn gave another instrument or none
    [Fact]
    public void No_encoder_of_any_block_type_chooses_an_instrument_a_routing_a_file_or_a_length()
    {
        string[] choose = ["bank", "program", "channel", "channels", "file", "kit", "preset", "instrument", "engine", "bars", "steps", "version", "enabled"];
        List<string> wrong = [];
        int turned = 0;
        foreach (string type in Spec.Templates.Keys)
        {
            AmpleDocument doc = Parse($"composition \"t\" {{ ample 1  tempo 100  master-seed 5 }}\n\n{type} x {{\n}}\n");
            foreach (LaunchkeyParameter p in LaunchkeyPages.PageOf(type, LaunchkeyParameters.OfBlock(doc, Spec, "x")))
            {
                turned++;
                string name = LaunchkeyPages.NameOf(p);
                if (name.Split('-', '_').Any(w => choose.Contains(w)) && !name.StartsWith("band", StringComparison.Ordinal)) wrong.Add(type + "." + name);
            }
        }

        Assert.True(turned > 200);
        Assert.Empty(wrong);
        AmpleDocument gm = Parse("composition \"t\" { ample 1  tempo 100  master-seed 5 }\n\ngm x {\n}\n");
        Assert.Contains(LaunchkeyParameters.OfBlock(gm, Spec, "x"), p => LaunchkeyPages.NameOf(p) == "program");   // MIDI Learn can still map it
    }

    [Fact]
    public void The_volumes_are_the_gains_of_the_lanes()
    {
        IReadOnlyList<LaunchkeyParameter> volumes = LaunchkeyParameters.Volumes(Parse(Song), Spec);
        Assert.Equal(["a", "b"], volumes.Select(v => v.Knob.Name));   // the instrument, not the effect in front of the mixer
        Assert.Equal([54.0 / 72, 60.0 / 72], volumes.Select(v => v.Knob.Norm));   // -60 to 12 dB
        Assert.Equal(["-6 dB", "0 dB"], volumes.Select(v => v.Knob.Text));
        Assert.Equal(new LaunchkeyWrite("mix", "gains", "\"12 0\"", "12 dB"), volumes[0].At(1));
        Assert.Equal("\"-6 -60\"", volumes[1].At(0).Value);
        Assert.Equal("\"-24 0\"", volumes[0].At(0.5).Value);
    }

    [Fact]
    public void The_sends_go_from_off_to_0_dB_and_come_back_from_the_song()
    {
        IReadOnlyList<LaunchkeyParameter> sends = LaunchkeyParameters.Sends(Parse(Song), Spec);
        Assert.Equal(["a reverb", "b reverb", "a delay", "b delay"], sends.Select(s => s.Knob.Name));
        Assert.All(sends, s => Assert.Equal((0, "Off"), (s.Knob.Norm, s.Knob.Text)));
        LaunchkeyWrite half = sends[1].At(0.5);
        Assert.Equal(("mix", "reverb", -30, 1, "-30 dB"), (half.Block, half.Name, half.SendDb, half.Lane, half.Text));
        SongEditResult made = SendEdits.Level(Song, new SongEditContext(Spec, Parse, () => new ParseOptions()), half.Block, half.Lane, half.Name, half.SendDb!.Value);
        Assert.Null(made.Error);
        IReadOnlyList<LaunchkeyParameter> after = LaunchkeyParameters.Sends(Parse(made.Text!), Spec);
        Assert.Equal((0.5, "-30 dB"), (after.Single(s => s.Knob.Name == "b reverb").Knob.Norm, after.Single(s => s.Knob.Name == "b reverb").Knob.Text));
        Assert.Equal(0, after.Single(s => s.Knob.Name == "a reverb").Knob.Norm);
    }

    [Theory]
    [InlineData(3, 6, false, 1, 4, 6)]
    [InlineData(3, 6, false, -9, 1, 6)]
    [InlineData(3, 6, false, 9, 6, 6)]
    [InlineData(3, 6, true, 2, 3, 8)]
    [InlineData(3, 6, true, -9, 3, 3)]
    public void A_loop_keeps_at_least_one_bar(int start, int end, bool moveEnd, int steps, int newStart, int newEnd) =>
        Assert.Equal(new LoopRange(newStart, newEnd), LaunchkeyStudio.MovedLoop(new LoopRange(start, end), moveEnd, steps));

    [Theory]
    [InlineData(0, 4, 1)]
    [InlineData(3.9, 4, 1)]
    [InlineData(4, 4, 2)]
    [InlineData(7, 3, 3)]
    public void The_first_turn_loops_the_bar_of_the_playhead(double beats, double beatsPerBar, int bar) =>
        Assert.Equal(new LoopRange(bar, bar), LaunchkeyStudio.FirstLoop(beats, beatsPerBar));

    private const string Sectioned = """
        composition "t" { ample 4  tempo 100  master-seed 5 }

        midi-clip c at 1 for 2 {
          notes "1:0:1:60:100"
        }

        synth lead {
          osc 1 { wave saw }
          filter 1 { type lowpass  cutoff 400 Hz }
          amp { attack 220 ms }
          from c.notes -> notes
        }

        delay echo {
          loop { high-cut 4000 Hz }
          from lead.audio -> audio
        }
        """;

    // Pins: the encoders listed the flat options of a block with sections, at values the block does not play
    [Fact]
    public void A_synth_with_sections_has_the_options_of_its_sections_at_the_values_it_plays()
    {
        LaunchkeyParameter[] page = [.. LaunchkeyPages.PageOf("synth", LaunchkeyParameters.OfBlock(Parse(Sectioned), Spec, "lead"))];
        Assert.Equal(
            ["filter1.cutoff", "filter1.resonance", "amp.attack", "amp.decay", "amp.sustain", "amp.release", "osc1.fine", "gain"], page.Take(8).Select(LaunchkeyPages.NameOf));
        Assert.Equal(("400 Hz", "220 ms", "200 ms", "100%"), (page[0].Knob.Text, page[2].Knob.Text, page[3].Knob.Text, page[4].Knob.Text));
        Assert.DoesNotContain(page.Select(LaunchkeyPages.NameOf), n => SynthVersions.OneParameters.Contains(n));
        string[] echo = [.. LaunchkeyParameters.OfBlock(Parse(Sectioned), Spec, "echo").Select(LaunchkeyPages.NameOf)];
        Assert.Contains("mix", echo);   // a delay with sections reads it
        Assert.Contains("loop.high-cut", echo);
    }

    [Fact]
    public void A_synth_without_an_envelope_section_has_its_envelope_on_the_encoders()
    {
        AmpleDocument doc = Parse(Sectioned.ReplaceLineEndings("\n").Replace("  amp { attack 220 ms }\n", string.Empty, StringComparison.Ordinal));
        LaunchkeyParameter attack = LaunchkeyParameters.OfBlock(doc, Spec, "lead").Single(p => LaunchkeyPages.NameOf(p) == "amp.attack");
        Assert.Equal("2 ms", attack.Knob.Text);
        EditResult written = Edits.SetParameter(doc, "lead", "amp.attack", attack.At(0.9).Value, Spec);
        Assert.True(written.Ok);
    }

    [Theory]
    [InlineData("lead", "cutoff", "filter1.cutoff")]
    [InlineData("lead", "attack", "amp.attack")]
    [InlineData("lead", "detune", null)]   // no unison: the fine tune of an oscillator is something else
    [InlineData("lead", "gain", "gain")]
    [InlineData("echo", "mix", "mix")]
    public void A_mapping_to_a_flat_option_goes_to_the_one_in_its_section(string block, string name, string? home)
    {
        BlockNode node = Parse(Sectioned).Blocks.Single(b => b.Name == block);
        Assert.Equal(home, LaunchkeySections.HomeOf(node, Spec.Templates[node.Type], name));
    }

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false });
}
