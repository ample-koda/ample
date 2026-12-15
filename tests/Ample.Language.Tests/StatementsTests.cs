using System.Text.Json;

namespace Ample.Language.Tests;

/// <summary>
/// Statements: a <c>;</c> ends a statement everywhere a line holds settings, and from ample 2 on a <c>}</c> does too (#1815: text after a section's <c>}</c> was dropped).
/// The shared corpus spec-tests/statements/cases.json is read by web/lib/test/statements.test.mjs as well.
/// </summary>
public sealed class StatementsTests
{
    private const string Song1 = "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n";
    private const string Song2 = "composition \"x\" { ample 2  tempo 100  master-seed 1 }\n";

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Corpus.Spec);

    private static string Values(BlockNode b) => string.Join(" | ", b.Parameters.Select(p => p.Name + "=" + p.Value));

    private static string Errors(AmpleDocument doc) => string.Join("; ", doc.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Code + " " + d.Message));

    [Fact]
    public void Every_line_of_the_shared_corpus_splits_into_the_same_statements()
    {
        using JsonDocument corpus = JsonDocument.Parse(File.ReadAllText(Path.Combine(Corpus.Root, "spec-tests", "statements", "cases.json")));
        int count = 0;
        foreach (JsonElement c in corpus.RootElement.GetProperty("cases").EnumerateArray())
        {
            string id = c.GetProperty("id").GetString()!;
            HashSet<string>? prose = c.TryGetProperty("prose", out JsonElement p) ? [.. p.EnumerateArray().Select(x => x.GetString()!)] : null;
            IReadOnlyList<Statement> got = Statements.Split(c.GetProperty("line").GetString()!, c.GetProperty("version").GetInt32(), prose is null ? null : prose.Contains);
            string[] expected = [.. c.GetProperty("statements").EnumerateArray().Select(s => s[0].GetString() + "@" + s[1].GetInt32())];
            Assert.True(expected.SequenceEqual(got.Select(s => s.Text + "@" + s.Column)), id + ": " + string.Join(", ", got));
            count++;
        }

        Assert.True(count > 20);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Settings_on_one_line_with_a_semicolon_read_as_settings_on_their_own_lines(int version)
    {
        string head = version == 1 ? Song1 : Song2;
        AmpleDocument lines = Parse(head + "reverb r {\n  mix 30 %\n  size 0.5\n}\n");
        AmpleDocument one = Parse(head + "reverb r {\n  mix 30 %; size 0.5;\n}\n");
        Assert.Equal(Values(lines.Blocks[0]), Values(one.Blocks[0]));
        Assert.Equal("mix=30 % | size=0.5", Values(one.Blocks[0]));
        Assert.Equal(string.Empty, Errors(one));
        Assert.Equal(lines.Diagnostics.Select(d => d.Code), one.Diagnostics.Select(d => d.Code));
    }

    [Fact]
    public void A_setting_and_the_closing_brace_on_one_line()
    {
        AmpleDocument doc = Parse(Song1 + "reverb r {\n  mix 30 %; size 0.5; }\nreverb s {\n  mix 10 %\n}\n");
        Assert.Equal(string.Empty, Errors(doc));
        Assert.Equal(2, doc.Blocks.Count);
        Assert.Equal(2, doc.Blocks[0].CloseLine);
    }

    [Fact]
    public void A_diagnostic_points_into_the_statement_it_is_about()
    {
        AmpleDocument doc = Parse(Song1 + "reverb r {\n  mix 30 %; mix 40 %\n}\n");
        Diagnostic twice = Assert.Single(doc.Diagnostics, d => d.Code == "AMP1109");
        Assert.Equal(3, twice.Line);
        Assert.Equal(13, twice.Col);   // the second mix
        Assert.Equal("40 %", doc.Blocks[0].Parameters.Single(p => p.Name == "mix").Value);
        Assert.Equal(16, doc.Blocks[0].Parameters.Single(p => p.Name == "mix").ValueColumn);
    }

    [Fact]
    public void A_note_mark_keeps_its_semicolon()
    {
        AmpleDocument doc = Parse(Song1 + "midi-clip c {\n  notes 1:0:4:53:68;tie=1 2:0:4:53:68;tie=1; bars 2\n}\n");
        Assert.Equal("notes=1:0:4:53:68;tie=1 2:0:4:53:68;tie=1 | bars=2", Values(doc.Blocks[0]));
    }

    [Fact]
    public void Free_text_keeps_its_semicolon_in_ample_1_and_is_split_in_ample_2()
    {
        const string body = "mood-scene m {\n  direction Warm; felt piano\n}\n";
        Assert.Equal("direction=Warm; felt piano", Values(Parse(Song1 + body).Blocks[0]));
        AmpleDocument two = Parse(Song2 + body);
        Assert.Equal("direction=Warm", Values(two.Blocks[0]).Split(" | ")[0]);
        Assert.Contains(two.Diagnostics, d => d.Line == 3 && d.Severity == Severity.Error);   // felt piano is not a setting
    }

    [Fact]
    public void Ample_1_does_not_read_text_after_a_section_brace_and_says_so()
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Shipped | SyntaxFeatures.Sections);
        const string body = "synth s {\n  osc 1 { wave saw }  osc 2 { wave sine }\n  filter 1 {\n    cutoff 800 Hz\n  }  gain -3 dB\n}\n";
        AmpleDocument doc = Parse(Song1 + body);
        BlockNode b = doc.Blocks[0];
        Assert.Equal(["osc1", "filter1"], b.Sections.Select(s => s.Path));
        Assert.DoesNotContain(b.Parameters, p => p.Name == "gain");
        Diagnostic[] dropped = [.. doc.Diagnostics.Where(d => d.Code == "AMP1140")];
        Assert.Equal(2, dropped.Length);
        Assert.All(dropped, d => Assert.Equal(Severity.Warning, d.Severity));
        Assert.Equal(3, dropped[0].Line);
        Assert.Contains("osc 2 { wave sine }", dropped[0].Message, StringComparison.Ordinal);
        Assert.Equal(6, dropped[1].Line);
        Assert.Equal("\n  gain -3 dB", dropped[1].Fix!.Text);
    }

    [Fact]
    public void Ample_2_reads_text_after_a_brace_as_the_next_statement()
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Shipped | SyntaxFeatures.Sections);
        const string body = "synth s {\n  osc 1 { wave saw }  osc 2 { wave sine }\n  filter 1 {\n    cutoff 800 Hz\n  }  gain -3 dB\n}  reverb r {\n  mix 30 %\n}\n";
        AmpleDocument doc = Parse(Song2 + body);
        Assert.Equal(string.Empty, Errors(doc));
        Assert.Equal(["osc1", "osc2", "filter1"], doc.Blocks[0].Sections.Select(s => s.Path));
        Assert.Contains(doc.Blocks[0].Parameters, p => p.Name == "gain" && p.Value == "-3 dB");
        Assert.Equal(["s", "r"], doc.Blocks.Select(b => b.Name));
        Assert.DoesNotContain(doc.Diagnostics, d => d.Code == "AMP1140");
    }

    [Fact]
    public void A_semicolon_ends_an_option_of_a_section()
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Shipped | SyntaxFeatures.Sections);
        AmpleDocument doc = Parse(Song1 + "synth s {\n  osc 1 { wave saw; level -6 dB; }\n}\n");
        Assert.Equal(string.Empty, Errors(doc));
        Assert.Equal("wave=saw | level=-6 dB", string.Join(" | ", doc.Blocks[0].Sections[0].Parameters.Select(p => p.Name + "=" + p.Value)));
    }

    [Fact]
    public void Removing_a_setting_that_shares_its_line_keeps_the_other()
    {
        AmpleDocument doc = Parse(Song1 + "reverb r {\n  mix 30 %; size 0.5\n}\n");
        EditResult first = Edits.RemoveParameter(doc, "r", "mix");
        Assert.Equal("size 0.5", Apply(doc, first).Split('\n')[2].Trim());
        EditResult second = Edits.RemoveParameter(doc, "r", "size");
        Assert.Equal("mix 30 %", Apply(doc, second).Split('\n')[2].Trim());
        EditResult set = Edits.SetParameter(doc, "r", "size", "0.7");
        Assert.Equal("mix 30 %; size 0.7", Apply(doc, set).Split('\n')[2].Trim());
    }

    [Fact]
    public void Ample_2_takes_the_quotes_off_a_value_and_ample_1_keeps_them()
    {
        const string body = "speech s {\n  text \"Hello; \\\"world\\\"\"\n}\n";
        Parameter one = Parse(Song1 + body).Blocks[0].Parameters.Single(p => p.Name == "text");
        Assert.Equal("\"Hello; \\\"world\\\"\"", one.Value);
        Assert.Null(one.Written);
        Parameter two = Parse(Song2 + body).Blocks[0].Parameters.Single(p => p.Name == "text");
        Assert.Equal("Hello; \"world\"", two.Value);
        Assert.Equal(one.Value, two.Written);
    }

    [Fact]
    public void Migrating_keeps_what_ample_1_read()
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Shipped | SyntaxFeatures.Sections);
        string song = Song1
            + "mood-scene m {\n  direction Warm; felt piano\n}\n"
            + "mood-scene q {\n  direction \"as \\\"written\\\"\"\n}\n"
            + "synth s {\n  osc 1 { wave saw }  osc 2 { wave sine }\n  filter 1 {\n    cutoff 800 Hz\n  }  gain -3 dB\n}\n";
        AmpleDocument before = Parse(song);
        SongMigrationPlan plan = AmpleMigration.Plan(song, Corpus.Spec);
        string[] lines = plan.Text.Split('\n');
        Assert.Equal("  direction \"Warm; felt piano\"", lines[2]);
        Assert.Equal("  direction \"\\\"as \\\\\\\"written\\\\\\\"\\\"\"", lines[5]);
        Assert.Equal("  math " + MathReading.Legacy, lines[8]);   // #2515: the synth keeps the maths of ample 1 and 2
        Assert.Equal("  osc 1 { wave saw }  # osc 2 { wave sine }", lines[9]);
        Assert.Equal("  }  # gain -3 dB", lines[12]);
        AmpleDocument after = Parse(plan.Text);
        Assert.Equal(AmpleVersions.Current, AmpleVersions.Of(after));
        Assert.Equal(before.Blocks.Select(Values), after.Blocks.Select(b => Values(AmpleVersions.WithParameters(b, [.. b.Parameters.Where(p => p.Name != "math")]))));
        Assert.Equal(before.Blocks[2].Sections.Select(x => x.Path), after.Blocks[2].Sections.Select(x => x.Path));
        Assert.Equal(string.Empty, Errors(after));
        Diagnostic offer = Assert.Single(before.Diagnostics, d => d.Code == "AMP1133");
        Assert.Equal(plan.Text, offer.Fix!.Text);
    }

    private static string Apply(AmpleDocument doc, EditResult result)
    {
        TextEdit e = Assert.Single(result.Edits);
        List<string> lines = [.. doc.Lines];
        Assert.Equal(e.StartLine, e.EndLine);
        string line = lines[e.StartLine - 1];
        lines[e.StartLine - 1] = line[..(e.StartCol - 1)] + e.NewText + line[(e.EndCol - 1)..];
        return string.Join('\n', lines);
    }
}
