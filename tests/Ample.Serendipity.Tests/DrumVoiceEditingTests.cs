using System.Globalization;
using System.IO;
using Ample.Audio.Voice;
using Ample.Docs;

namespace Ample.Serendipity.Tests;

/// <summary>The drum voice editor's "randomize a little" (NT9 d): the same seed gives the same changes, each a time or the cutoff of a voice within 10 % of its value.</summary>
public sealed class DrumVoiceEditingTests
{
    private static readonly (string, DrumVoiceSpec)[] Kit = [("kick", Ample.Audio.Voice.DrumVoice.Presets["808-kick"]), ("hat", Ample.Audio.Voice.DrumVoice.Presets["808-hat"])];

    [Fact]
    public void The_same_seed_gives_the_same_changes_and_every_value_stays_within_ten_percent()
    {
        IReadOnlyList<(string Name, string Value)> one = DrumVoiceEditing.Randomize(Kit, 7);
        Assert.Equal(one, DrumVoiceEditing.Randomize(Kit, 7));
        Assert.NotEqual(one, DrumVoiceEditing.Randomize(Kit, 8));
        Assert.Equal(10, one.Count);
        Assert.Equal(["voice.kick.pitch-decay", "voice.kick.tone-decay", "voice.kick.noise-decay", "voice.kick.decay", "voice.kick.cutoff"], one.Take(5).Select(c => c.Name));
        DrumVoiceSpec kick = Ample.Audio.Voice.DrumVoice.Presets["808-kick"];
        double[] before = [kick.PitchDecayMs, kick.ToneDecayMs, kick.NoiseDecayMs, kick.DecayMs, kick.NoiseCutoff];
        for (int i = 0; i < 5; i++)
        {
            double value = double.Parse(one[i].Value.Split(' ')[0], CultureInfo.InvariantCulture);
            Assert.InRange(value, (before[i] * 0.9) - 0.05, (before[i] * 1.1) + 0.05);
        }
    }

    private static readonly Ample.Language.SpecData Spec = LoadSpec();

    private static Ample.Language.SpecData LoadSpec()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return SpecRoot.At(dir ?? throw new DirectoryNotFoundException("spec")).LoadSpecData();
    }

    private static (Ample.Language.AmpleDocument Doc, string Text) Song(string voice) =>
        (Ample.Language.Parser.Parse(SongText(voice), Spec, new Ample.Language.ParseOptions { RequireProjectLine = false, Experimental = ["sections"] }), SongText(voice));

    private static string SongText(string voice) =>
        "composition \"t\" { ample 1  tempo 120  master-seed 1 }\n\ndrum-voice kit {\n  voice snare {\n" + voice + "  }\n  pattern snare:x...\n}\n";

    [Fact]
    public void A_mode_and_a_metal_section_are_added_inside_the_voice_and_taken_out_again()
    {
        (Ample.Language.AmpleDocument doc, string text) = Song("    tone 80 %\n");
        (string? withMode, string? error) = DrumVoiceEditing.AddNested(doc, text, "kit", "snare", "mode");
        Assert.Null(error);
        Assert.Contains("    mode 1 { ratio 1.59  level 50 %  decay 300 ms }\n  }", withMode);
        Ample.Language.AmpleDocument again = Ample.Language.Parser.Parse(withMode!, Spec, new Ample.Language.ParseOptions { RequireProjectLine = false, Experimental = ["sections"] });
        (string? two, _) = DrumVoiceEditing.AddNested(again, withMode!, "kit", "snare", "mode");
        Assert.Contains("mode 2 {", two);
        (string? metal, _) = DrumVoiceEditing.AddNested(again, withMode!, "kit", "snare", "metal");
        Assert.Contains("    metal { base 350 Hz  decay 100 ms }", metal);
        Ample.Language.AmpleDocument withMetal = Ample.Language.Parser.Parse(metal!, Spec, new Ample.Language.ParseOptions { RequireProjectLine = false, Experimental = ["sections"] });
        Assert.Equal("snare has a metal layer already.", DrumVoiceEditing.AddNested(withMetal, metal!, "kit", "snare", "metal").Error);
        (string? removed, _) = DrumVoiceEditing.RemoveNested(again, withMode!, "kit", "snare", again.Blocks[0].Sections[0].Sections[0].Path);
        Assert.Equal(text, removed);
    }

    [Fact]
    public void A_voice_takes_six_modes_and_no_more()
    {
        string six = string.Concat(Enumerable.Range(1, 6).Select(i => $"    mode {i} {{ ratio 2  level 10 %  decay 100 ms }}\n"));
        (Ample.Language.AmpleDocument doc, string text) = Song(six);
        Assert.Contains("6 modes already", DrumVoiceEditing.AddNested(doc, text, "kit", "snare", "mode").Error);
    }

    [Fact]
    public void Randomize_keeps_the_end_of_a_cutoff_sweep()
    {
        DrumVoiceSpec swept = Ample.Audio.Voice.DrumVoice.Presets["808-hat"] with { NoiseCutoffEnd = 300 };
        Assert.Contains(DrumVoiceEditing.Randomize([("hat", swept)], 7), c => c.Name == "voice.hat.cutoff" && c.Value.EndsWith("Hz..300Hz", StringComparison.Ordinal));
    }

    [Fact]
    public void A_voice_on_one_line_gets_its_mode_in_front_of_the_closing_brace_and_loses_it_again()
    {
        string text = "composition \"t\" { ample 1  tempo 120  master-seed 1 }" + "\n\ndrum-voice kit {\n  voice kick { preset 808-kick  decay 600ms }\n  pattern kick:x...\n}\n";
        Ample.Language.ParseOptions options = new() { RequireProjectLine = false, Experimental = ["sections"] };
        (string? added, string? error) = DrumVoiceEditing.AddNested(Ample.Language.Parser.Parse(text, Spec, options), text, "kit", "kick", "mode");
        Assert.Null(error);
        Assert.Contains("  voice kick { preset 808-kick  decay 600ms  mode 1 { ratio 1.59  level 50 %  decay 300 ms } }\n", added);
        Ample.Language.AmpleDocument again = Ample.Language.Parser.Parse(added!, Spec, options);
        Assert.Single(again.Blocks[0].Sections[0].Sections);
        (string? removed, string? error2) = DrumVoiceEditing.RemoveNested(again, added!, "kit", "kick", again.Blocks[0].Sections[0].Sections[0].Path);
        Assert.Null(error2);
        Assert.Equal(text.Replace("decay 600ms }", "decay 600ms }"), removed!.Replace("decay 600ms }", "decay 600ms }"));
    }
}
