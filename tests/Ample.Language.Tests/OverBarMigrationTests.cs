namespace Ample.Language.Tests;

/// <summary>
/// A note that ends after its bar is an error up to ample 3 (AMP2012) and is read from ample 4: the migration of a song with one goes through, and writes for every reader of the clip what it
/// writes for the tied pieces, the form that the older song may have.
/// </summary>
public sealed class OverBarMigrationTests
{
    private const string Long = "1:2:4:60:100", Pieces = "1:2:2:60:100;tie=0 2:0:2:60:100;tie=0";

    public static TheoryData<int, string> Readers()
    {
        TheoryData<int, string> rows = [];
        foreach (int version in new[] { 1, 2, 3 })
        {
            rows.Add(version, "sampler v {\n  file a.wav\n  mode hold\n  from c.notes -> notes\n}\n");
            rows.Add(version, "synth v {\n  from c.notes -> notes\n}\n");
            rows.Add(version, "piano v {\n  from c.notes -> notes\n}\n");
            rows.Add(version, "midi-render v {\n  from c.notes -> notes\n}\n");
            rows.Add(version, "gm v {\n  file a.sf2\n  from c.notes -> notes\n}\n");
            rows.Add(version, "arpeggiator a {\n  from c.notes -> notes\n}\n\nsynth v {\n  from a.notes -> notes\n}\n");
            rows.Add(version, "transpose t {\n  semitones 12\n  from c.notes -> notes\n}\n\nsampler v {\n  file a.wav\n  from t.notes -> notes\n}\n");
        }

        return rows;
    }

    [Theory]
    [MemberData(nameof(Readers))]
    public void The_migration_writes_for_every_reader_what_it_writes_for_the_tied_pieces(int version, string readers)
    {
        string pieces = AmpleMigration.Plan(Song(version, Pieces, readers), Corpus.Spec).Text;
        Assert.Contains(Pieces, pieces, StringComparison.Ordinal);
        Assert.Equal(pieces.Replace(Pieces, Long, StringComparison.Ordinal), AmpleMigration.Plan(Song(version, Long, readers), Corpus.Spec).Text);
    }

    // a step that looks for the mark ;tie= itself finds none in a long note: no word for the old reading is written, and there is no old sound to keep, so it is one whole note
    [Theory]
    [InlineData(1, Long, "midi-clip s {\n  notes clip(\"c\") |> strum(20ms)\n}\n", "ties=restrike")]
    [InlineData(2, Long, "midi-clip s {\n  notes c.notes |> humanize(10ms, 5) |> strum(20ms)\n}\n\nsynth v {\n  from s.notes -> notes\n}\n",
        "tied-notes ample-legacy")]
    [InlineData(3, Long, "midi-clip s {\n  notes c.notes |> humanize(10ms, 5) |> strum(20ms)\n}\n\nsynth v {\n  from s.notes -> notes\n}\n",
        "tied-notes ample-legacy")]
    [InlineData(3, Long + ";bend=200", "synth s {\n  from c.notes -> notes\n}\n", "  bends ")]
    public void A_long_note_gets_no_word_for_the_old_reading_of_a_tie_that_was_not_written(int version, string notes, string reader, string word)
    {
        string song = Song(version, notes, reader);
        string pieces = song.Replace(notes, notes.Contains("bend", StringComparison.Ordinal) ? "1:2:2:60:100;bend=200;tie=0 2:0:2:60:100;bend=200;tie=0" : Pieces, StringComparison.Ordinal);
        Assert.Contains(word, AmpleMigration.Plan(pieces, Corpus.Spec).Text, StringComparison.Ordinal);
        Assert.DoesNotContain(word, AmpleMigration.Plan(song, Corpus.Spec).Text, StringComparison.Ordinal);
    }

    // through a pipeline the word for the old reading of a tie is the only thing that differs from the migrated song with the pieces
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void Through_a_pipeline_the_two_texts_differ_in_that_word_and_the_notes_only(int version)
    {
        const string reader = "midi-clip s {\n  notes c.notes |> humanize(10ms, 5) |> strum(20ms)\n}\n\nsynth v {\n  from s.notes -> notes\n}\n";
        string[] pieces = AmpleMigration.Plan(Song(version, Pieces, reader), Corpus.Spec).Text.Replace(Pieces, Long, StringComparison.Ordinal).Split('\n');
        string[] rest = [.. pieces.Where(line => !line.TrimStart().StartsWith("tied-notes ", StringComparison.Ordinal))];
        Assert.InRange(pieces.Length - rest.Length, 1, 2);   // the clip with the pieces, the clip that reads it, or both
        Assert.Equal(rest, AmpleMigration.Plan(Song(version, Long, reader), Corpus.Spec).Text.Split('\n'));
    }

    [Theory]
    [InlineData("notes \"" + Long + "\"")]
    [InlineData("notes {\n    note C4  at 1:2  len 4  vel 100\n  }")]
    [InlineData("ppq 960\n  notes 1:1920:3840:60:100;bend=200")]
    [InlineData("notes 1:3:9:60:100 1:0:1:64:90")]
    public void Every_way_to_write_the_notes_goes_through(string notes)
    {
        string song = Song(3, Long, "synth v {\n  from c.notes -> notes\n}\n").Replace("notes " + Long, notes, StringComparison.Ordinal);
        AmpleDocument after = Parser.Parse(AmpleMigration.Plan(song, Corpus.Spec).Text, Corpus.Spec);
        Assert.DoesNotContain(after.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Contains(notes, after.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_step_that_writes_a_long_note_for_tied_pieces_is_refused()
    {
        // an older song plays the pieces, and not every reader joins them: the two texts are never taken for the same
        UpgradeStep joins = new(3, "joins", new HashSet<string> { "midi-clip" }, b => AmpleVersions.WithValues(b, p => p.Name == "notes" ? Long : p.Value));
        Assert.Throws<InvalidOperationException>(() => AmpleMigration.Plan(Song(3, Pieces, string.Empty), Corpus.Spec, [joins]));
    }

    private static string Song(int version, string notes, string readers) =>
        $"composition \"x\" {{ ample {version}  tempo 120  master-seed 1 }}\n\nmidi-clip c {{\n  notes {notes}\n}}\n\n{readers}";
}
