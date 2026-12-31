namespace Ample.Language.Tests;

/// <summary>A constant of the song goes before a word of the note language with its name, and the song is warned at the <c>let</c> (AMP2121), as a helper named like a step is.</summary>
public sealed class ConstantHidesWordTests
{
    private static AmpleDocument Song(string let, string step, string head = "") => Parser.Parse(
        "composition \"d\" { ample 4  tempo 92  master-seed 4 " + head + "}\n" + let + "\nmidi-clip a at 1 for 1 {\n  notes 1:0:1:61:100 1:0:1:64:90 1:0:1:68:80\n}\n"
        + "midi-clip b at 1 for 1 {\n  notes a.notes |> " + step + "\n}\n",
        Corpus.Spec, new ParseOptions { ApplyNoteFlow = true });

    private static string Notes(AmpleDocument doc) =>
        string.Join(',', doc.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Code)) + "|" + doc.Blocks.Single(b => b.Name == "b").Parameters[0].Value;

    // every row changes what the step gives: the warning is true
    [Theory]
    [InlineData("major", "scale(C, major)", "word major")]
    [InlineData("harmonic-minor", "scale(C, harmonic-minor)", "word harmonic-minor")]
    [InlineData("a", "scale(A, minor)", "word A")]
    [InlineData("up", "strum(20ms, direction=up)", "word up")]
    [InlineData("keep", "scale(C, major, collide=keep)", "word keep")]
    [InlineData("chord", "chance(50%, seed=1, per=chord)", "word chord")]
    [InlineData("open", "voicing(open)", "word open")]
    [InlineData("join", "strum(20ms, up, ties=join)", "word join")]
    [InlineData("notes", "shift(1/16, of=notes)", "word notes")]
    [InlineData("c4", "set(pitch=C4)", "note name")]
    public void A_constant_that_changes_what_a_step_reads_is_warned_at_the_let(string name, string step, string says)
    {
        AmpleDocument doc = Song($"let {name} = 3", step);
        Assert.NotEqual(Notes(Song(string.Empty, step)), Notes(doc));
        Diagnostic warned = Assert.Single(doc.Diagnostics, d => d.Code == "AMP2121");
        Assert.Equal(Severity.Warning, warned.Severity);
        Assert.Equal(2, warned.Line);
        Assert.Contains(says, warned.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("lift")]
    [InlineData("majors")]
    [InlineData("h4")]
    [InlineData("c44")]
    public void A_constant_with_another_name_is_not_warned(string name)
    {
        AmpleDocument doc = Song($"let {name} = 3", "scale(C, major)");
        Assert.DoesNotContain(doc.Diagnostics, d => d.Code == "AMP2121");
        Assert.Equal(Notes(Song(string.Empty, "scale(C, major)")), Notes(doc));
    }

    // a song with strict on that has such a constant and never reads the word built before this warning came
    [Fact]
    public void A_strict_song_still_builds_with_the_warning()
    {
        AmpleDocument doc = Song("let bar = 3", "transpose(bar)", "strict on ");
        Assert.Equal(Severity.Warning, Assert.Single(doc.Diagnostics, d => d.Code == "AMP2121").Severity);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
    }
}
