using System.Globalization;
using System.Text;
using System.Text.Json;
using Ample.Testing;

namespace Ample.Language.Tests;

/// <summary>Where a clip gets no notes because of a gap in what gives them (<see cref="NoteGaps"/>), the same table as <c>web/lib/test/note-gaps.test.mjs</c>.</summary>
public sealed class NoteGapsTests
{
    private static readonly JsonElement Cases = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot.Folder, "spec-tests", "clip-placements", "note-gaps.json"))).RootElement.GetProperty("cases");

    public static TheoryData<string> Names() => [.. Cases.EnumerateArray().Select(c => c.GetProperty("name").GetString()!)];

    [Theory]
    [MemberData(nameof(Names))]
    public void The_bars_without_notes_are_those_of_the_table(string name)
    {
        JsonElement one = Cases.EnumerateArray().Single(c => c.GetProperty("name").GetString() == name);
        AmpleDocument doc = Parser.Parse(TextOf(one.GetProperty("song")), Corpus.Spec);
        foreach (JsonElement clip in one.GetProperty("clips").EnumerateArray())
        {
            IReadOnlyList<NoteGap> made = NoteGaps.Of(doc, one.GetProperty("instrument").GetString()!, clip.GetProperty("at").GetInt32(), clip.GetProperty("length").GetInt32());
            Assert.Equal(
                clip.GetProperty("silent").EnumerateArray().Select(s => $"{s.GetProperty("at")} for {s.GetProperty("length")} by {string.Join(',', s.GetProperty("by").EnumerateArray())}"),
                made.Select(g => $"{g.At} for {g.Length} by {string.Join(',', g.By)}"));
        }
    }

    // the text of a song that is written as blocks, as in spec-tests/twins
    private static string TextOf(JsonElement song)
    {
        StringBuilder text = new("composition \"s\" { ample " + song.GetProperty("version") + "  tempo 120  master-seed 1 }\n");
        foreach (JsonElement b in song.GetProperty("blocks").EnumerateArray())
        {
            string places = string.Join(", ", b.GetProperty("parts").EnumerateArray().Select(p => $"{p.GetProperty("at")} for {p.GetProperty("length")}"));
            text.Append(CultureInfo.InvariantCulture, $"{b.GetProperty("type")} {b.GetProperty("name")} {(places.Length > 0 ? "at " + places + " " : string.Empty)}{{\n");
            foreach (JsonProperty p in b.GetProperty("params").EnumerateObject()) text.Append(CultureInfo.InvariantCulture, $"  {p.Name} {p.Value}\n");
            if (b.TryGetProperty("from", out JsonElement from)) foreach (JsonElement line in from.EnumerateArray()) text.Append(CultureInfo.InvariantCulture, $"  from {line}\n");
            text.Append("}\n");
        }

        return text.ToString();
    }
}
