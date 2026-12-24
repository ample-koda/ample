namespace Ample.Language.Tests;

/// <summary>
/// A parse that reads only the shape of a song (<see cref="ParseOptions.Outline"/>) and one whose migration fix nobody shows (<see cref="ParseOptions.MigrationCheck"/>)
/// leave out the costly steps (counted by <see cref="ParseWork"/>), and give the same blocks, links, uses and settings as a full parse.
/// </summary>
public sealed class OutlineParseTests
{
    private const string Head2 = "composition \"x\" { ample 2  tempo 100  master-seed 1 }\n\n";
    private const string Llama = "midi-clip n at 1 for 1 {\n  bars 1\n  notes 1:0:4:84:127\n}\n\ndelay-llama v at 1 for 1 {\n  gain -6 dB\n  from n.notes -> notes\n}\n";

    private const string Song =
        "composition \"x\" { ample 3  tempo 120  master-seed 1 }\n\n"
        + "midi-clip a at 1 for 1 {\n  notes \"1:0:1:60:100 1:1:1:62:100\"\n}\n\n"
        + "midi-clip b at 2 for auto {\n  notes a.notes |> transpose(+3)\n}\n\n"
        + "midi-clip c at 3 for auto {\n  notes a.notes |> no-such-step(2)\n}\n\n"
        // an effect no step from ample 3 touches (a distortion is touched since its mix curve, RoomCurves): the song gets no migration parse
        + "chorus d at 1 for 1 {\n  mix 40 %\n}\n";

    private static AmpleDocument Parse(string text, ParseOptions? options = null) => Parser.Parse(text, Corpus.Spec, options);

    private static string Shape(AmpleDocument doc) => string.Join(
        "\n",
        doc.Blocks.Select(b => $"{b.Name}|{b.Type}|{string.Join(";", b.Parameters.Select(p => p.Name + "=" + p.Value))}|{string.Join(";", b.Froms.Select(f => f.Block + "." + f.Output))}")
            .Concat(doc.Settings.Select(s => "setting " + s.Key + "=" + s.Value))
            .Append("uses " + doc.Uses.Count)
            .Append("imports " + doc.ComponentImports.Count));

    private static T Counted<T>(Func<T> parse, out ParseWork work)
    {
        ParseWork mine = new();
        ParseWork.Current = mine;
        try
        {
            T result = parse();
            work = mine;
            return result;
        }
        finally
        {
            ParseWork.Current = null;
        }
    }

    [Fact]
    public void An_outline_reads_the_same_shape_and_works_out_no_pipeline()
    {
        AmpleDocument full = Counted(() => Parse(Song), out ParseWork fullWork);
        AmpleDocument outline = Counted(() => Parse(Song, new ParseOptions { Outline = true }), out ParseWork outlineWork);
        Assert.Equal(1, fullWork.NoteFlows);
        Assert.Equal(0, outlineWork.NoteFlows);
        Assert.Equal(Shape(full), Shape(outline));
        // the problem of the pipeline of c is found by working it out: an outline does not see it
        int lineOfC = Song.Split('\n').ToList().FindIndex(l => l.Contains("no-such-step", StringComparison.Ordinal)) + 1;
        Assert.Contains(full.Diagnostics, d => d.Line == lineOfC);
        Assert.DoesNotContain(outline.Diagnostics, d => d.Line == lineOfC);
    }

    [Fact]
    public void An_outline_that_applies_the_notes_still_works_them_out()
    {
        _ = Counted(() => Parse(Song, new ParseOptions { Outline = true, ApplyNoteFlow = true }), out ParseWork work);
        Assert.Equal(1, work.NoteFlows);
    }

    [Fact]
    public void Without_the_migration_check_no_migrated_song_is_parsed_and_the_problems_and_fixes_stay()
    {
        AmpleDocument checkedSong = Counted(() => Parse(Head2 + Llama), out ParseWork checkedWork);
        AmpleDocument quick = Counted(() => Parse(Head2 + Llama, new ParseOptions { MigrationCheck = false }), out ParseWork quickWork);
        Assert.True(checkedWork.MigrationChecks > 0);
        Assert.Equal(0, quickWork.MigrationChecks);
        Assert.Equal(Shape(checkedSong), Shape(quick));
        Fix checkedFix = Assert.Single(checkedSong.Diagnostics, d => d.Code == "AMP1150").Fix!;
        Fix quickFix = Assert.Single(quick.Diagnostics, d => d.Code == "AMP1150").Fix!;
        Assert.False(checkedFix.Unchecked);
        Assert.True(quickFix.Unchecked);
        Assert.Equal(checkedFix with { Unchecked = true }, quickFix);

        // a song without its version keeps the error and its first fix, the migration, marked unchecked
        string unstated = "composition \"x\" { tempo 100  master-seed 1 }\n\n" + Llama;
        Diagnostic error = Assert.Single(Parse(unstated, new ParseOptions { MigrationCheck = false }).Diagnostics, d => d.Code == "AMP1118");
        Diagnostic full = Assert.Single(Parse(unstated).Diagnostics, d => d.Code == "AMP1118");
        Assert.Equal(Severity.Error, error.Severity);
        Assert.True(error.Fix!.Unchecked);
        Assert.Equal(full.Fix! with { Unchecked = true }, error.Fix);
    }

    [Fact]
    public void The_check_of_a_migration_fix_is_made_when_it_is_asked_for()
    {
        (Fix? fix, string? reason) = Counted(() => AmpleMigration.CheckFix(Head2 + Llama, Corpus.Spec), out ParseWork work);
        Assert.Equal(1, work.MigrationChecks);
        Assert.Null(reason);
        Fix full = Assert.Single(Parse(Head2 + Llama).Diagnostics, d => d.Code == "AMP1150").Fix!;
        Assert.Equal(full, fix);
        (Fix? none, string? why) = AmpleMigration.CheckFix($"composition \"x\" {{ {AmpleVersions.Stated}  tempo 100  master-seed 1 }}\n\n" + Llama, Corpus.Spec);
        Assert.Null(none);
        Assert.False(string.IsNullOrEmpty(why));
    }

    [Fact]
    public void An_outline_checks_no_migration()
    {
        _ = Counted(() => Parse(Head2 + Llama, new ParseOptions { Outline = true }), out ParseWork work);
        Assert.Equal(0, work.MigrationChecks);
        Assert.Equal(0, work.NoteFlows);
    }
}
