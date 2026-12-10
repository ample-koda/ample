using System.Text.Json;

namespace Ample.Language.Tests;

/// <summary>
/// The expanded drum pattern (pattern { } of a drums block, ample 2): the shared table that web/lib/test/drum-pattern-block.test.mjs reads too, the parse into
/// the compact text, its diagnostics, the formatter, the edits and a round trip over every drums pattern of the repository.
/// </summary>
public sealed class DrumPatternBlockTests
{
    private const string Head = "composition \"x\" { ample 2  tempo 120  master-seed 1 }\n";

    private static string Root()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Ample.sln"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new InvalidOperationException("no Ample.sln");
    }

    private static JsonDocument ReadCorpus() => JsonDocument.Parse(File.ReadAllText(Path.Combine(Root(), "spec-tests", "drum-pattern-block", "cases.json")));

    private static string[] Strings(JsonElement e) => [.. e.EnumerateArray().Select(x => x.GetString()!)];

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Corpus.Spec);

    private static string? Norm(string? value) => value is null ? null : string.Join(' ', value.Trim().Trim('"').Split(' ', StringSplitOptions.RemoveEmptyEntries));

    private static string Drums(string body, string head = Head) => head + "drums d {\n  kit ample-circuit\n" + body + "}\n";

    private static string PatternOf(AmpleDocument doc) => doc.Blocks.Single(b => b.Type == "drums").Parameters.Single(p => p.Name == "pattern").Value;

    [Fact]
    public void The_lines_of_the_corpus_read_into_the_same_compact_text_and_problems()
    {
        using JsonDocument doc = ReadCorpus();
        foreach (JsonElement c in doc.RootElement.GetProperty("read").EnumerateArray())
        {
            string name = c.GetProperty("name").GetString()!;
            string compact = DrumPatternBlock.Read(Strings(c.GetProperty("lines")), out List<DrumPatternBlock.Problem> problems);
            Assert.True(c.GetProperty("compact").GetString() == compact, name + ": " + compact);
            var expected = c.GetProperty("problems").EnumerateArray()
                .Select(p => (p.GetProperty("line").GetInt32(), p.GetProperty("start").GetInt32(), p.GetProperty("end").GetInt32(), p.GetProperty("code").GetString(),
                    p.GetProperty("fix").ValueKind == JsonValueKind.Null ? null : p.GetProperty("fix").GetString()));
            Assert.Equal(expected, problems.Select(p => (p.Line, p.Start, p.End, (string?)p.Code, p.Fix)));
            Assert.All(problems, p => Assert.False(string.IsNullOrWhiteSpace(p.Message)));
        }
    }

    [Fact]
    public void A_compact_text_expands_to_the_lines_of_the_corpus_and_reads_back_to_itself()
    {
        using JsonDocument doc = ReadCorpus();
        foreach (JsonElement c in doc.RootElement.GetProperty("expand").EnumerateArray())
        {
            string compact = c.GetProperty("compact").GetString()!;
            IReadOnlyList<string>? lines = DrumPatternBlock.Expand(compact, c.GetProperty("stepsPerBar").GetInt32(), c.GetProperty("beatsPerBar").GetDouble());
            if (c.GetProperty("lines").ValueKind == JsonValueKind.Null)
            {
                Assert.Null(lines);
                continue;
            }

            Assert.Equal(Strings(c.GetProperty("lines")), lines);
            Assert.Equal(compact.Trim('"'), DrumPatternBlock.Collapse([.. lines!.Skip(1).SkipLast(1)]));
        }
    }

    [Fact]
    public void The_separators_hints_and_summaries_of_the_corpus()
    {
        using JsonDocument doc = ReadCorpus();
        foreach (JsonElement c in doc.RootElement.GetProperty("separator").EnumerateArray())
        {
            string[] lines = Strings(c.GetProperty("lines"));
            Assert.Equal(c.GetProperty("usesBars").GetBoolean(), DrumPatternBlock.UsesBars(lines));
            IReadOnlyList<string> made = DrumPatternBlock.WithSeparator(lines, c.GetProperty("bars").GetBoolean());
            Assert.Equal(Strings(c.GetProperty("out")), made);
            Assert.Equal(DrumPatternBlock.Read(lines, out _), DrumPatternBlock.Read(made, out _));   // the separators have no meaning
        }

        foreach (JsonElement c in doc.RootElement.GetProperty("hint").EnumerateArray())
        {
            string? hint = DrumPatternBlock.Hint(c.GetProperty("lane").GetString()!, c.GetProperty("stepsPerBar").GetInt32(), c.GetProperty("beatsPerBar").GetDouble());
            Assert.Equal(c.GetProperty("hint").GetString(), hint);
        }

        foreach (JsonElement c in doc.RootElement.GetProperty("summary").EnumerateArray())
        {
            Assert.Equal(c.GetProperty("summary").GetString(), DrumPatternBlock.Summary(c.GetProperty("compact").GetString()!, c.GetProperty("stepsPerBar").GetInt32()));
        }
    }

    [Fact]
    public void An_expanded_pattern_parses_to_the_compact_text_of_the_one_line_form()
    {
        const string body = """
              pattern {
                #      1    2    3    4
                kick   x... .... x... ....  level -2 dB
                snare  ....|x...|....|x...
                hat    x.x.  x.x.  x.x.  x.x.  level -8dB  pan -10   # closed hat
                clap   .... x... | .... x... ; rim ..x. .... ..x. ....  pan 20
              }
              hat2 = every(1/8) | accent(every 4)

            """;
        AmpleDocument expanded = Parse(Drums(body));
        const string compact = "kick:x.......x.......@l-2 snare:....x.......x... hat:x.x.x.x.x.x.x.x.@l-8,p-10 clap:....x.......x... rim:..x.......x.....@p20";
        AmpleDocument written = Parse(Drums($"  pattern {compact}\n  hat2 = every(1/8) | accent(every 4)\n"));
        Assert.Equal(compact, PatternOf(expanded));
        Assert.Equal(PatternOf(written), PatternOf(expanded));
        Assert.DoesNotContain(expanded.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Equal(written.Diagnostics.Select(d => d.Code).Order(), expanded.Diagnostics.Select(d => d.Code).Order());
        BlockNode drums = expanded.Blocks.Single(b => b.Type == "drums");
        Assert.Equal(DrumHelpers.PatternOf(written.Blocks.Single(b => b.Type == "drums"), compact, 16, 4), DrumHelpers.PatternOf(drums, PatternOf(expanded), 16, 4));
        Assert.Single(DrumHelpers.LinesOf(drums));   // the helper line after the pattern is still a voice line
        Parameter pattern = drums.Parameters.Single(p => p.Name == "pattern");
        Assert.Equal((3, 9), (pattern.Line, pattern.EndLine));
    }

    [Fact]
    public void Two_bars_in_a_row_are_an_error_with_a_fix_that_writes_one()
    {
        string text = Drums("  pattern {\n    snare ....||x...|....|x...\n  }\n");
        AmpleDocument doc = Parse(text);
        Diagnostic d = Assert.Single(doc.Diagnostics, x => x.Code == "AMP1145");
        Assert.Equal((Severity.Error, 5, 15, 17), (d.Severity, d.Line, d.Col, d.EndCol));
        Assert.NotNull(d.Fix);
        string fixedText = Edits.Apply(text, [new TextEdit(d.Fix!.Line, d.Fix.Col, d.Fix.Line, d.Fix.EndCol, d.Fix.Text)]);
        Assert.Contains("    snare ....|x...|....|x...\n", fixedText, StringComparison.Ordinal);
        Assert.DoesNotContain(Parse(fixedText).Diagnostics, x => x.Code is "AMP1145" or "AMP1146");
        Assert.Equal("snare:....x.......x...", PatternOf(doc));   // read as one |, so nothing else breaks
    }

    [Theory]
    [InlineData("    kick x... levl -2\n", "AMP1146")]
    [InlineData("    kick x... level\n", "AMP1146")]
    [InlineData("    kick level -2 dB\n", "AMP1146")]
    [InlineData("    kick x... level -2 dB level -3 dB\n", "AMP1146")]
    [InlineData("    snare |.... x...\n", "AMP1146")]
    public void A_line_that_cannot_be_read_is_an_error_on_its_word(string line, string code)
    {
        AmpleDocument doc = Parse(Drums("  pattern {\n" + line + "  }\n"));
        Diagnostic d = Assert.Single(doc.Diagnostics, x => x.Code == code);
        Assert.Equal(5, d.Line);
    }

    [Fact]
    public void A_pattern_that_is_not_closed_leaves_the_block_its_brace()
    {
        AmpleDocument doc = Parse(Head + "drums d {\n  kit ample-circuit\n  pattern {\n    kick x...\n}\nreverb r {\n  mix 30 %\n}\n");
        Assert.Contains(doc.Diagnostics, d => d.Code == "AMP1146" && d.Line == 4);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Code == "AMP1101");
        Assert.Equal("kick:x...", PatternOf(doc));
        Assert.Contains(doc.Blocks, b => b.Type == "reverb");
    }

    [Fact]
    public void An_empty_pattern_is_an_error_and_never_the_default_beat()
    {
        AmpleDocument doc = Parse(Drums("  pattern {\n    # nothing yet\n  }\n"));
        Assert.Contains(doc.Diagnostics, d => d.Code == "AMP1146" && d.Line == 4);
    }

    [Fact]
    public void The_expanded_pattern_needs_ample_2()
    {
        AmpleDocument doc = Parse(Drums("  pattern {\n    kick x... x...\n  }\n", "composition \"x\" { ample 1  tempo 120  master-seed 1 }\n"));
        Diagnostic d = Assert.Single(doc.Diagnostics, x => x.Code == "AMP1148");
        Assert.Equal((Severity.Error, 4), (d.Severity, d.Line));
        Assert.DoesNotContain(Parse(Drums("  pattern {\n    kick x... x...\n  }\n")).Diagnostics, x => x.Code == "AMP1148");
    }

    [Fact]
    public void A_grid_that_does_not_fill_whole_bars_is_reported_on_its_own_line()
    {
        AmpleDocument doc = Parse(Drums("  pattern {\n    kick x... x...\n    snare ..x\n  }\n"));
        Diagnostic d = Assert.Single(doc.Diagnostics, x => x.Code == "AMP2095");
        Assert.Equal(6, d.Line);
        Assert.Equal(5, d.Col);   // the voice
        AmpleDocument compact = Parse(Drums("  pattern kick:x...x... snare:..x\n"));
        Assert.Contains(compact.Diagnostics, x => x.Code == "AMP2095");
    }

    [Fact]
    public void The_formatter_keeps_the_layout_of_the_pattern_and_is_idempotent()
    {
        string text = Drums("pattern {\n#      1    2\n  kick   x... ....  level -2 dB\n        snare  ....|x...   # back beat\n  }\n");
        string once = Formatter.Format(text, Corpus.Spec);
        Assert.Contains("  pattern {\n    #      1    2\n    kick   x... ....  level -2 dB\n    snare  ....|x...   # back beat\n  }\n}\n", once, StringComparison.Ordinal);
        Assert.Equal(once, Formatter.Format(once, Corpus.Spec));
        Assert.Equal(PatternOf(Parse(text)), PatternOf(Parse(once)));
    }

    [Fact]
    public void Setting_the_pattern_keeps_it_expanded_and_removing_it_removes_the_body()
    {
        string text = Drums("  pattern {\n    kick x... ....\n  }\n  swing 10%\n");
        AmpleDocument doc = Parse(text);
        string set = Edits.Apply(text, Edits.SetParameter(doc, "d", "pattern", "kick:x...x... snare:....x...").Edits);
        Assert.Contains("  pattern {\n    #      1    2\n    kick   x... x...\n    snare  .... x...\n  }\n  swing 10%\n", set, StringComparison.Ordinal);
        Assert.Equal("kick:x...x... snare:....x...", PatternOf(Parse(set)));
        string named = Edits.Apply(text, Edits.SetParameter(doc, "d", "pattern", "beat-A").Edits);
        Assert.Contains("  pattern beat-A\n  swing 10%\n", named, StringComparison.Ordinal);
        string removed = Edits.Apply(text, Edits.RemoveParameter(doc, "d", "pattern").Edits);
        Assert.Equal(Drums("  swing 10%\n"), removed);
    }

    [Fact]
    public void Every_drums_pattern_of_the_repository_expands_and_collapses_to_itself_and_parses_the_same()
    {
        string root = Root();
        string[] folders = ["docs", "music", "spec-tests", "web/remix/demos", "web/tests/fixtures", "examples", "tools"];
        int expanded = 0, songs = 0;
        List<string> differ = [];
        foreach (string file in folders.Select(f => Path.Combine(root, f)).Where(Directory.Exists).SelectMany(f => Directory.EnumerateFiles(f, "*.amplet", SearchOption.AllDirectories)))
        {
            string text = File.ReadAllText(file).Replace("\r\n", "\n", StringComparison.Ordinal);
            AmpleDocument doc = Parse(text);
            double beats = doc.Project?.BeatsPerBar ?? 4.0;
            string[] lines = text.Split('\n');
            List<(int Line, string[] Body)> swaps = [];
            foreach (BlockNode b in doc.Blocks.Where(b => b.Type == "drums"))
            {
                if (b.Parameters.FirstOrDefault(p => p.Name == "pattern") is not { } p || p.EndLine != p.Line) continue;
                string raw = lines[p.Line];
                string indent = raw[..(raw.Length - raw.TrimStart().Length)];
                if (DrumPatternBlock.Expand(p.Value, DrumPatternBlock.StepsPerBar(b, beats), beats, indent) is not { } body) continue;
                expanded++;
                string? back = DrumPatternBlock.Collapse([.. body.Skip(1).SkipLast(1)]);
                string written = string.Join(' ', p.Value.Trim().Trim('"').Split(' ', StringSplitOptions.RemoveEmptyEntries));
                if (back != written) differ.Add($"{file}:{p.Line + 1}: {p.Value} -> {back}");
                if (!raw.TrimStart().StartsWith("pattern ", StringComparison.Ordinal) || raw.Contains(';', StringComparison.Ordinal)) continue;
                swaps.Add((p.Line, [.. body]));
            }

            if (swaps.Count == 0) continue;
            List<string> swapped = [.. lines];
            foreach ((int line, string[] body) in swaps.OrderByDescending(s => s.Line))
            {
                swapped.RemoveAt(line);
                swapped.InsertRange(line, body);
            }

            AmpleDocument after = Parse(string.Join('\n', swapped));
            songs++;
            Assert.Equal(doc.Blocks.Where(b => b.Type == "drums").Select(b => Norm(b.Parameters.FirstOrDefault(p => p.Name == "pattern")?.Value)),
                after.Blocks.Where(b => b.Type == "drums").Select(b => Norm(b.Parameters.FirstOrDefault(p => p.Name == "pattern")?.Value)));
            // an ample 1 song is told that pattern { } needs ample 2 (AMP1148; with that error the offer to migrate, AMP1133, waits), and nothing else changes
            string[] gate = [DrumPatternBlock.NeedsAmple2, "AMP1133"];
            Assert.Equal(doc.Diagnostics.Select(d => d.Code).Where(c => !gate.Contains(c)).Order(), after.Diagnostics.Select(d => d.Code).Where(c => !gate.Contains(c)).Order());
            Assert.Equal((doc.Project?.Ample ?? 1) < 2 ? swaps.Count : 0, after.Diagnostics.Count(d => d.Code == DrumPatternBlock.NeedsAmple2));
        }

        Assert.Empty(differ);
        bool full = File.Exists(Path.Combine(root, "docs", "examples", "24-tutorial-song", "song.amplet"));   // the example songs are not in every copy of the sources
        Assert.True(expanded > (full ? 250 : 150), $"only {expanded} patterns expanded");
        Assert.True(songs > 20, $"only {songs} songs swapped");
    }

    [Theory]
    [InlineData("pattern {  # the opener")]
    [InlineData("pattern {")]
    public void Collapse_refuses_a_block_with_a_comment_and_keeps_the_text(string opener)
    {
        string[] withBodyComment = [opener, "  # on its own line", "  kick x... ....", "  snare .... x...", "}"];
        string[] withTrailing = [opener, "  kick x... ....  # four on the floor", "  snare .... x...", "}"];
        string[] withCloser = [opener, "  kick x... ....", "  snare .... x...", "}  # end"];
        string[] plain = ["pattern {", "  kick x... ....", "  snare .... x...", "}"];
        Assert.Null(DrumPatternBlock.CollapseBlock(withBodyComment));
        Assert.Null(DrumPatternBlock.CollapseBlock(withTrailing));
        Assert.Null(DrumPatternBlock.CollapseBlock(withCloser));
        Assert.NotNull(DrumPatternBlock.CollapseBlock(plain));
        Assert.Null(DrumPatternBlock.Collapse(["  # c", "  kick x... ...."]));
    }

    [Fact]
    public void Collapse_still_drops_the_beat_ruler_that_expand_writes()
    {
        Assert.NotNull(DrumPatternBlock.CollapseBlock(["pattern {", "  #      1    2", "  kick x... ....", "}"]));
    }

    [Theory]
    [InlineData("  pattern {  # opener\n    kick x... ....\n  }\n")]
    [InlineData("  pattern {\n    # a note to myself\n    kick x... ....\n  }\n")]
    [InlineData("  pattern {\n    kick x... ....  # trailing\n  }\n")]
    public void A_pattern_with_comments_is_not_collapsed_or_replaced_and_keeps_its_text(string pattern)
    {
        string text = Drums(pattern + "  swing 10%\n");
        AmpleDocument doc = Parse(text);
        EditResult set = Edits.SetParameter(doc, "d", "pattern", "kick:x...x...");
        Assert.False(set.Ok);
        Assert.Empty(set.Edits);
        EditResult form = BlockForms.To(doc, "d", "pattern", BlockForms.Compact);
        Assert.False(form.Ok);
        Assert.Empty(form.Edits);
    }

    [Theory]
    [InlineData("128", 64)]   // the renderer cuts steps at 64 (SampledInstruments.DrumSteps)
    [InlineData("65", 64)]
    [InlineData("64", 64)]
    [InlineData("32", 32)]
    [InlineData("0", 16)]     // no steps: four per beat
    public void The_steps_of_a_bar_are_at_most_64_like_the_build(string steps, int expected)
    {
        AmpleDocument doc = Parse(Drums("  steps " + steps + "\n"));
        Assert.Equal(expected, DrumPatternBlock.StepsPerBar(doc.Blocks.Single(b => b.Type == "drums"), 4));
    }
}
