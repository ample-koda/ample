using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

public sealed class SynthEditingTests
{
    private const string Song = "composition \"s\" { ample 1  tempo 100  master-seed 1 }\n\nsynth lead {\n  gain -6 dB\n  osc 1 { wave saw }\n  filter 1 { type lowpass  cutoff 800 Hz }\n"
        + "  lfo 1 { shape sine  rate 2 Hz }\n  mod 1 { from lfo1  to filter1.cutoff  amount 20 % }\n}\n";

    private static readonly SpecData Spec = LoadSpec();

    private static SpecData LoadSpec()
    {
        return SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
    }

    private static AmpleDocument Parse(string text)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        return Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false });
    }

    [Fact]
    public void A_section_is_added_with_the_next_number_and_removed_again()
    {
        (string? added, string? error) = SynthEditing.Add(Parse(Song), Song, "lead", "osc");
        Assert.Null(error);
        Assert.Contains("  osc 2 { wave saw  level -6 dB }\n", added, StringComparison.Ordinal);
        Assert.DoesNotContain(Parse(added!).Diagnostics, d => d.Severity == Severity.Error);
        (string? removed, _) = SynthEditing.Remove(Parse(added!), added!, "lead", "osc2");
        Assert.Equal(Song, removed);
    }

    [Fact]
    public void A_section_that_shares_its_line_is_not_removed_blindly()
    {
        string shared = Song.Replace("  osc 1 { wave saw }\n", "  osc 1 { wave saw }  gain 1\n", StringComparison.Ordinal);
        (string? text, string? error) = SynthEditing.Remove(Parse(shared), shared, "lead", "osc1");
        Assert.Null(text);
        Assert.NotNull(error);
    }

    [Fact]
    public void Every_preset_is_a_patch_that_parses_without_errors()
    {
        foreach (string name in SynthEditing.Presets.Keys)
        {
            (string? text, string? error) = SynthEditing.ApplyPreset(Parse(Song), Song, "lead", name);
            Assert.Null(error);
            Assert.DoesNotContain(Parse(text!).Diagnostics, d => d.Severity == Severity.Error);
        }
    }

    [Fact]
    public void The_curves_have_the_right_shape()
    {
        IReadOnlyList<(double X, double Y)> adsr = SynthEditing.Envelope(10, 100, 0.5, 200);
        Assert.Equal(5, adsr.Count);
        Assert.Equal(1.0, adsr[1].Y);
        Assert.Equal(0.5, adsr[2].Y);
        Assert.Equal(1.0, adsr[4].X);
        Assert.Equal(1.0, SynthEditing.Lfo("saw", 0.999), 2);
        Assert.True(SynthEditing.FilterDb("lowpass", 1000, 0.1, 100) > SynthEditing.FilterDb("lowpass", 1000, 0.1, 10000));
        Assert.True(SynthEditing.FilterDb("highpass", 1000, 0.1, 100) < SynthEditing.FilterDb("highpass", 1000, 0.1, 10000));
        Assert.Equal(600, SynthEditing.Number("600 ms", 0));
    }

    [Fact]
    public void A_value_in_kHz_or_seconds_is_read_in_Hz_or_ms()
    {
        Assert.Equal(2000, SynthEditing.Number("2 kHz", 0));
        Assert.Equal(1500, SynthEditing.Number("1.5 s", 0));
        Assert.Equal(600, SynthEditing.Number("600 ms", 0));
        Assert.Equal(800, SynthEditing.Number("800 Hz", 0));
    }

    [Fact]
    public void A_section_that_a_mod_slot_uses_is_not_removed()
    {
        (string? removed, string? error) = SynthEditing.Remove(Parse(Song), Song, "lead", "lfo1");
        Assert.Null(removed);
        Assert.Contains("mod1", error, StringComparison.Ordinal);
        Assert.NotNull(SynthEditing.Remove(Parse(Song), Song, "lead", "mod1").Text);
    }

    [Fact]
    public void A_comment_in_a_mod_slot_does_not_keep_a_section_and_a_real_use_does()
    {
        string commented = Song.Replace("  mod 1 { from lfo1  to filter1.cutoff  amount 20 % }\n",
            "  osc 2 { wave square }\n  mod 1 {\n    # was osc2, osc1\n    from lfo1  to filter1.cutoff  amount 20 %\n  }\n", StringComparison.Ordinal);
        (string? removed, string? error) = SynthEditing.Remove(Parse(commented), commented, "lead", "osc2");
        Assert.Null(error);
        Assert.NotNull(removed);
        Assert.Contains("mod1", SynthEditing.Remove(Parse(commented), commented, "lead", "lfo1").Error, StringComparison.Ordinal);
        SectionNode mod = new() { Kind = "mod", Path = "mod1" };
        mod.Parameters.Add(new Parameter("to", "filter10.cutoff", 0));
        Assert.False(SynthEditing.References(mod, "filter1"));
        Assert.True(SynthEditing.References(mod, "filter10"));
    }

    [Fact]
    public void A_quoted_source_or_destination_still_keeps_its_section()
    {
        // the patch reader reads from, to and via without their quotes: from "lfo1" is a use of lfo1
        foreach ((string slot, string path) in new[]
        {
            ("mod 1 { from \"lfo1\"  to filter1.cutoff  amount 20 % }", "lfo1"),
            ("mod 1 { from lfo1  to \"filter1.cutoff\"  amount 20 % }", "filter1"),
            ("mod 1 { from env1  to osc1.pitch  via \"lfo1\"  amount 20 % }", "lfo1"),
        })
        {
            string text = Song.Replace("  mod 1 { from lfo1  to filter1.cutoff  amount 20 % }\n", "  env 1 { attack 5 ms }\n  " + slot + "\n", StringComparison.Ordinal);
            Assert.Contains("mod1", SynthEditing.Remove(Parse(text), text, "lead", path).Error ?? string.Empty, StringComparison.Ordinal);
        }

        SectionNode named = new() { Kind = "mod", Path = "mod1" };
        named.Parameters.Add(new Parameter("from", "lfo2", 0));
        named.Parameters.Add(new Parameter("to", "osc2.pitch", 0));
        named.Parameters.Add(new Parameter("label", "\"lfo1 to osc1\"", 0));   // only from, to and via name sections
        Assert.False(SynthEditing.References(named, "lfo1"));
        Assert.False(SynthEditing.References(named, "osc1"));
        Assert.False(SynthEditing.References(named, "LFO2"));   // names are case sensitive, as in the patch reader
        Assert.True(SynthEditing.References(named, "osc2"));
    }

    [Fact]
    public void A_preset_does_not_wipe_text_that_shares_a_line_with_the_sections()
    {
        string song = Song.Replace("amount 20 % }\n", "amount 20 % }  gain -3 dB\n", StringComparison.Ordinal);
        (string? text, string? error) = SynthEditing.ApplyPreset(Parse(song), song, "lead", "Pluck");
        Assert.Null(text);
        Assert.NotNull(error);
    }

    [Fact]
    public void Options_the_song_does_not_write_are_offered_too()
    {
        SectionNode mod = Parse(Song).Blocks.First(b => b.Name == "lead").Sections.First(s => s.Kind == "mod");
        SectionSpec spec = Spec.Templates["synth"].Sections.First(s => s.Kind == "mod");
        IReadOnlyList<string> names = SynthEditing.OptionNames(mod, spec);
        Assert.Equal(["from", "to", "amount"], names.Take(3));
        Assert.Contains("curve", names);
        Assert.Contains("smooth", names);
    }

    [Theory, Trait("Tracker", "S-UI-64")]
    [InlineData("synth lead {\n  osc 1 { wave saw }\n}\n", "voice")]
    [InlineData("sampler lead {\n  file hit.wav\n  sustain-loop { mode forward }\n}\n", "voice")]
    [InlineData("sampler lead {\n  file hit.wav\n  voice { mode poly }\n}\n", "sustain-loop")]
    public void The_voice_and_the_held_loop_are_there_once(string block, string kind)
    {
        string song = "composition \"s\" { ample 4  tempo 100  master-seed 1 }\n\n" + block;
        (string? added, string? error) = SynthEditing.Add(Parse(song), song, "lead", kind);
        Assert.Null(error);
        Assert.Single(Parse(added!).Blocks.Single().Sections, s => s.Kind == kind);
        (string? twice, string? refused) = SynthEditing.Add(Parse(added!), added!, "lead", kind);
        Assert.Null(twice);
        Assert.Contains(kind + " already.", refused, StringComparison.Ordinal);
        (string? removed, _) = SynthEditing.Remove(Parse(added!), added!, "lead", kind);
        Assert.Equal(song, removed);
    }
}
