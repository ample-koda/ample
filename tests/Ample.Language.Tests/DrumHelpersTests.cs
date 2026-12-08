using System.Text.Json;

namespace Ample.Language.Tests;

/// <summary>Drum helpers (plan note-tools NT12): the shared corpus that web/lib/test/drum-helpers.test.mjs reads too, the catalog and the check.</summary>
public sealed class DrumHelpersTests
{
    private static string Root()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Ample.sln"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new InvalidOperationException("no Ample.sln");
    }

    private static JsonDocument ReadCorpus() => JsonDocument.Parse(File.ReadAllText(Path.Combine(Root(), "spec-tests", "drum-helpers", "cases.json")));

    [Fact]
    public void Every_expression_of_the_corpus_makes_the_same_grid()
    {
        using JsonDocument doc = ReadCorpus();
        Dictionary<string, string> voices = doc.RootElement.GetProperty("voices").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!);
        foreach (JsonElement c in doc.RootElement.GetProperty("cases").EnumerateArray())
        {
            string expr = c.GetProperty("expr").GetString()!;
            int steps = c.TryGetProperty("stepsPerBar", out JsonElement s) ? s.GetInt32() : 16;
            double beats = c.TryGetProperty("beatsPerBar", out JsonElement b) ? b.GetDouble() : 4;
            (string? grid, int swing, string? error) = DrumHelpers.Evaluate(expr, steps, beats, voices);
            if (c.TryGetProperty("error", out _))
            {
                Assert.True(grid is null && error is not null, expr);
                continue;
            }

            Assert.True(error is null, expr + ": " + error);
            Assert.Equal(c.GetProperty("grid").GetString(), grid);
            Assert.Equal(c.GetProperty("swing").GetInt32(), swing);
        }
    }

    [Fact]
    public void The_voice_lines_of_a_block_make_the_pattern_the_build_plays()
    {
        using JsonDocument doc = ReadCorpus();
        foreach (JsonElement b in doc.RootElement.GetProperty("blocks").EnumerateArray())
        {
            List<(string, string, int)> lines = [.. b.GetProperty("lines").EnumerateArray().Select(l => (l.GetProperty("voice").GetString()!, l.GetProperty("expression").GetString()!, 0))];
            string pattern = DrumHelpers.Effective(b.GetProperty("written").GetString()!, lines, 16, 4, out List<(string Voice, int Line, string Error)> errors);
            Assert.Equal(b.GetProperty("pattern").GetString(), pattern);
            Assert.Equal(b.GetProperty("errors").EnumerateArray().Select(e => e.GetString()), errors.Select(e => e.Voice));
        }

        Assert.Equal("kick:x...", DrumHelpers.Effective("kick:x...", [], 16, 4, out _));
    }

    [Fact]
    public void The_step_editors_show_what_each_line_makes_with_the_other_lines_as_the_build()
    {
        using JsonDocument doc = ReadCorpus();
        foreach (JsonElement b in doc.RootElement.GetProperty("blocks").EnumerateArray().Where(x => x.TryGetProperty("shown", out _)))
        {
            List<(string, string, int)> lines = [.. b.GetProperty("lines").EnumerateArray().Select(l => (l.GetProperty("voice").GetString()!, l.GetProperty("expression").GetString()!, 0))];
            IReadOnlyList<(string Voice, string? Grid, int Swing, string? Error)> shown = DrumHelpers.EvaluateLines(b.GetProperty("written").GetString()!, lines, 16, 4);
            Assert.Equal(b.GetProperty("shown").EnumerateArray().Select(e => e.ValueKind == JsonValueKind.Null ? null : e.GetString()), shown.Select(s => s.Grid));
        }

        Assert.Empty(DrumHelpers.EvaluateLines("kick:x...", [], 16, 4));
    }

    [Fact]
    public void A_song_that_writes_a_voice_twice_with_a_voice_line_is_checked_without_a_crash()
    {
        // two lanes of one voice (in two spellings) and a line that follows it: AMP2102, never an exception out of the check
        string song = "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\ndrums beat at 1 for 4 {\n  kit builtin\n  pattern Kick:x... kick:..x.\n"
            + "  ghost = kick | shift(1/16)\n  hat = every(1/8)\n}\n\nmaster out {\n  from beat.audio -> audio\n}\n";
        IReadOnlyList<Diagnostic> found = Parser.Parse(song, Corpus.Spec).Diagnostics;
        Diagnostic d = Assert.Single(found, d => d.Code == "AMP2102");
        Assert.Contains("writes the voice \"kick\" 2 times", d.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_helpers_are_the_drum_ops_of_the_catalog()
    {
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root(), "spec", "note-ops.json")));
        string[] ids = [.. doc.RootElement.GetProperty("drumOps").EnumerateArray().Select(o => o.GetProperty("id").GetString()!).Order(StringComparer.Ordinal)];
        Assert.Equal(DrumHelpers.Names.Order(StringComparer.Ordinal), ids);
    }

    [Fact]
    public void A_written_step_reads_back_as_the_same_step()
    {
        foreach (string grid in new[] { "x7<?25%__", "r3>?", "f5", "X__", "o<<", "9?30%", "x?" })
        {
            Assert.Equal(grid, DrumHelpers.Write(DrumGrid.Parse(grid, out _)!));
        }
    }

    private static IReadOnlyList<Diagnostic> Check(string lines) =>
        Parser.Parse(
            "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\ndrums beat at 1 for 4 {\n  kit builtin\n  pattern snare:....x.......x...\n" + lines
            + "}\n\nmaster out {\n  from beat.audio -> audio\n}\n",
            Corpus.Spec).Diagnostics;

    [Fact]
    public void A_voice_line_is_checked_and_not_an_unknown_parameter()
    {
        IReadOnlyList<Diagnostic> ok = Check("  kick = euclid(5, 16)\n  ghosts = snare | shift(1/16) | strength(2)\n");
        Assert.DoesNotContain(ok, d => d.Code is "AMP2003" or "AMP2102");
        IReadOnlyList<Diagnostic> bad = Check("  kick = euclid(9, 4)\n");
        Diagnostic d = Assert.Single(bad, d => d.Code == "AMP2102");
        Assert.Equal(Severity.Error, d.Severity);
        Assert.Contains("hits cannot be more than steps", d.Message, StringComparison.Ordinal);
        Assert.Contains(Check("  kick euclid(5, 16)\n"), d => d.Code == "AMP2003");   // without = it is still an unknown parameter
    }
}
