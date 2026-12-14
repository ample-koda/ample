namespace Ample.Language.Tests;

/// <summary>The fields of a block type that the hover sends next to its text, so the Remix editor can draw a card (Queries.BlockCardAt).</summary>
public sealed class BlockCardTests
{
    private const string Song = "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\nmidi-clip c at 1 for 1 {\n  notes 1:0:1:60:100\n}\n\n"
        + "mda-piano left at 1 for 1 {\n  decay 60 %\n  gain -3 dB\n  from c.notes -> notes\n}\n";

    private static (int Line, int Col) At(string needle, int skip = 0)
    {
        string[] lines = Song.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            int c = lines[i].IndexOf(needle, StringComparison.Ordinal);
            if (c >= 0) return (i + 1, c + 1 + skip);
        }

        throw new InvalidOperationException(needle);
    }

    [Fact]
    public void The_type_word_of_a_header_gives_the_card_with_what_the_block_writes()
    {
        AmpleDocument doc = Parser.Parse(Song, Corpus.Spec);
        (int line, int col) = At("mda-piano", 2);
        BlockCard card = Queries.BlockCardAt(doc, Corpus.Spec, line, col)!;
        Assert.Equal("mda-piano", card.Id);
        Assert.Equal("mda Piano", card.Title);
        Assert.Equal("Instruments", card.Category);
        Assert.Equal(["notes", "midi"], card.Inputs.Single());
        Assert.Equal(["audio", "audio"], card.Outputs.Single());
        Assert.Contains(card.Parameters, p => p[0] == "muffle" && p[1] == "80.3 %");
        Assert.Equal(["decay=60 %", "gain=-3 dB"], card.Set.Select(p => p[0] + "=" + p[1]).Order(StringComparer.Ordinal));
        Assert.StartsWith(card.Title + " (mda-piano, version ", Queries.HoverAt(doc, Corpus.Spec, line, col), StringComparison.Ordinal);
    }

    [Fact]
    public void The_mda_dx10_has_a_card_with_its_preset_choice_and_what_the_block_writes()
    {
        const string song = "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\nmidi-clip c at 1 for 1 {\n  notes 1:0:1:60:100\n}\n\n"
            + "mda-dx10 keys at 1 for 1 {\n  preset e-bass\n  octave -1\n  from c.notes -> notes\n}\n";
        AmpleDocument doc = Parser.Parse(song, Corpus.Spec);
        BlockCard card = Queries.BlockCardAt(doc, Corpus.Spec, 7, 3)!;
        Assert.Equal("mda-dx10", card.Id);
        Assert.Equal("mda DX10", card.Title);
        Assert.Equal("Instruments", card.Category);
        Assert.Equal(["notes", "midi"], card.Inputs.Single());
        Assert.Equal(["audio", "audio"], card.Outputs.Single());
        Assert.Contains(card.Parameters, p => p[0] == "lfo-rate" && p[1] == "41.4 %");
        Assert.Equal(["octave=-1", "preset=e-bass"], card.Set.Select(p => p[0] + "=" + p[1]).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void The_mda_epiano_has_a_card_with_its_preset_choice_and_what_the_block_writes()
    {
        const string song = "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\nmidi-clip c at 1 for 1 {\n  notes 1:0:1:60:100\n}\n\n"
            + "mda-epiano keys at 1 for 1 {\n  preset tremolo\n  gain -6 dB\n  from c.notes -> notes\n}\n";
        AmpleDocument doc = Parser.Parse(song, Corpus.Spec);
        BlockCard card = Queries.BlockCardAt(doc, Corpus.Spec, 7, 3)!;
        Assert.Equal("mda-epiano", card.Id);
        Assert.Equal("mda ePiano", card.Title);
        Assert.Equal("Instruments", card.Category);
        Assert.Equal(["notes", "midi"], card.Inputs.Single());
        Assert.Equal(["audio", "audio"], card.Outputs.Single());
        Assert.Contains(card.Parameters, p => p[0] == "lfo-rate" && p[1] == "65 %");
        Assert.Equal(["gain=-6 dB", "preset=tremolo"], card.Set.Select(p => p[0] + "=" + p[1]).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void The_mda_leslie_has_a_card_with_its_speed_choice_and_what_the_block_writes()
    {
        const string song = "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\nmidi-clip c at 1 for 1 {\n  notes 1:0:1:60:100\n}\n\n"
            + "mda-epiano keys at 1 for 1 {\n  from c.notes -> notes\n}\n\nmda-leslie cabinet at 1 for 1 {\n  speed slow\n  output -3 dB\n"
            + "  from keys.audio -> audio\n}\n";
        AmpleDocument doc = Parser.Parse(song, Corpus.Spec);
        BlockCard card = Queries.BlockCardAt(doc, Corpus.Spec, 11, 3)!;
        Assert.Equal("mda-leslie", card.Id);
        Assert.Equal("mda Leslie", card.Title);
        Assert.Equal("Effects", card.Category);
        Assert.Equal(["audio", "audio"], card.Inputs.Single());
        Assert.Equal(["audio", "audio"], card.Outputs.Single());
        Assert.Contains(card.Parameters, p => p[0] == "crossover" && p[1] == "48 %");
        Assert.Equal(["output=-3 dB", "speed=slow"], card.Set.Select(p => p[0] + "=" + p[1]).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void The_mda_loudness_has_a_card_with_its_levels_and_what_the_block_writes()
    {
        const string song = "composition \"x\" { ample 2  tempo 100  master-seed 1 }\n\nmidi-clip c at 1 for 1 {\n  notes 1:0:1:60:100\n}\n\n"
            + "mda-epiano keys at 1 for 1 {\n  from c.notes -> notes\n}\n\nmda-loudness contour at 1 for 1 {\n  loudness 20 dB\n  link on\n"
            + "  from keys.audio -> audio\n}\n";
        AmpleDocument doc = Parser.Parse(song, Corpus.Spec);
        BlockCard card = Queries.BlockCardAt(doc, Corpus.Spec, 11, 3)!;
        Assert.Equal("mda-loudness", card.Id);
        Assert.Equal("mda Loudness", card.Title);
        Assert.Equal("Effects", card.Category);
        Assert.Equal(["audio", "audio"], card.Inputs.Single());
        Assert.Contains(card.Parameters, p => p[0] == "output" && p[1] == "0 dB");
        Assert.Equal(["link=on", "loudness=20 dB"], card.Set.Select(p => p[0] + "=" + p[1]).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void The_mda_subsynth_has_a_card_with_its_options_and_what_the_block_writes()
    {
        const string song = "composition \"x\" { ample 2  tempo 100  master-seed 1 }\n\nmidi-clip c at 1 for 1 {\n  notes 1:0:1:36:100\n}\n\n"
            + "bass low at 1 for 1 {\n  from c.notes -> notes\n}\n\nmda-subsynth sub at 1 for 1 {\n  type oscillator\n  level 60 %\n"
            + "  from low.audio -> audio\n}\n";
        AmpleDocument doc = Parser.Parse(song, Corpus.Spec);
        BlockCard card = Queries.BlockCardAt(doc, Corpus.Spec, 11, 3)!;
        Assert.Equal("mda-subsynth", card.Id);
        Assert.Equal("mda SubSynth", card.Title);
        Assert.Equal("Effects", card.Category);
        Assert.Equal(["audio", "audio"], card.Inputs.Single());
        Assert.Contains(card.Parameters, p => p[0] == "dry" && p[1] == "100 %");
        Assert.Equal(["level=60 %", "type=oscillator"], card.Set.Select(p => p[0] + "=" + p[1]).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void A_parameter_line_and_a_clip_note_give_no_card()
    {
        AmpleDocument doc = Parser.Parse(Song, Corpus.Spec);
        (int line, int col) = At("decay", 1);
        Assert.NotNull(Queries.HoverAt(doc, Corpus.Spec, line, col));
        Assert.Null(Queries.BlockCardAt(doc, Corpus.Spec, line, col));
        (line, col) = At("1:0:1:60:100", 1);
        Assert.Null(Queries.BlockCardAt(doc, Corpus.Spec, line, col));
    }
}
