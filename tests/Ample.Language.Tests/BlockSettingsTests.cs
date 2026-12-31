namespace Ample.Language.Tests;

/// <summary>Only the settings of a copied block, onto a block that is there (<see cref="BlockSettings"/>).</summary>
public sealed class BlockSettingsTests
{
    private const string Head = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\n";
    private const string Riff = "midi-clip riff at 1 for 4 {\n  notes \"1:0:1:60:100\"\n}\n\n";
    private const string Pad = "synth pad at 5 for 4 {\n  wave triangle\n  attack 80 ms   # slow\n  from riff.notes -> notes\n}\n";

    private static readonly SongEditContext Context = new(Corpus.Spec, Parse, () => new ParseOptions());

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Corpus.Spec, new ParseOptions { RequireProjectLine = false });

    private static string Say(BlockSetting s) => $"{s.Name}: {s.Was ?? "-"} > {s.Value ?? "-"} {(s.On ? "on" : "off")}";

    private static IReadOnlyList<BlockSetting> List(string from, string to) => BlockSettings.List(Parse(Head + Riff + from), "lead", Parse(Head + Riff + to), "pad", Corpus.Spec);

    [Fact]
    public void What_differs_is_listed_and_what_only_the_other_block_says_is_taken_away()
    {
        IReadOnlyList<BlockSetting> list = List("synth lead {\n  wave saw\n  release 250 ms\n  from riff.notes -> notes\n}\n", Pad);
        Assert.Equal(["wave: triangle > saw on", "release: - > 250 ms on", "attack: 80 ms > - on"], list.Select(Say));
        SongEditResult made = BlockSettings.Write(Head + Riff + Pad, Context, "pad", list);
        Assert.True(made.Ok, made.Error);
        BlockNode pad = Parse(made.Text!).Blocks.Single(b => b.Name == "pad");
        Assert.Equal(["release 250 ms", "wave saw"], pad.Parameters.Select(p => $"{p.Name} {p.Value}").Order(StringComparer.Ordinal));
        Assert.Equal((5, 4), (pad.Parts.Single().At, pad.Parts.Single().Length));   // its place and its cable stay
        Assert.Equal("riff", pad.Froms.Single().Block);
    }

    [Fact]
    public void Notes_files_and_values_that_read_another_block_are_off_at_first()
    {
        IReadOnlyList<BlockSetting> list = BlockSettings.List(
            Parse(Head + "curve sweep {\n}\n\nfilter lead {\n  cutoff 110 Hz + 1100 * sweep.level\n  resonance 2\n}\n"), "lead", Parse(Head + "filter pad {\n}\n"), "pad", Corpus.Spec);
        Assert.Equal(["cutoff: - > 110 Hz + 1100 * sweep.level off", "resonance: - > 2 on"], list.Select(Say));
        IReadOnlyList<BlockSetting> file = BlockSettings.List(
            Parse(Head + "import-audio lead {\n  file a.wav\n  gain -3 dB\n}\n"), "lead", Parse(Head + "import-audio pad {\n  file b.wav\n}\n"), "pad", Corpus.Spec);
        Assert.Equal(["file: b.wav > a.wav off", "gain: - > -3 dB on"], file.Select(Say));
    }

    [Fact]
    public void Another_type_gets_only_the_settings_that_mean_the_same()
    {
        IReadOnlyList<BlockSetting> list = BlockSettings.List(
            Parse(Head + "reverb lead {\n  mix 25 %\n  size 40\n}\n"), "lead", Parse(Head + "delay pad {\n  mix 10 %\n  feedback 20 %\n}\n"), "pad", Corpus.Spec);
        Assert.Contains("mix: 10 % > 25 % on", list.Select(Say));
        Assert.DoesNotContain(list, s => s.Name is "size" or "feedback");
    }

    [Fact]
    public void A_section_goes_as_a_whole_with_its_lines_and_one_the_copy_does_not_have_goes_away()
    {
        const string From = "synth lead {\n  osc 1 {\n    wave saw\n    level -6 dB\n  }\n  env 1 {\n    attack 5 ms\n  }\n  from riff.notes -> notes\n}\n";
        const string To = "synth pad {\n  osc 1 {\n    wave sine\n  }\n  osc 2 {\n    wave square\n  }\n  from riff.notes -> notes\n}\n";
        IReadOnlyList<BlockSetting> list = List(From, To);
        Assert.Equal(["osc1", "env1", "osc2"], list.Select(s => s.Name));
        SongEditResult made = BlockSettings.Write(Head + Riff + To, Context, "pad", list);
        Assert.True(made.Ok, made.Error);
        BlockNode pad = Parse(made.Text!).Blocks.Single(b => b.Name == "pad");
        Assert.Equal(["env1", "osc1"], pad.Sections.Select(s => s.Path).Order(StringComparer.Ordinal));
        Assert.Contains("  osc 1 {\n    wave saw\n    level -6 dB\n  }\n", made.Text, StringComparison.Ordinal);
        Assert.Empty(BlockSettings.List(Parse(Head + Riff + From), "lead", Parse(made.Text!), "pad", Corpus.Spec));   // equal now
    }

    [Fact]
    public void A_value_that_reads_a_block_gives_way_and_nothing_chosen_is_refused()
    {
        string song = Head + "curve sweep {\n}\n\nfilter pad {\n  cutoff 110 Hz + 1100 * sweep.level\n}\n";
        SongEditResult made = BlockSettings.Write(song, Context, "pad", [new("cutoff", "900 Hz", "110 Hz + 1100 * sweep.level", true)]);
        Assert.True(made.Ok, made.Error);
        Assert.Equal("900 Hz", Parse(made.Text!).Blocks.Single(b => b.Name == "pad").Parameters.Single().Value);
        Assert.Equal("No setting is chosen.", BlockSettings.Write(song, Context, "pad", []).Error);
        Assert.Equal("There is no block named \"x\".", BlockSettings.Write(song, Context, "x", []).Error);
    }
}
