namespace Ample.Language.Tests;

/// <summary>What a person runs on a whole song (format, migrate), tried on a song whose blocks stand on one line: every block, setting and cable is still there.</summary>
public sealed class OneLineWholeSongTests
{
    private const string Body = "midi-clip a at 1 for 1 { notes 1:0:1:60:100; sustain 64 }\nsynth good at 1 for 1 { release 200 ms;   attack 5 ms; from a.notes -> notes }\n"
        + "mixer mix { gains \"-3\"; from good.audio -> audio1 }\nmaster out { from mix.audio -> audio }\n";

    private static string Song(int version) => $"composition \"x\" {{ ample {version}  tempo 120  master-seed 1 }}\n" + Body;

    private static string[] Shape(string text)
    {
        AmpleDocument doc = Parser.Parse(text, Corpus.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        return [.. doc.Blocks.Select(b => $"{b.Type} {b.Name}: " + string.Join(", ", b.Parameters.Select(p => p.Name + "=" + p.Value))
            + " | " + string.Join(", ", b.Froms.Select(f => $"{f.Block}.{f.Output}->{f.Input}")))];
    }

    [Fact]
    public void Format_keeps_every_block_setting_and_cable_of_a_song_on_one_line()
    {
        string song = Song(4), formatted = Formatter.Format(song, Corpus.Spec);
        Assert.Equal(Shape(song), Shape(formatted));
        Assert.Equal(formatted, Formatter.Format(formatted, Corpus.Spec));
    }

    // the migration a person runs: its plan writes the song over several lines for the steps, and every block and cable is still there
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void A_migration_keeps_every_block_and_cable_of_a_song_on_one_line(int from)
    {
        string song = Song(from);
        SongMigrationPlan plan = AmpleMigration.Plan(song, Corpus.Spec);
        Assert.NotNull(plan.Text);
        static string Wires(string shape) => shape.Split(':')[0] + shape[shape.IndexOf('|', StringComparison.Ordinal)..];
        Assert.Equal(Shape(song).Select(Wires), Shape(plan.Text).Select(Wires));
    }

    // the steps themselves do not take a block on one line, and say so instead of writing a line behind its closing brace
    [Fact]
    public void The_steps_of_a_migration_refuse_a_block_on_one_line_out_loud()
    {
        string song = Song(2);
        AmpleDocument doc = Parser.Parse(song, Corpus.Spec);
        InvalidOperationException refused = Assert.Throws<InvalidOperationException>(() => AmpleMigration.WriteSteps(song, doc.Blocks, 2));
        Assert.Contains("on one line", refused.Message, StringComparison.Ordinal);
    }
}
