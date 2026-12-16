namespace Ample.Language.Tests;

/// <summary>
/// Text after a number (owner, 2026-12-08): <c>pan 20 30</c>, <c>pan 20abc!</c>, <c>pan 12.5.3</c>, <c>threshold -20 dB extra</c>,
/// <c>cutoff 1 kHz 3</c>. The build reads the number at the start and drops the rest. Ample 2 refuses it (AMP2114), ample 1 warns (AMP2115), the
/// migration writes the number that was played. The options of sections follow the same rules and the unit rule (AMP2113, AMP2099).
/// </summary>
public sealed class TextAfterNumberTests
{
    private static string Song(int version, string body) => $"composition \"t\" {{ ample {version}  tempo 120  master-seed 1 }}\n\n{body}";

    private const string Blocks =
        "pan a {\n  pan 20 30\n}\n\n" +
        "pan b {\n  pan 20abc!\n}\n\n" +
        "pan c {\n  pan 12.5.3\n}\n\n" +
        "compressor k {\n  threshold -20 dB extra\n}\n\n" +
        "filter f {\n  cutoff 1 kHz 3\n}\n";

    private const string Voice = "drum-voice d at 1 for 1 {\n  pattern \"kick:x...\"\n  voice kick { preset 808-kick  decay 300 Hz  tone 40 % more }\n}\n";

