using System.Text.Json;

namespace Ample.Language.Tests;

/// <summary>The version a song states is the one the parser reads, also with a comment behind the composition line (the table is shared with the web).</summary>
public class SongVersionTests
{
    public static TheoryData<string> Rows()
    {
        TheoryData<string> rows = [];
        foreach (JsonElement row in Table()) rows.Add(row.GetProperty("id").GetString()!);
        return rows;
    }

    [Theory]
    [MemberData(nameof(Rows))]
    public void The_version_of_a_song_is_the_one_the_parser_reads(string id)
    {
        JsonElement row = Table().Single(r => r.GetProperty("id").GetString() == id);
        string[] song = [.. row.GetProperty("song").EnumerateArray().Select(l => l.GetString()!), "volume v { gain 1 dB }"];
        string text = string.Join('\n', song);
        int stated = row.GetProperty("stated").GetInt32();
        Assert.Equal(stated, AmpleVersions.OfText(text));
        Assert.Equal(stated, AmpleVersions.Of(Parser.Parse(text, Corpus.Spec).Project));
        Assert.Equal(row.GetProperty("lines").GetInt32(), AmpleVersions.OfLines(song));   // ample 1 to 3 as it was
        Assert.Equal(stated >= AmpleVersions.QuoteRuleFrom, AmpleVersions.OfLines(song) >= AmpleVersions.QuoteRuleFrom);
    }

    [Theory]
    [InlineData(3, "")]
    [InlineData(3, "   # the song")]
    [InlineData(4, "")]
    [InlineData(4, "   # the song")]
    public void A_comment_behind_the_composition_line_does_not_change_how_a_text_is_read(int version, string behind)
    {
        string song = $"composition \"x\" {{ ample {version}  tempo 120  master-seed 1 }}{behind}\nspeech v at 1 for 2 {{\n  text \"5\\\" disk\" # note\n}}\n";
        string value = Parser.Parse(song, Corpus.Spec).Blocks.Single(b => b.Name == "v").Parameters.Single(p => p.Name == "text").Value;
        Assert.Equal(version == 4 ? "5\" disk" : "\"5\\\" disk\" # note", value);
    }

    private static List<JsonElement> Table()
    {
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Corpus.Root, "spec-tests", "song-version", "cases.json")));
        return [.. doc.RootElement.GetProperty("rows").EnumerateArray().Select(e => e.Clone())];
    }
}
