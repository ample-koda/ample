using System.Text.Json;
using System.Text.RegularExpressions;

namespace Ample.Language.Tests;

/// <summary>The tracker block in the language: its template, its body, its checks (plan/tracker/PRODUCT-LANGUAGE.md). What needs the module is in the tests of the engine.</summary>
public sealed partial class TrackerBlockTests
{
    private const string Head = "composition \"t\" { ample 4  tempo 125  master-seed 7 }\n\n";
    private const string Music = "tracker t {\n  file \"song.it\"\n";

    [GeneratedRegex(@"\bAMP(?:71\d\d|58[12]\d)\b", RegexOptions.None, 1000)]
    private static partial Regex ProductCode();

    // the codes of PRODUCT-LANGUAGE.md section 5
    private static readonly string[] Codes =
    [
        "AMP7100", "AMP7101", "AMP7102", "AMP7103", "AMP7104", "AMP7105", "AMP7106", "AMP7107", "AMP7108", "AMP7109", "AMP7110", "AMP7111", "AMP7112", "AMP7113", "AMP7114",
        "AMP7115", "AMP7116", "AMP7117", "AMP7120", "AMP7121", "AMP7122", "AMP7123", "AMP7124", "AMP7125", "AMP7126", "AMP7130", "AMP7131", "AMP7132", "AMP7133", "AMP7134", "AMP7135",
        "AMP5810", "AMP5811", "AMP5812", "AMP5813", "AMP5814", "AMP5815", "AMP5816", "AMP5817", "AMP5820",
    ];

    private static AmpleDocument Parse(string text) => Parser.Parse(text.StartsWith("composition", StringComparison.Ordinal) ? text : Head + text, Corpus.Spec);

    private static string[] Product(AmpleDocument doc) => [.. doc.Diagnostics.Select(d => d.Code).Where(c => ProductCode().IsMatch(c)).Order(StringComparer.Ordinal)];

    private static string[] Product(string text) => Product(Parse(text));

    private static JsonElement[] Catalogue()
    {
        JsonElement root = JsonDocument.Parse(Corpus.Read("spec/diagnostics.json")).RootElement;
        JsonElement list = root.ValueKind == JsonValueKind.Array ? root : root.EnumerateObject().First(p => p.Value.ValueKind == JsonValueKind.Array).Value;
        return [.. list.EnumerateArray()];
    }

    // the text after a fix: columns are code points and these texts have none beyond the basic plane
    private static string Apply(string text, Fix fix)
    {
        string[] lines = text.Split('\n');
        int from = lines.Take(fix.Line - 1).Sum(l => l.Length + 1) + fix.Col - 1, endLine = fix.EndLine == 0 ? fix.Line : fix.EndLine;
        int to = lines.Take(endLine - 1).Sum(l => l.Length + 1) + fix.EndCol - 1;
        return text[..from] + fix.Text + text[to..];
    }

    [Fact]
    [Trait("Tracker", "L-01")]
    public void The_template_has_its_outputs_in_this_order()
    {
        Assert.Equal(103, Directory.GetFiles(Path.Combine(Corpus.Root, "spec", "templates"), "*.json").Length);
        TemplateSpec t = Corpus.Spec.Templates["tracker"];
        Assert.Equal(
            ["audio", "lane1", "lane2", "lane3", "lane4", "lane5", "lane6", "lane7", "lane8",
                "notes", "notes1", "notes2", "notes3", "notes4", "control1", "control2", "control3", "control4", "warnings"],
            t.Outputs.Select(o => PortNames.Public(o, t.Outputs, true)));
        Assert.Equal(["channel", "plugin"], t.Sections.Select(s => s.Kind));
    }

    [Fact]
    [Trait("Tracker", "L-03")]
    public void The_units_of_the_parameters_are_in_the_generated_table()
    {
        Assert.Equal("st", BlockUnits.All["tracker"]["pitch"]);
        Assert.Equal("%", BlockUnits.All["tracker"]["separation"]);
        Assert.Equal("%", BlockUnits.All["tracker"]["speed"]);
        Assert.Equal("s", BlockUnits.All["tracker"]["tail"]);
        Assert.Equal("dB", BlockUnits.All["tracker"]["gain"]);
    }

