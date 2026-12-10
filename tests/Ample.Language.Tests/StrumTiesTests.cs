using System.Text.Json;

namespace Ample.Language.Tests;

/// <summary>
/// strum() over tied notes (spec-tests/strum/ties.json, the steps cases; web/lib/test/note-pipeline.test.mjs runs the same): with ties join a tied
/// chain is one note, the attack moves by the delay and keeps its end, a piece the delay passes is dropped; ties restrike gives what it gave before.
/// </summary>
[Trait("Category", "Conformance")]
public sealed class StrumTiesTests
{
    public static IEnumerable<object[]> Cases()
    {
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Corpus.Root, "spec-tests", "strum", "ties.json")));
        foreach (JsonElement c in doc.RootElement.GetProperty("steps").EnumerateArray())
        {
            yield return new object[] { c.GetProperty("id").GetString()!, "join" };
            yield return new object[] { c.GetProperty("id").GetString()!, "restrike" };
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void A_strum_with_ties_join_moves_a_tied_chain_as_one_note_and_restrike_stays(string id, string ties)
    {
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Corpus.Root, "spec-tests", "strum", "ties.json")));
        JsonElement c = doc.RootElement.GetProperty("steps").EnumerateArray().First(x => x.GetProperty("id").GetString() == id);
        decimal beatsPerBar = c.GetProperty("beatsPerBar").GetDecimal();
        PipeValue source;
        using (NotePipeline.UseMeter(beatsPerBar))
        {
            List<PipeNote> events = NotePipeline.ReadNotes(c.GetProperty("source").GetString()!, []);
            long end = events.Max(e => e.At + e.Len);
            source = new PipeValue { Events = events, Span = Math.Max(1, (end + NotePipeline.Bar - 1) / NotePipeline.Bar) * NotePipeline.Bar };
        }

        NotePipeline.Context context = new()
        {
            Tempo = "120",
            BeatsPerBar = beatsPerBar,
            Source = name => name == "tied" ? new NotePipeline.SourceInfo(source, "test:tied", null) : new NotePipeline.SourceInfo(null, null, $"There is no block \"{name}\""),
        };
        PipeResult result = NotePipeline.Evaluate($"tied.notes |> strum({c.GetProperty("spread").GetString()}, ties={ties})", context);
        Assert.Empty(result.Errors);
        Assert.Equal(c.GetProperty(ties).GetProperty("notes").GetString(), result.Notes);
        Assert.Equal(c.GetProperty(ties).GetProperty("span").GetInt64(), result.Span);
    }
}
