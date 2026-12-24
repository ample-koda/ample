using Ample.Tracker;

namespace Ample.Language.Tests;

/// <summary>The help of the editors at a tracker block (TEST-MATRIX-product.md H-01 to H-03, H-05 and H-10 to H-12).</summary>
public sealed class TrackerLanguageTests
{
    private const string Head = "composition \"t\" { ample 4  tempo 125  master-seed 7 }\n";

    private static string Fixture(string name) => Corpus.Normalize(Corpus.Read($"spec-tests/tracker-block/fixtures/{name}.ampletracker")).TrimEnd('\n');

    // a song with a module of its own, its source { so many spaces from the left
    private static string Inline(string module, int indent = 2, string lines = "") =>
        Head + "tracker t at 1 for 4 {\n" + lines + new string(' ', indent) + "source {\n"
        + string.Concat(module.Split('\n').Select(l => l.Length == 0 ? "\n" : new string(' ', indent + 2) + l + "\n")) + new string(' ', indent) + "}\n}\n";

    // a song that plays trackers/<name>.ampletracker
    private static string Playing(string name, string lines) => Head + $"tracker t at 1 for 4 {{\n  file trackers/{name}.ampletracker\n{lines}}}\n";

    private static AmpleDocument Parse(string song) => Parser.Parse(song, Corpus.Spec, new ParseOptions
    {
        ReadFile = path => path.StartsWith("trackers/", StringComparison.Ordinal) && path.EndsWith(".ampletracker", StringComparison.Ordinal) ? Fixture(path[9..^13]) : null,
    });

    // the line and column (from 1) of the n-th time a text stands in the song, and so many characters further
    private static (int Line, int Col) At(string song, string what, int further = 0, int time = 1)
    {
        int at = -1;
        for (int i = 0; i < time; i++) at = song.IndexOf(what, at + 1, StringComparison.Ordinal);
        Assert.True(at >= 0, $"\"{what}\" is not in the song");
        at += further;
        int start = song.LastIndexOf('\n', at - 1) + 1;
        return (1 + song.AsSpan(0, at).Count('\n'), at - start + 1);
    }

    private static string Piece(string song, Location at) => song.Split('\n')[at.Line - 1][(at.Col - 1)..(at.EndCol - 1)];

