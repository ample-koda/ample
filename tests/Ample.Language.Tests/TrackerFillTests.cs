using System.Text.Json;
using Ample.Testing;

namespace Ample.Language.Tests;

/// <summary>The fill lines of a tracker text (<see cref="TrackerFill"/>) against the corpus the browser twin reads too (spec-tests/tracker-block/fill.json).</summary>
public sealed class TrackerFillTests
{
    private const string Song = "composition \"t\" { ample 4  tempo 125  master-seed 7 }\n\n";

    public static TheoryData<string> Cases()
    {
        TheoryData<string> data = [];
        foreach (JsonElement c in Corpus().EnumerateArray()) data.Add(c.GetProperty("name").GetString()!);
        return data;
    }

    private static JsonElement Corpus() =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot.Folder, "spec-tests", "tracker-block", "fill.json"))).RootElement.GetProperty("cases");

    private static string Lines(JsonElement array, string newLine = "\n") => string.Join(newLine, array.EnumerateArray().Select(l => l.GetString()));

    private static string Source(params string[] lines) => string.Concat(lines.Select(l => "    " + l + "\n"));

    [Theory]
    [MemberData(nameof(Cases))]
    [Trait("Tracker", "L-18")]
    [Trait("Tracker", "L-19")]
    [Trait("Tracker", "L-20")]
    public void A_fill_line_becomes_the_cells_of_the_corpus(string name)
    {
        JsonElement c = Corpus().EnumerateArray().Single(x => x.GetProperty("name").GetString() == name);
        Func<NotePipeline.Context>? song = null;
        if (c.TryGetProperty("song", out _)) song = () => new NotePipeline.Context();
        if (c.TryGetProperty("beatsPerBar", out JsonElement beats)) song = () => new NotePipeline.Context { BeatsPerBar = beats.GetDecimal() };
        bool bake = c.TryGetProperty("bake", out _);
        foreach (string newLine in new[] { "\n", "\r\n" })
        {
            string text = Lines(c.GetProperty("text"), newLine);
            TrackerFillResult result = bake ? TrackerFill.Bake(text, song) : TrackerFill.Expand(text, song);
            Assert.Equal(Lines(c.GetProperty("expect"), newLine), result.Text);
            Assert.Equal(c.GetProperty("lines").EnumerateArray().Select(l => l.GetInt32()), result.Lines.Select(l => l.Line));
            Assert.Equal(c.GetProperty("issues").EnumerateArray().Select(i => $"{i[0].GetString()} {i[1].GetInt32()}"), result.Issues.Select(i => $"{i.Code} {i.Line}"));
        }
    }

    [Fact]
    [Trait("Tracker", "L-20")]
    public void A_column_behind_a_filled_cell_is_the_column_in_the_text()
    {
        string row = "   0  1 C-5 01 | 6 E-5 01";
        TrackerFillResult result = TrackerFill.Expand($"pattern 0 rows 4 {{\n{row}\n}}\nfill pattern 0 channel 4 rows 0..3 instrument 1 = \"C4:1/4\"", null);
        string made = result.Text.Split('\n')[1];
        Assert.Equal(row.IndexOf("E-5", StringComparison.Ordinal), result.Lines[1].Column(made.IndexOf("E-5", StringComparison.Ordinal)));
        Assert.Equal(row.IndexOf("C-5", StringComparison.Ordinal), result.Lines[1].Column(row.IndexOf("C-5", StringComparison.Ordinal)));
        Assert.Equal(row.IndexOf('6'), result.Lines[1].Column(made.IndexOf("4 C-5", StringComparison.Ordinal) + 3));
    }

    [Fact]
    public void Fill_lines_follow_a_pattern_or_a_channel_that_gets_another_number()
    {
        const string text = "fill pattern 3 channel 2 rows 0..7 instrument 1 = \"C4\"\nfill pattern 4 channel 5 rows 0..7 instrument 1 = \"C4\"\ntitle \"x\"";
        Assert.Equal(
            "fill pattern 0 channel 2 rows 0..7 instrument 1 = \"C4\"\nfill pattern 4 channel 6 rows 0..7 instrument 1 = \"C4\"\ntitle \"x\"",
            TrackerFill.Renumber(text, p => p == 3 ? 0 : p, c => c == 5 ? 6 : c));
        Assert.Equal("fill pattern 4 channel 5 rows 0..7 instrument 1 = \"C4\"\ntitle \"x\"", TrackerFill.Renumber(text, p => p == 3 ? null : p, c => c));
        Assert.Equal([1], TrackerFill.Touching(text, 4, (7, 9), (4, 6)).Order());
        Assert.Empty(TrackerFill.Touching(text, 4, (8, 9), (4, 6)));
    }

    [Fact]
    [Trait("Tracker", "L-21")]
    public void A_fill_line_uses_a_helper_of_the_song_and_a_file_on_its_own_says_that_it_cannot()
    {
        const string helper = "helper riff(Notes n) -> Notes { return n |> transpose(+12) }\n\nmidi-clip c at 1 for 1 {\n  notes \"1:0:1:60:96\"\n}\n\n";
        string source = Source("tracker 1", "pattern 0 rows 16 {", "}", "fill pattern 0 channel 1 rows 0..15 instrument 1 = riff(chords(\"C\"))");
        AmpleDocument doc = Parser.Parse(Song + helper + "tracker t {\n  source {\n" + source + "  }\n}\n", global::Ample.Language.Tests.Corpus.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Code is "AMP7126" or "AMP7015");
        string body = doc.Blocks.Single(b => b.Type == "tracker").Parameters.Single(p => p.Name == "source").Value;
        Assert.Contains("1 G-6 01", TrackerFill.Expand(body, TrackerFill.SongOf(doc)).Text, StringComparison.Ordinal);
        Assert.Equal("AMP7126", Assert.Single(TrackerFill.Expand(body, null).Issues).Code);
    }

    [Fact]
    [Trait("Tracker", "L-21")]
    public void A_problem_of_a_fill_line_stands_at_its_place_in_the_song()
    {
        string source = Source("tracker 1", "pattern 0 rows 16 {", "}", "fill pattern 9 channel 1 rows 0..15 instrument 1 = \"C4\"");
        AmpleDocument doc = Parser.Parse(Song + "tracker t {\n  source {\n" + source + "  }\n}\n", global::Ample.Language.Tests.Corpus.Spec);
        Diagnostic problem = Assert.Single(doc.Diagnostics, d => d.Code == "AMP7015");
        Assert.Equal((8, 5), (problem.Line, problem.Col));
    }
}
