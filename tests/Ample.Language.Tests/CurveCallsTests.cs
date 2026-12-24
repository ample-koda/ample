using System.Text.Json;

namespace Ample.Language.Tests;

/// <summary>
/// A curve call with whitespace before its bracket (gain auto (1:-3, 5:-6)) is read as the call from ample 4 and keeps its text before: the shared table
/// spec-tests/curve-calls/cases.json, which web/lib/test/curve-calls.test.mjs reads too, and the checks of the parser.
/// </summary>
public sealed class CurveCallsTests
{
    private static AmpleDocument Parse(string text) => Parser.Parse(text, Corpus.Spec);

    private static JsonDocument Table()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string file = Path.Combine(dir.FullName, "spec-tests", "curve-calls", "cases.json");
            if (File.Exists(file)) return JsonDocument.Parse(File.ReadAllText(file));
        }

        throw new DirectoryNotFoundException("spec-tests/curve-calls/cases.json not found");
    }

    [Fact]
    public void The_values_of_the_table_are_written_as_the_table_says()
    {
        using JsonDocument doc = Table();
        foreach (JsonElement c in doc.RootElement.GetProperty("canonical").EnumerateArray())
        {
            string value = c.GetProperty("value").GetString()!, canonical = c.GetProperty("canonical").GetString()!;
            Assert.Equal(canonical, CurveCalls.Canonical(value));
            Assert.Equal(value != canonical, CurveCalls.IsSpaced(value));
        }
    }

    [Fact]
    public void A_volume_block_of_each_version_is_read_as_the_table_says()
    {
        using JsonDocument doc = Table();
        foreach (JsonElement c in doc.RootElement.GetProperty("blocks").EnumerateArray())
        {
            // the block text: the values are written on one line each (a tab or a quote stays as the table has it)
            IEnumerable<string> lines = c.GetProperty("params").EnumerateObject().Select(p => "  " + p.Name + " " + p.Value.GetString());
            string type = c.TryGetProperty("type", out JsonElement t) ? t.GetString()! : "volume";
            string song = $"composition \"c\" {{ ample {c.GetProperty("version").GetInt32()}  tempo 120  master-seed 7 }}\n{type} v {{\n{string.Join('\n', lines)}\n}}\n";
            BlockNode played = AmpleVersions.ForBuild(Parse(song)).Blocks.Single(b => b.Name == "v");
            Dictionary<string, string> expected = c.GetProperty("played").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!);
            Assert.Equal(expected, played.Parameters.ToDictionary(p => p.Name, p => p.Value.Trim()));
        }
    }

    [Fact]
    public void The_section_options_of_the_table_are_read_as_the_table_says()
    {
        using JsonDocument doc = Table();
        foreach (JsonElement c in doc.RootElement.GetProperty("sections").EnumerateArray())
        {
            string body = string.Join('\n', c.GetProperty("lines").EnumerateArray().Select(l => l.GetString()));
            string song = $"composition \"c\" {{ ample {c.GetProperty("version").GetInt32()}  tempo 120  master-seed 7 }}\n{body}\n";
            BlockNode block = AmpleVersions.ForBuild(Parse(song)).Blocks.Single();
            static IEnumerable<KeyValuePair<string, string>> Options(SectionNode s) =>
                s.Parameters.Select(p => KeyValuePair.Create(s.Path + "." + p.Name, p.Value.Trim())).Concat(s.Sections.SelectMany(Options));
            Dictionary<string, string> expected = c.GetProperty("options").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!);
            Assert.Equal(expected, block.Sections.SelectMany(Options).ToDictionary(o => o.Key, o => o.Value));
        }
    }

    [Fact]
    public void A_song_of_ample_4_without_a_spaced_call_is_the_document_itself()
    {
        AmpleDocument doc = Parse("composition \"c\" { ample 4  tempo 120  master-seed 7 }\nvolume v {\n  gain auto(1:-3, 5:-6)\n}\n");
        Assert.Same(doc, AmpleVersions.ForBuild(doc));
    }

    [Theory]
    [InlineData("filter f {\n  cutoff auto (1:200000, 2:300)\n}\n")]           // AMP2021: a point beyond the range
    [InlineData("volume v at 1 for 2 {\n  gain auto (1:0, 9:-6)\n}\n")]          // AMP2264: a point beyond the block
    [InlineData("volume v at 1 for 2 {\n  gain lfo (1:0)\n}\n")]
    public void The_checks_of_the_parser_say_the_same_for_both_spellings_in_ample_4(string block)
    {
        string spaced = "composition \"c\" { ample 4  tempo 120  master-seed 7 }\n" + block;
        string plain = spaced.Replace("auto (", "auto(", StringComparison.Ordinal).Replace("lfo (", "lfo(", StringComparison.Ordinal);
        Assert.NotEqual(plain, spaced);
        static string[] Said(AmpleDocument d) => [.. d.Diagnostics.Select(x => $"{x.Code} {x.Severity} {x.Line} {x.Message}")];
        Assert.Equal(Said(Parse(plain)), Said(Parse(spaced)));
    }

    [Fact]
    public void The_curve_calls_line_is_no_unknown_parameter()
    {
        AmpleDocument doc = Parse("composition \"c\" { ample 4  tempo 120  master-seed 7 }\nvolume v {\n  gain auto (1:0)\n  curve-calls ample-legacy-v0.3.0\n}\n");
        Assert.DoesNotContain(doc.Diagnostics, d => d.Code == "AMP2003");
    }

    [Theory]
    [InlineData(4, "", "auto(1:2)")]                                   // ample 4: the editors see the curve
    [InlineData(3, "", "auto (1:2)")]                                  // ample 3: they see what plays, no curve
    [InlineData(4, "  curve-calls ample-legacy-v0.3.0\n", "auto (1:2)")]   // the block keeps the reading of ample 3
    public void The_editors_see_the_block_as_the_version_reads_it(int version, string extra, string expected)
    {
        AmpleDocument doc = Parse($"composition \"c\" {{ ample {version}  tempo 120  master-seed 7 }}\nvolume v {{\n  gain auto (1:2)\n{extra}}}\n");
        Assert.Equal(expected, CurveCalls.Seen(doc.Blocks.Single(), doc).Parameters.Single(p => p.Name == "gain").Value.Trim());
    }

    [Fact]
    public void A_text_that_starts_with_a_curve_name_is_no_curve_call_in_any_parameter_but_a_curve_one()
    {
        AmpleDocument doc = Parse("composition \"c\" { ample 4  tempo 120  master-seed 7 }\nspeech s {\n  text env (the rain)\n  rate auto (1:100)\n}\n");
        BlockNode seen = CurveCalls.Seen(doc.Blocks.Single(), doc);
        Assert.Equal("env (the rain)", seen.Parameters.Single(p => p.Name == "text").Value.Trim());
        Assert.Equal("auto(1:100)", seen.Parameters.Single(p => p.Name == "rate").Value.Trim());
    }

    [Fact]
    public void A_step_for_every_type_keeps_the_sets_of_the_types_real_and_offers_the_migration_for_any_block()
    {
        UpgradeStep step = AmpleVersions.Steps.Single(s => s.Key == "AmpleVersions.CurveCallSpaceFrom");
        Assert.True(step.AppliesToEveryType);
        Assert.Empty(step.TouchedTypes);   // a plain empty set: no step pretends to hold every name
        Assert.True(step.AppliesTo("volume") && step.AppliesTo("anything"));
        Assert.DoesNotContain("volume", AmpleVersions.TouchedTypes(3));
        Assert.True(AmpleVersions.TouchesEveryType(3));
        Assert.False(AmpleVersions.TouchesEveryType(AmpleVersions.Current));
        UpgradeStep named = new(3, "t", new HashSet<string> { "drums" }, b => b);
        Assert.False(named.AppliesToEveryType);
        Assert.True(named.AppliesTo("drums"));
        Assert.False(named.AppliesTo("volume"));
        // an ample 3 song whose only change is a spaced curve on a block no other step names still gets the note with the migration
        Diagnostic note = Assert.Single(Parse("composition \"c\" { ample 3  tempo 120  master-seed 7 }\nvolume v {\n  gain auto (1:2)\n}\n").Diagnostics, d => d.Code == "AMP1150");
        Assert.Contains("curve-calls", note.Fix!.Text, StringComparison.Ordinal);
        // and a song without such a text is not parsed a second time for a migration that cannot change a line
        Assert.True(CurveCalls.MayHaveSpaced(["  gain auto (1:2)"]));
        Assert.False(CurveCalls.MayHaveSpaced(["  gain auto(1:2)", "  text the env is high", "  gain 3"]));
    }

    [Fact]
    public void The_curve_calls_word_of_a_block_is_read_as_the_table_says()
    {
        using JsonDocument doc = Table();
        foreach (JsonElement c in doc.RootElement.GetProperty("written").EnumerateArray())
        {
            AmpleDocument song = Parse(c.GetProperty("song").GetString()!);
            BlockNode? block = song.Blocks.SingleOrDefault(b => b.Name == c.GetProperty("block").GetString());
            Assert.True(block is not null, c.GetProperty("name").GetString() + ": " + string.Join(" | ", song.Diagnostics.Select(d => d.Code + " " + d.Message)));
            string? word = c.GetProperty("word").ValueKind == JsonValueKind.Null ? null : c.GetProperty("word").GetString();
            Assert.True(word == CurveCalls.Written(block!), c.GetProperty("name").GetString() + ": " + CurveCalls.Written(block!));
            Assert.Equal(word == CurveCalls.Legacy, CurveCalls.IsLegacy(block!));
        }
    }

    [Theory]
    [InlineData("ample-legacy-v0.3.O", true)]
    [InlineData("AMPLE-LEGACY-V0.3.0", true)]
    [InlineData("on", false)]
    [InlineData("yes", false)]
    public void A_curve_calls_line_with_another_word_is_an_error_and_never_the_new_sound_without_a_word(string word, bool fix)
    {
        AmpleDocument song = Parse($"composition \"c\" {{ ample 4  tempo 120  master-seed 7 }}\nvolume v {{\n  curve-calls {word}\n  gain auto (1:2)\n}}\n");
        Diagnostic error = Assert.Single(song.Diagnostics, d => d.Code == "AMP2119");
        Assert.Equal(Severity.Error, error.Severity);
        Assert.Equal(fix, error.Fix is not null);
        Assert.DoesNotContain(song.Diagnostics, d => d.Code == "AMP2003");
        if (error.Fix is not null) Assert.Equal(CurveCalls.Legacy, error.Fix.Text);
    }

    [Fact]
    public void The_legacy_word_is_accepted_in_every_block_and_in_every_version()
    {
        foreach (int version in new[] { 3, 4 })
        {
            string head = $"composition \"c\" {{ ample {version}  tempo 120  master-seed 7 }}\n";
            string text = head + $"volume v {{\n  curve-calls {CurveCalls.Legacy}  # the old reading\n}}\nsynth s {{\n  curve-calls \"{CurveCalls.Legacy}\"\n}}\n";
            Assert.DoesNotContain(Parse(text).Diagnostics, d => d.Code is "AMP2119" or "AMP2003");
        }
    }

    [Fact]
    public void A_curve_calls_line_without_a_word_is_an_error_too()
    {
        AmpleDocument song = Parse("composition \"c\" { ample 4  tempo 120  master-seed 7 }\nvolume v {\n  curve-calls\n  gain auto (1:2)\n}\n");
        Assert.Contains(song.Diagnostics, d => d.Severity == Severity.Error && d.Line == 3);
    }

    [Fact]
    public void Only_what_the_templates_say_takes_a_curve_never_a_lyric_a_file_name_or_a_text()
    {
        // the text options a template marks "curve": true, and number options, take a curve; the other text options (a name, a file, a note list, a lyric) never do
        Assert.True(CurveParameters.IsOption("reverb", "room", "freeze"));
        Assert.True(CurveParameters.IsOption("eq", "low", "gain"));
        Assert.True(CurveParameters.IsOption("compressor", "output", "mix"));
        foreach ((string type, string kind, string name) in new[] { ("synth", "macro", "name"), ("sampler", "zone", "file"), ("synth", "env", "points"), ("chorus", "lfo", "rate"),
            ("compressor", "curve", "knee"), ("synth", "voice", "glide"), ("drum-voice", "voice", "pitch"), ("synth", "mod", "to"), ("sampler", "zone", "keys") })
        {
            Assert.False(CurveParameters.IsOption(type, kind, name), $"{type} {kind}.{name}");
        }

        AmpleDocument doc = Parse("composition \"c\" { ample 4  tempo 120  master-seed 7 }\nspeech s {\n  text lfo (a lyric)\n  rate auto (1:100)\n}\n"
            + "synth m {\n  macro 1 { name \"env (loud)\"  value auto (1:50) }\n}\nsampler z {\n  zone 1 { file \"auto (x).wav\" }\n}\n");
        string Seen(string block, string name) => CurveCalls.Seen(doc.Blocks.Single(b => b.Name == block), doc).Parameters.Single(p => p.Name == name).Value.Trim();
        Assert.Equal("lfo (a lyric)", Seen("s", "text"));
        Assert.Equal("auto(1:100)", Seen("s", "rate"));
        Assert.Equal("env (loud)", doc.Blocks.Single(b => b.Name == "m").Sections.Single().Parameters.Single(o => o.Name == "name").Value.Trim('"'));
        BlockNode canonical = CurveCalls.Canonical(doc.Blocks.Single(b => b.Name == "m"));
        Assert.Equal("env (loud)", canonical.Sections.Single().Parameters.Single(o => o.Name == "name").Value.Trim('"'));
        Assert.Equal("auto(1:50)", canonical.Sections.Single().Parameters.Single(o => o.Name == "value").Value);
        Assert.Equal("auto (x).wav", CurveCalls.Canonical(doc.Blocks.Single(b => b.Name == "z")).Sections.Single().Parameters.Single(o => o.Name == "file").Value.Trim('"'));
    }
}