    private static string[] Labels(string song, (int Line, int Col) at) => [.. Queries.CompletionAt(Parse(song), Corpus.Spec, at.Line, at.Col).Select(c => c.Label)];

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(9)]
    [Trait("Tracker", "H-01")]
    public void Completion_inside_the_source_is_the_trackers_at_the_columns_of_the_song(int indent)
    {
        string module = Fixture("tiny").Replace("format it", "format i", StringComparison.Ordinal);
        string song = Inline(module, indent);
        (int line, int col) = At(song, "format i", 8);
        IReadOnlyList<CompletionItem> found = Queries.CompletionAt(Parse(song), Corpus.Spec, line, col);
        IReadOnlyList<TrackerCompletion> own = TrackerText.Complete(module, module.IndexOf("format i", StringComparison.Ordinal) + 8);
        Assert.Equal(own.Select(c => c.Label), found.Select(c => c.Label));
        CompletionItem it = Assert.Single(found, c => c.Label == "it");
        Assert.Equal((col - 1, col), (it.Replace!.From, it.Replace.To));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(9)]
    [Trait("Tracker", "H-02")]
    public void Help_inside_the_source_is_the_trackers(int indent)
    {
        string module = Fixture("tiny"), song = Inline(module, indent);
        foreach (string word in new[] { "speed", "loop", "C-5", "v64" })
        {
            (int line, int col) = At(song, word, 1);
            TrackerHover own = TrackerText.Hover(module, module.IndexOf(word, StringComparison.Ordinal) + 1)!;
            string help = Queries.HoverAt(Parse(song), Corpus.Spec, line, col)!;
            Assert.Contains(own.Title, help, StringComparison.Ordinal);
            Assert.Contains(own.Body, help, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(9)]
    [Trait("Tracker", "H-03")]
    public void The_words_inside_the_source_have_the_kinds_of_the_tracker(int indent)
    {
        string module = Fixture("tiny"), song = Inline(module, indent);
        string[] lines = song.Split('\n');
        Assert.Equal(
            TrackerText.Tokens(module).Select(t => $"{t.Kind} {module.Substring(t.Start, t.Length)}"),
            TrackerLanguage.Tokens(Parse(song)).Select(t => $"{t.Kind} {lines[t.Line].Substring(t.Column, t.Length)}"));
    }

    [Fact]
    [Trait("Tracker", "H-05")]
    public void The_lists_of_the_block_offer_the_names_of_the_module()
    {
        string song = Playing("plug", "  lanes lane1= lane2=1\n  mute \n  outside \n  instrument \n");
        string[] lanes = Labels(song, At(song, "lane1=", 6));
        Assert.Contains("1", lanes);
        Assert.Contains("\"Lead\"", lanes);
        Assert.Contains("ins:2", lanes);
        Assert.Contains("ins:\"Synth\"", lanes);
        Assert.Contains("rest", lanes);
        string[] mute = Labels(song, At(song, "  mute ", 7));
        Assert.Contains("\"Bass\"", mute);
        Assert.DoesNotContain("rest", mute);
        string[] outside = Labels(song, At(song, "outside ", 8));
        Assert.Equal(["ins:1", "ins:\"Pluck\"", "ins:2", "ins:\"Synth\""], outside);
        Assert.Equal(["1", "2"], Labels(song, At(song, "  instrument ", 13)));
    }

    [Fact]
    [Trait("Tracker", "H-05")]
    public void A_lane_that_has_a_line_is_not_offered_again()
    {
        string song = Playing("tiny", "  lanes lane1=1 \n");
        string[] lanes = Labels(song, At(song, "lane1=1 ", 8));
        Assert.DoesNotContain("lane1", lanes);
        Assert.Equal(7, lanes.Length);
        Assert.Equal("lane2=", Queries.CompletionAt(Parse(song), Corpus.Spec, 4, 17)[0].Insert);
    }

    [Fact]
    [Trait("Tracker", "H-05")]
    public void The_start_offers_the_orders_of_the_subsong_and_the_rows_of_a_measure()
    {
        string song = Playing("subs", "  subsong 1\n  start 0\n  stop 1:0\n");
        IReadOnlyList<CompletionItem> orders = Queries.CompletionAt(Parse(song), Corpus.Spec, 5, 10);
        Assert.Equal(["0", "1"], orders.Select(c => c.Label));
        Assert.All(orders, c => Assert.Equal("pattern 1 \"B\", 16 rows", c.Detail));
        IReadOnlyList<CompletionItem> rows = Queries.CompletionAt(Parse(song), Corpus.Spec, 6, 10);
        Assert.Equal("0", rows[0].Label);
        Assert.All(rows, c => Assert.Equal(new ReplacedColumns(10, 11), c.Replace));
    }

    [Theory]
    [InlineData("tiny")]
    [InlineData("plug")]
    [Trait("Tracker", "H-10")]
    public void Formatting_a_song_with_a_source_twice_changes_nothing_the_second_time(string name)
    {
        string messy = Inline(Fixture(name).Replace("speed 6  tempo 125\n", "   speed 6  tempo 125  \n", StringComparison.Ordinal), 4);
        string once = Formatter.Format(messy, Corpus.Spec);
        Assert.NotEqual(messy, once);
        Assert.Contains("  source {\n    tracker 1\n", once, StringComparison.Ordinal);
        Assert.Contains("    " + TrackerText.FormatText(Fixture(name)).TrimEnd('\n').Split('\n')[3] + "\n", once, StringComparison.Ordinal);
        Assert.Equal(once, Formatter.Format(once, Corpus.Spec));
    }

    [Fact]
    [Trait("Tracker", "H-10")]
    public void A_module_with_a_mistake_keeps_its_lines()
    {
        string module = Fixture("tiny").Replace("1 C-5 01 v64\n   8", "1   H-5   01 v64\n   8", StringComparison.Ordinal);
        string once = Formatter.Format(Inline(module), Corpus.Spec);
        foreach (string line in module.Split('\n')) Assert.Contains("    " + line + "\n", once, StringComparison.Ordinal);
        Assert.Equal(module, Formatter.FormatTracker(module));
    }

    private const string Lists = "  lanes lane1=\"Lead\" lane2=rest\n  note-lanes notes1=\"Lead\"+2\n  solo \"Lead\"\n  mute \"Lead\"+3   # not the Lead\n";

    private static string Apply(string text, IReadOnlyList<TextEdit> edits) => Edits.Apply(text, edits);

    [Fact]
    [Trait("Tracker", "H-11")]
    public void Renaming_a_channel_in_the_text_changes_the_lists_that_name_it_and_nothing_else()
    {
        string song = Inline(Fixture("tiny").Replace("title \"Tiny\"", "title \"Lead\"", StringComparison.Ordinal), 2, Lists);
        (int line, int col) = At(song, "channel 1 \"Lead\"", 12);
        TrackerRename made = TrackerLanguage.Rename(Parse(song), line, col, "Solo voice")!;
        Assert.Null(made.Error);
        Assert.Null(made.File);
        Assert.Equal(5, made.Song.Count);
        string after = Apply(song, made.Song);
        Assert.Contains("title \"Lead\"", after, StringComparison.Ordinal);
        Assert.Contains("# not the Lead", after, StringComparison.Ordinal);
        Assert.Contains("  lanes lane1=\"Solo voice\" lane2=rest\n  note-lanes notes1=\"Solo voice\"+2\n  solo \"Solo voice\"\n  mute \"Solo voice\"+3 ", after, StringComparison.Ordinal);
        Assert.Contains("channel 1 \"Solo voice\"", after, StringComparison.Ordinal);
        Assert.Equal(after.Replace("Solo voice", "Lead", StringComparison.Ordinal), song);
    }

    [Fact]
    [Trait("Tracker", "H-11")]
    public void Renaming_in_a_list_changes_the_file_too()
    {
        string song = Playing("tiny", Lists);
        (int line, int col) = At(song, "lane1=\"Lead\"", 8);
        AmpleDocument doc = Parse(song);
        Assert.Equal("Lead", TrackerLanguage.NameAt(doc, line, col)!.Value.Name);
        TrackerRename made = TrackerLanguage.Rename(doc, line, col, "Top")!;
        Assert.Equal(4, made.Song.Count);
        Assert.Equal("trackers/tiny.ampletracker", made.File);
        Assert.Equal(Fixture("tiny").Replace("\"Lead\"", "\"Top\"", StringComparison.Ordinal), Apply(Fixture("tiny"), made.InFile));
    }

    [Theory]
    [InlineData("Bass")]        // the module has it: the lists would not say which one
    [InlineData(" ")]
    [InlineData("a \"b\"")]
    [Trait("Tracker", "H-11")]
    public void A_name_that_a_list_could_not_say_is_refused(string name)
    {
        string song = Inline(Fixture("tiny"), 2, Lists);
        (int line, int col) = At(song, "channel 1 \"Lead\"", 12);
        TrackerRename made = TrackerLanguage.Rename(Parse(song), line, col, name)!;
        Assert.NotNull(made.Error);
        Assert.Empty(made.Song);
    }

    [Fact]
    [Trait("Tracker", "H-12")]
    public void A_lane_leads_to_its_instrument_and_an_order_to_its_pattern()
    {
        string song = Inline(Fixture("plug"), 2, "  lanes lane3=ins:2 lane4=\"Bass\"\n  start 0\n");
        AmpleDocument doc = Parse(song);
        Assert.Equal("instrument 2 \"Synth\" {", Piece(song, Go(doc, At(song, "ins:2", 4))!.At));
        Assert.Equal("channel 2 \"Bass\"", Piece(song, Go(doc, At(song, "\"Bass\"", 2))!.At));
        Assert.Equal("pattern 0 \"A\" rows 16 {", Piece(song, Go(doc, At(song, "start 0", 6))!.At));
        Assert.Equal("pattern 0 \"A\" rows 16 {", Piece(song, Go(doc, At(song, "{ 0 }", 2))!.At));
        Assert.Equal("instrument 2 \"Synth\" {", Piece(song, Go(doc, At(song, "02 v64", 1))!.At));
    }

    [Fact]
    [Trait("Tracker", "H-12")]
    public void The_place_in_a_file_names_the_file()
    {
        string song = Playing("two", "  start 1\n");
        AmpleDocument doc = Parse(song);
        TrackerDefinition pattern = Go(doc, At(song, "start 1", 6))!;
        Assert.Equal("trackers/two.ampletracker", pattern.File);
        Assert.Equal("pattern 1 \"B\" rows 16 {", Piece(Fixture("two"), pattern.At));
        Assert.Equal(new TrackerDefinition("trackers/two.ampletracker", new Location(1, 1, 1)), Go(doc, At(song, "trackers/two", 2)));
    }

    private static TrackerDefinition? Go(AmpleDocument doc, (int Line, int Col) at) => TrackerLanguage.DefinitionAt(doc, at.Line, at.Col);
}
