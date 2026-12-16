namespace Ample.Language.Tests;

/// <summary>
/// The bar of MIDI notes (MidiMeter, #2554): the word or the version decides, and the step from ample 2 keeps the sound of old songs that are not in 4/4,
/// while a 4/4 song (where both bars are the same) gets no word and no note.
/// </summary>
public sealed class MidiMeterTests
{
    private const string Clip = "midi-clip n at 1 for 1 {\n  bars 1\n  notes 1:0:1:60:100\n}\n\n";

    private const string Blocks = "midi m at 1 for 2 {\n  file song.mid\n  bars 2\n}\n\n"
        + "gm g at 1 for 1 {\n  from n.notes -> notes\n}\n\n"
        + "midi-render r at 1 for 1 {\n  from n.notes -> notes\n}\n\n"
        + "gm set at 1 for 1 {\n  meter song\n  from n.notes -> notes\n}\n\n"
        + "synth s at 1 for 1 {\n  from n.notes -> notes\n}\n\n";

    private static readonly string[] WithMeter = ["m", "g", "r", "set"];

    private static readonly string[] WithoutWord = ["m", "g", "r"];

    private static string Head(int version, string meter) => $"composition \"x\" {{ ample {version}  tempo 120  meter {meter}  master-seed 1 }}\n\n";

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Corpus.Spec);

    private static BlockNode Block(AmpleDocument doc, string name) => doc.Blocks.Single(b => b.Name == name);

    private static string? Meter(AmpleDocument doc, string name) => Block(doc, name).Parameters.SingleOrDefault(p => p.Name == "meter")?.Value;

    [Theory]
    [InlineData(null, 1, false)]
    [InlineData(null, 2, false)]
    [InlineData(null, 3, true)]
    [InlineData("song", 2, true)]
    [InlineData("\"song\"", 1, true)]
    [InlineData("ample-legacy-v0.2.2", 3, false)]
    [InlineData("ample-legacy-v0.2.2  # the old bar", 3, false)]
    [InlineData("\"ample-legacy-v0.2.2\"", 3, false)]
    public void The_bar_of_the_notes_follows_the_meter_line_else_the_version(string? written, int version, bool song) =>
        Assert.Equal(song, MidiMeter.FollowsSong(written, version));

    [Theory]
    [InlineData(4.0, 4, 1)]
    [InlineData(3.0, 3, 1)]
    [InlineData(5.0, 5, 1)]
    [InlineData(3.5, 7, 2)]     // 7/8
    [InlineData(1.25, 5, 4)]    // 5/16
    [InlineData(32.0, 32, 1)]   // 16/2
    public void A_bar_is_an_exact_fraction_of_quarters(double quarters, long over1, long over2) =>
        Assert.Equal((over1, over2), MidiMeter.Fraction(quarters));

    [Fact]
    public void An_ample_2_block_counts_four_quarters_and_an_ample_3_block_the_meter_of_the_song()
    {
        string body = Clip + Blocks;
        AmpleDocument two = Parse(Head(2, "3/4") + body), three = Parse(Head(3, "3/4") + body);
        Assert.Equal((4L, 1L), MidiMeter.BarOf(Block(two, "g"), AmpleVersions.Of(two), 3));
        Assert.Equal((3L, 1L), MidiMeter.BarOf(Block(three, "g"), AmpleVersions.Of(three), 3));
        // carried for the build: the step writes the word, so the reading does not depend on the song line any more
        AmpleDocument built = AmpleVersions.ForBuild(two);
        Assert.Equal(MidiMeter.Legacy, Meter(built, "g"));
        Assert.Equal((4L, 1L), MidiMeter.BarOf(Block(built, "g"), AmpleVersions.Current, 3));
    }

    [Theory]
    [InlineData("3/4")]
    [InlineData("5/4")]
    [InlineData("6/8")]
    [InlineData("7/8")]
    public void Migrating_an_ample_2_song_outside_4_4_writes_the_legacy_word_into_midi_gm_and_midi_render_and_keeps_a_written_meter(string meter)
    {
        string text = Head(2, meter) + Clip + Blocks;
        SongMigrationPlan plan = AmpleMigration.Plan(text, Corpus.Spec, to: 3);   // the step 2 to 3
        Assert.Equal(2, plan.From);
        Assert.Equal(3, plan.To);
        AmpleDocument after = Parse(plan.Text), before = Parse(text);
        Assert.Equal(MidiMeter.Legacy, Meter(after, "m"));
        Assert.Equal(MidiMeter.Legacy, Meter(after, "g"));
        Assert.Equal(MidiMeter.Legacy, Meter(after, "r"));
        Assert.Equal("song", Meter(after, "set"));
        Assert.Null(Meter(after, "s"));   // a synth places its notes by the song's meter in every version
        Assert.DoesNotContain(after.Diagnostics, d => d.Severity == Severity.Error);
        foreach (string name in WithMeter)
        {
            Assert.Equal(MidiMeter.FollowsSong(Block(before, name), 2), MidiMeter.FollowsSong(Block(after, name), 3));
        }
    }

    [Fact]
    public void A_4_4_song_gets_no_legacy_word_and_no_migration_note()
    {
        string text = Head(2, "4/4") + Clip + Blocks;
        SongMigrationPlan plan = AmpleMigration.Plan(text, Corpus.Spec);
        AmpleDocument after = Parse(plan.Text);
        Assert.All(WithoutWord, name => Assert.Null(Meter(after, name)));
        Assert.DoesNotContain(Parse(text).Diagnostics, d => d.Code == "AMP1150");
        Assert.Null(Meter(AmpleVersions.ForBuild(Parse(text)), "g"));
    }

    [Fact]
    public void An_ample_2_song_in_3_4_with_a_gm_gets_the_migration_note()
    {
        Diagnostic note = Assert.Single(Parse(Head(2, "3/4") + Clip + "gm g at 1 for 1 {\n  from n.notes -> notes\n}\n\n").Diagnostics, d => d.Code == "AMP1150");
        Assert.Contains("meter " + MidiMeter.Legacy, note.Fix!.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_templates_take_the_two_words_and_default_to_the_song()
    {
        foreach (string type in MidiMeter.Types)
        {
            Assert.Equal(MidiMeter.Song, Corpus.Spec.Templates[type].Parameters["meter"]);
            Assert.Equal([MidiMeter.Song, MidiMeter.Legacy], Corpus.Spec.Templates[type].ParameterSpecs["meter"].Options!);
        }
    }
}