    private static IReadOnlyList<Diagnostic> Check(string text)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        return Parser.Parse(text, Corpus.Spec).Diagnostics;
    }

    private static string Apply(string text, Fix fix)
    {
        string[] lines = text.Split('\n');
        string line = lines[fix.Line - 1];
        lines[fix.Line - 1] = line[..(fix.Col - 1)] + fix.Text + line[(fix.EndCol - 1)..];
        return string.Join('\n', lines);
    }

    [Fact]
    public void An_ample_2_song_refuses_text_after_a_number()
    {
        List<Diagnostic> found = [.. Check(Song(2, Blocks)).Where(d => d.Code == "AMP2114")];
        Assert.Equal(5, found.Count);
        Assert.All(found, d => Assert.Equal(Severity.Error, d.Severity));
        Assert.Contains(found, d => d.Message == "pan 20 30: \"30\" after the number is not read: write pan 20.");
        Assert.Contains(found, d => d.Message == "pan 20abc!: \"abc!\" after the number is not read: write pan 20.");
        Assert.Contains(found, d => d.Message == "pan 12.5.3: \".3\" after the number is not read: write pan 12.5.");
        Assert.Contains(found, d => d.Message == "threshold -20 dB extra: \"extra\" after the number is not read: write threshold -20 dB.");
        Assert.Contains(found, d => d.Message == "cutoff 1 kHz 3: \"3\" after the number is not read: write cutoff 1 kHz.");
    }

    [Fact]
    public void An_ample_1_song_keeps_building_with_a_warning()
    {
        IReadOnlyList<Diagnostic> all = Check(Song(1, Blocks));
        Assert.DoesNotContain(all, d => d.Code == "AMP2114");
        List<Diagnostic> found = [.. all.Where(d => d.Code == "AMP2115")];
        Assert.Equal(5, found.Count);
        Assert.All(found, d => Assert.Equal(Severity.Warning, d.Severity));
        Assert.Contains(found, d => d.Message == "pan 20 30: \"30\" after the number is not read.");
    }

    [Theory]
    [InlineData("delay d {\n  time 3/16\n}\n")]
    [InlineData("pan p {\n  pan auto(1:0, 2:20)\n}\n")]
    [InlineData("pan p {\n  pan -12.5\n}\n")]
    [InlineData("filter f {\n  cutoff 1 kHz\n}\n")]
    [InlineData("midi-clip m at 1 for 4 {\n  chords Am F\n  bars 4 bars\n}\n")]
    public void A_whole_value_is_no_problem(string body)
    {
        Assert.DoesNotContain(Check(Song(2, body)), d => d.Code is "AMP2114" or "AMP2115");
    }

    [Fact]
    public void A_second_setting_on_the_line_is_left_to_AMP2110()
    {
        IReadOnlyList<Diagnostic> all = Check(Song(2, "delay d {\n  time 250 mix 40\n}\n"));
        Assert.Contains(all, d => d.Code == "AMP2110");
        Assert.DoesNotContain(all, d => d.Code is "AMP2114" or "AMP2113");
        Assert.Null(UnitValues.Trailing("600 Hz + 3000 * traffic.level", "number"));
    }

    [Fact]
    public void The_fix_writes_the_number_the_build_plays()
    {
        string text = Song(2, "pan p {\n  pan 20 30\n}\n");
        Diagnostic d = Assert.Single(Check(text), x => x.Code == "AMP2114");
        string fixedText = Apply(text, d.Fix!);
        Assert.Contains("  pan 20\n", fixedText, StringComparison.Ordinal);
        Assert.DoesNotContain(Check(fixedText), x => x.Severity == Severity.Error);
    }

    [Fact]
    public void An_option_of_a_section_follows_the_unit_and_text_rules()
    {
        List<Diagnostic> two = [.. Check(Song(2, Voice)).Where(d => d.Code is "AMP2113" or "AMP2114")];
        Assert.Contains(two, d => d.Code == "AMP2113" && d.Message == "decay takes ms, not Hz: write decay 300 ms.");
        Assert.Contains(two, d => d.Code == "AMP2114" && d.Message == "tone 40 % more: \"more\" after the number is not read: write tone 40 %.");
        IReadOnlyList<Diagnostic> one = Check(Song(1, Voice));
        Assert.DoesNotContain(one, d => d.Code is "AMP2113" or "AMP2114");
        Assert.Contains(one, d => d.Code == "AMP2099");
        Assert.Contains(one, d => d.Code == "AMP2115");
    }

    [Fact]
    public void The_migration_writes_the_played_numbers()
    {
        string migrated;
        using (SyntaxGate.Use(SyntaxGate.Implemented)) migrated = AmpleMigration.Plan(Song(1, Blocks), Corpus.Spec, to: 2).Text;
        string want = Song(2,
            "pan a {\n  pan 20\n}\n\n" +
            "pan b {\n  pan 20\n}\n\n" +
            "pan c {\n  pan 12.5\n}\n\n" +
            "compressor k {\n  threshold -20\n}\n\n" +
            "filter f {\n  cutoff 20\n}\n");
        Assert.Equal(want, migrated);
        Assert.DoesNotContain(Check(migrated), d => d.Code is "AMP2113" or "AMP2114" or "AMP2099" or "AMP2115");
    }

    // an option of a section is not rewritten (the readers of sections differ: drum-voice refuses decay 300 Hz at build): the migration stops and names it
    [Fact]
    public void The_migration_stops_at_an_option_of_a_section()
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        InvalidOperationException e = Assert.Throws<InvalidOperationException>(() => AmpleMigration.Plan(Song(1, Voice), Corpus.Spec));
        Assert.Contains("AMP2113", e.Message, StringComparison.Ordinal);
    }

    // the fixes of AMP2021, AMP2113 and AMP2114 start after the name as a whole word (the AMP2021 pattern had lost its backslashes: [w-])
    [Theory]
    [InlineData("  xdepth60 depth 60", "depth", 16)]
    [InlineData("  depth 60", "depth", 7)]
    [InlineData("  pre-depth 5  depth 60", "depth", 20)]
    [InlineData("  ratio 4", "depth", 0)]
    public void A_fix_starts_after_the_name_as_a_whole_word(string line, string name, int end)
    {
        Assert.Equal(end, Parser.NameEnd(line, name));
    }

    [Fact]
    public void The_range_fix_still_writes_the_limit()
    {
        string text = Song(2, "chorus c {\n  depth 60\n}\n");
        Diagnostic d = Assert.Single(Check(text), x => x.Code == "AMP2021");
        Assert.Contains("  depth 30\n", Apply(text, d.Fix!), StringComparison.Ordinal);
    }
}