    [Fact]
    [Trait("Tracker", "L-04")]
    public void Every_code_of_the_product_is_in_the_catalogue_once_with_all_fields()
    {
        JsonElement[] entries = [.. Catalogue().Where(e => ProductCode().IsMatch(e.GetProperty("code").GetString()!))];
        Assert.Equal(Codes.Order(StringComparer.Ordinal), entries.Select(e => e.GetProperty("code").GetString()!).Order(StringComparer.Ordinal));
        foreach (JsonElement e in entries)
        {
            foreach (string field in new[] { "severity", "title", "explanation", "wrongExample", "rightExample", "since", "retired", "stage" }) Assert.True(e.TryGetProperty(field, out _), field);
            Assert.False(string.IsNullOrWhiteSpace(e.GetProperty("title").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(e.GetProperty("explanation").GetString()));
        }
    }

    [Fact]
    [Trait("Tracker", "L-05")]
    public void The_codes_that_the_sources_use_are_the_codes_of_the_catalogue()
    {
        HashSet<string> used = [];
        foreach (string folder in new[] { "src", "web/lib", "web/app", "web/remix" })
        {
            foreach (string file in Directory.EnumerateFiles(Path.Combine(Corpus.Root, folder), "*", SearchOption.AllDirectories))
            {
                string name = file.Replace('\\', '/');
                if (Path.GetExtension(name) is not (".cs" or ".mjs" or ".js") || name.Contains("/obj/", StringComparison.Ordinal) || name.Contains("/bin/", StringComparison.Ordinal)
                    || name.Contains("/test/", StringComparison.Ordinal) || name.Contains("/vendor/", StringComparison.Ordinal)) continue;
                used.UnionWith(ProductCode().Matches(File.ReadAllText(file)).Select(m => m.Value));
            }
        }

        Assert.Equal(Codes.Order(StringComparer.Ordinal), used.Order(StringComparer.Ordinal));
    }

    public static TheoryData<string> StaticCodes()
    {
        TheoryData<string> data = [];
        foreach (JsonElement e in Catalogue())
        {
            string code = e.GetProperty("code").GetString()!;
            if (Codes.Contains(code) && e.GetProperty("wrongExample").GetString() is { Length: > 0 }) data.Add(code);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(StaticCodes))]
    [Trait("Tracker", "L-06")]
    public void The_wrong_example_gives_the_code_and_the_right_one_does_not(string code)
    {
        JsonElement e = Catalogue().Single(x => x.GetProperty("code").GetString() == code);
        Assert.Contains(code, Product(e.GetProperty("wrongExample").GetString()! + "\n"));
        Assert.DoesNotContain(code, Product(e.GetProperty("rightExample").GetString()! + "\n"));
    }

    [Fact]
    [Trait("Tracker", "L-08")]
    public void The_source_closes_at_its_own_indent_and_keeps_its_text()
    {
        const string text = "tracker t {\r\n"
            + "  source {\r\n    tracker 1   # a } in a comment\r\n    pattern 0 rows 4 {\r\n"
            + "         0  1 C-5 01\r\n    }\r\n\ttitle \"tab\"\r\n  }\r\n  gain -3 dB\r\n}\r\n";
        AmpleDocument doc = Parse(Head.ReplaceLineEndings("\r\n") + text);
        BlockNode block = doc.Blocks.Single();
        Parameter source = block.Parameters.Single(p => p.Name == "source");
        Assert.Equal("tracker 1   # a } in a comment\npattern 0 rows 4 {\n     0  1 C-5 01\n}\ntitle \"tab\"", source.Value);
        Assert.Equal((3, 9, 4), (source.Line, source.EndLine, source.BodyIndent));
        Assert.Equal("-3 dB", block.Parameters.Single(p => p.Name == "gain").Value);
        Assert.Equal((6, 4 + 8), RawBodies.InSong(doc.Lines, source, 2, 8));
        Assert.Equal((8, 1), RawBodies.InSong(doc.Lines, source, 4, 0));
    }

    [Fact]
    [Trait("Tracker", "L-11")]
    public void A_tracker_without_music_says_only_that()
    {
        Assert.Equal(["AMP7100"], Product("tracker t {\n  gain -3 dB\n}\n"));
        Assert.Equal(["AMP7100"], Product("tracker t {\n  file \"\"\n}\n"));
        Assert.Empty(Product(Music + "}\n"));
    }

    [Fact]
    [Trait("Tracker", "L-12")]
    public void Each_fix_of_a_file_beside_a_source_leaves_one_of_them()
    {
        string song = Head + Music + "  source {\n    tracker 1\n  }\n}\n";
        Diagnostic both = Assert.Single(Parse(song).Diagnostics, d => d.Code == "AMP7101");
        Fix[] fixes = [both.Fix!, .. both.Alternatives!];
        Assert.Equal(2, fixes.Length);
        string source = Apply(song, fixes[0]), file = Apply(song, fixes[1]);
        Assert.Equal(Head + "tracker t {\n  source {\n    tracker 1\n  }\n}\n", source);
        Assert.Equal(Head + Music + "}\n", file);
        Assert.Empty(Product(source));
        Assert.Empty(Product(file));
    }

    [Fact]
    [Trait("Tracker", "L-13")]
    public void A_source_that_is_not_closed_does_not_eat_the_blocks_after_it()
    {
        AmpleDocument doc = Parse("tracker t {\n  source {\n    tracker 1\n    title \"x\"\n}\n\nvolume v {\n  from t.audio -> audio\n}\n");
        Diagnostic open = Assert.Single(doc.Diagnostics, d => d.Code == "AMP7102");
        Assert.Equal(4, open.Line);
        Assert.Equal(["t", "v"], doc.Blocks.Select(b => b.Name));
        Assert.Equal("tracker 1\ntitle \"x\"", doc.Blocks[0].Parameters.Single(p => p.Name == "source").Value);
        AmpleDocument closed = Parse(Apply(doc.Text, open.Fix!));
        Assert.Empty(Product(closed));
        Assert.Equal(["t", "v"], closed.Blocks.Select(b => b.Name));
    }

    [Theory]
    [Trait("Tracker", "L-14")]
    [InlineData("x.ampleseq", "sequencer")]
    [InlineData("x.wav", ".mptm")]
    [InlineData("music/x", ".mptm")]
    public void A_file_of_another_kind_is_refused(string file, string says)
    {
        Diagnostic d = Assert.Single(Parse($"tracker t {{\n  file \"{file}\"\n}}\n").Diagnostics, d => d.Code == "AMP7103");
        Assert.Contains(says, d.Message + d.Hint, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tracker", "L-14")]
    public void Every_extension_of_a_tracker_is_taken_in_any_case()
    {
        foreach (string extension in Parser.TrackerExtensions)
        {
            Assert.Empty(Product($"tracker t {{\n  file \"music/x{extension}\"\n}}\n"));
            Assert.Empty(Product($"tracker t {{\n  file \"music/x{extension.ToUpperInvariant()}\"\n}}\n"));
        }
    }

    [Fact]
    [Trait("Tracker", "L-15")]
    public void A_loop_needs_a_length()
    {
        Assert.Equal(["AMP7104"], Product(Music + "  end loop\n}\n"));
        Assert.Empty(Product(Music.Replace("tracker t", "tracker t at 1 for 4", StringComparison.Ordinal) + "  end loop\n}\n"));
        Assert.Empty(Product(Music + "  end loop\n  bars 4\n}\n"));
        Assert.Empty(Product(Music + "  end stop\n}\n"));
    }

    [Theory]
    [Trait("Tracker", "L-16")]
    [InlineData("", "lane3", "lanes lane3=rest")]
    [InlineData("  lanes lane1=1+2\n", "lane3", "lanes lane1=1+2 lane3=rest")]
    [InlineData("  lanes \"lane1=1+2\"  # drums\n", "lane3", "lanes \"lane1=1+2 lane3=rest\"  # drums")]
    public void A_lane_without_a_line_gets_one(string lanes, string lane, string line)
    {
        string song = Head + Music + lanes + "}\nvolume v {\n  from t." + lane + " -> audio\n}\n";
        Diagnostic missing = Assert.Single(Parse(song).Diagnostics, d => d.Code == "AMP7108");
        string done = Apply(song, missing.Fix!);
        Assert.Contains("  " + line + "\n", done, StringComparison.Ordinal);
        Assert.Empty(Product(done));
    }

    [Fact]
    [Trait("Tracker", "L-16")]
    public void A_notes_output_and_a_control_output_need_a_line_too()
    {
        Assert.Equal(["AMP7108"], Product(Music + "}\nsynth s {\n  from t.notes2 -> notes\n}\n"));
        Assert.Empty(Product(Music + "  note-lanes notes2=ins:4\n}\nsynth s {\n  from t.notes2 -> notes\n}\n"));
        Assert.Equal(["AMP7108"], Product(Music + "}\nfilter f {\n  cutoff 200 + 300 * t.control1\n  from t.audio -> audio\n}\n"));
    }

    [Fact]
    [Trait("Tracker", "L-17")]
    public void The_mix_beside_a_lane_is_heard_twice_only_where_they_meet()
    {
        const string t = Music + "  lanes lane1=1\n}\n";
        string song = Head + t + "volume quiet {\n  from t.lane1 -> audio\n}\nmixer m {\n  from t.audio -> audio1\n  from quiet.audio -> audio2\n}\n";
        Diagnostic twice = Assert.Single(Parse(song).Diagnostics, d => d.Code == "AMP7109");
        string done = Apply(song, twice.Fix!);
        Assert.Contains("  lanes lane1=1 lane2=rest\n", done, StringComparison.Ordinal);
        Assert.Contains("  from t.lane2 -> audio1\n", done, StringComparison.Ordinal);
        Assert.Empty(Product(done));
        Assert.Empty(Product(t + "bus a {\n  from t.audio -> audio1\n}\nbus b {\n  from t.lane1 -> audio1\n}\n"));
        Assert.Empty(Product(t + "compressor c {\n  from t.audio -> audio\n  from t.lane1 -> key\n}\n"));   // a key is listened to, not heard
    }

    [Fact]
    public void An_outside_instrument_needs_a_notes_output_that_is_connected()
    {
        const string synth = "synth s {\n  from t.notes1 -> notes\n}\n";
        Assert.Equal(["AMP7110"], Product(Music + "  outside ins:4\n}\n"));
        Assert.Equal(["AMP7110"], Product(Music + "  outside ins:4\n  note-lanes notes1=ins:5\n}\n" + synth));
        Assert.Empty(Product(Music + "  outside ins:4\n  note-lanes notes1=ins:3..5\n}\n" + synth));
        Assert.Empty(Product(Music + "  outside ins:4\n}\n" + synth.Replace("notes1", "notes", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("  channel 129 { gain -3 dB }\n", "AMP7115")]
    [InlineData("  channel 0 { gain -3 dB }\n", "AMP7115")]
    [InlineData("  plugin 251 { mix 50 % }\n", "AMP7115")]
    [InlineData("  channel 3 { gain -3 dB }\n  channel 03 { pan 20 }\n", "AMP7115")]
    [InlineData("  channel 3 { gain -90 dB }\n", "AMP2021")]
    [InlineData("  channel 3 { pan 200 }\n", "AMP2021")]
    public void A_section_has_a_number_that_can_be_there_once_and_values_in_their_range(string sections, string code)
    {
        Assert.Contains(Parse(Music + sections + "}\n").Diagnostics, d => d.Code == code);
        Assert.DoesNotContain(Parse(Music + "  channel 3 { gain -3 dB  pan 20 }\n  channel 4 { pitch auto(1: 0, 2: 100) }\n  plugin 3 { mix 50 % }\n}\n").Diagnostics,
            d => d.Severity == Severity.Error || d.Code == "AMP2021");
    }

    [Fact]
    [Trait("Tracker", "L-22")]
    public void A_module_with_a_tracker_gives_two_different_trackers_for_two_uses()
    {
        const string module = "ample 4\nmodule tune version 1.0\nparam which 1\nparam pitch C4\noutput audio t.audio\n\ntracker t {\n  source {\n    tracker 1\n    pattern 0 rows 16 {\n"
            + "    }\n    fill pattern 0 channel 1 rows 0..15 instrument 1 = \"$pitch:1/4\"\n  }\n  lanes lane1=$which\n  channel 2 { gain -3 dB\n    pan 20 }\n}\n";
        ExpandedSong song = ModuleExpander.Expand(
            Head + "use tune@1.0 as a {\n}\nuse tune@1.0 as b {\n  which 2\n  pitch E4\n}\n", Corpus.Spec, name => name == "tune" ? new ModuleSource("tune", module, "test") : null);
        Assert.Empty(song.Diagnostics);
        AmpleDocument doc = Parser.Parse(song.Text, Corpus.Spec);
        Assert.Empty(Product(doc));
        BlockNode[] trackers = [.. doc.Blocks.Where(b => b.Type == "tracker")];
        Assert.Equal(["lane1=1", "lane1=2"], trackers.Select(t => t.Parameters.Single(p => p.Name == "lanes").Value));
        string[] expanded = [.. trackers.Select(t => TrackerFill.Expand(t.Parameters.Single(p => p.Name == "source").Value, TrackerFill.SongOf(doc)).Text)];
        Assert.Contains("1 C-5 01", expanded[0], StringComparison.Ordinal);
        Assert.Contains("1 E-5 01", expanded[1], StringComparison.Ordinal);
        Assert.All(trackers, t => Assert.Equal("channel2", Assert.Single(t.Sections).Path));
    }

    [Theory]
    [Trait("Tracker", "L-23")]
    [InlineData("  file \"song.it\"\n")]
    [InlineData("  source {\n    tracker 1\n    title \"tune\"\n  }\n")]
    public void Rename_and_copy_keep_the_music(string music)
    {
        string song = Head + "tracker tune {\n" + music
            + "  lanes lane1=1 lane2=rest\n}\nmixer m {\n  from tune.lane1 -> audio1\n  from tune.lane2 -> audio2\n}\nsynth s {\n  from tune.notes -> notes\n}\n";
        EditResult renamed = Edits.RenameBlock(Parse(song), "tune", "other", Corpus.Spec);
        Assert.Equal(song.Replace("tracker tune {", "tracker other {", StringComparison.Ordinal).Replace("from tune.", "from other.", StringComparison.Ordinal), Edits.Apply(song, renamed.Edits));
        AmpleDocument copied = Parse(Edits.Apply(song, Edits.CopyBlock(Parse(song), "tune", "second").Edits));
        BlockNode[] trackers = [.. copied.Blocks.Where(b => b.Type == "tracker")];
        Assert.Equal(["second", "tune"], trackers.Select(t => t.Name).Order(StringComparer.Ordinal));
        Assert.Equal(trackers[0].Parameters.Select(p => (p.Name, p.Value)), trackers[1].Parameters.Select(p => (p.Name, p.Value)));
    }

    [Theory]
    [Trait("Tracker", "L-25")]
    [InlineData("")]
    [InlineData("ample 1  ")]
    [InlineData("ample 3  ")]
    [InlineData("ample 4  ")]
    public void A_tracker_reads_as_ample_4_in_every_song(string version)
    {
        AmpleDocument doc = Parse($"composition \"t\" {{ {version}tempo 125  master-seed 7 }}\n\n{Music}}}\n");
        BlockNode block = doc.Blocks.Single();
        Assert.Equal(4, AmpleVersions.OfBlock(block, AmpleVersions.Of(doc)));
        Assert.Equal(block.Parameters.Select(p => p.Value), AmpleVersions.ForBuild(doc).Blocks.Single().Parameters.Select(p => p.Value));
    }
}
