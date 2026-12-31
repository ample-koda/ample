using System.Globalization;
using System.Text.Json;
using Ample.Testing;

namespace Ample.Language.Tests;

/// <summary>Clips that begin inside a bar (<see cref="PlacedClips"/>, <c>clip.layout</c>): spec-tests/clip-places/cases.json, which web/lib/test/clip-spots.test.mjs reads too.</summary>
public sealed class ClipSpotTests
{
    private static readonly SongEditContext Context = new(Corpus.Spec, Parse, () => new ParseOptions());

    public static TheoryData<string> Reads() => [.. Cases("read").Select(Name)];

    public static TheoryData<string> Changes() => [.. Cases("edits").Select(Name)];

    [Theory]
    [MemberData(nameof(Reads))]
    public void The_text_says_where_the_clips_lie_and_plays_the_notes(string name)
    {
        JsonElement one = Cases("read").First(c => Name(c) == name);
        string text = one.GetProperty("text").GetString()!;
        AmpleDocument doc = Parse(text);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        PlacedLine? line = PlacedClips.Of(doc, doc.Blocks.First(b => b.Name == one.GetProperty("player").GetString()));
        Assert.Equal(Said(one.GetProperty("clips")), Said(line));
        if (line is not null) Assert.Equal((one.GetProperty("holder").GetString(), one.GetProperty("pattern").GetString()), (line.Holder, line.Pattern));
        // written again it is the same text, so that a clip that nobody moved changes nothing
        if (line is not null && doc.Blocks.First(b => b.Name == line.Holder) is { Type: "midi-clip" } holder)
        {
            Assert.Equal(holder.Parameters.First(p => p.Name == "notes").Value.Trim(), PlacedClips.Write(line.Pattern, line.Clips, holder.Parts[0].At, line.Bar));
        }

        if (!one.TryGetProperty("notes", out JsonElement notes)) return;   // test-pattern-ok: a case without notes ends here, what it holds is checked above
        BlockNode played = Parser.Parse(text, Corpus.Spec, new ParseOptions { ApplyNoteFlow = true }).Blocks.First(b => b.Name == line!.Holder);
        Assert.True(StructuredMidiNotes.TryParse(played.Parameters.First(p => p.Name == "notes").Value.Trim('"'), StructuredMidiNotes.MicrobeatsPerBeat, out IReadOnlyList<StructuredMidiNote> read,
            ClipBars.Of(4)));
        Assert.Equal(
            notes.EnumerateArray().Select(n => n.GetString()!),
            read.Select(n => string.Create(CultureInfo.InvariantCulture, $"{n.Bar}:{PlacedClips.Beats(n.BeatMicrobeats)}:{PlacedClips.Beats(n.LengthMicrobeats)}:{n.Pitch}")));
    }

    [Theory]
    [MemberData(nameof(Changes))]
    public void A_block_gets_the_clips_that_are_asked_for(string name)
    {
        JsonElement one = Cases("edits").First(c => Name(c) == name);
        string text = one.GetProperty("text").GetString()!, block = one.GetProperty("block").GetString()!;
        List<object> clips = [.. one.GetProperty("clips").EnumerateArray().Select(c => (object)c)];
        string op = JsonSerializer.Serialize(new { type = "clip.layout", block, clips });
        using JsonDocument json = JsonDocument.Parse(op);
        SongEditResult made = SongEdits.Run(text, json.RootElement, Context);
        if (one.TryGetProperty("error", out JsonElement error))
        {
            Assert.False(made.Ok);
            Assert.Contains(error.GetString()!, made.Error, StringComparison.Ordinal);
            return;
        }

        Assert.True(made.Ok, made.Error);
        if (one.TryGetProperty("becomes", out JsonElement becomes)) Assert.Equal(Lines(becomes.GetString()!), Lines(made.Text!));
        AmpleDocument doc = Parse(made.Text!);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error || d.Code == "L015");
        BlockNode node = doc.Blocks.First(b => b.Name == block);
        if (one.TryGetProperty("parts", out JsonElement parts)) Assert.Equal(parts.GetString(), string.Join(", ", node.Parts.Select(p => $"{p.At} for {p.Length}")));
        if (one.TryGetProperty("clipsAfter", out JsonElement after)) Assert.Equal(Said(after), Said(PlacedClips.Of(doc, node)));
    }

    [Fact]
    public void One_clip_of_a_line_with_places_inside_a_bar_gets_notes_of_its_own()
    {
        string moved = Cases("read")[0].GetProperty("text").GetString()!;
        SongEditResult made = ClipRepeats.Unique(moved, Context, "bass", 1);
        Assert.True(made.Ok, made.Error);
        AmpleDocument doc = Parse(made.Text!);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        PlacedLine own = PlacedClips.Of(doc, doc.Blocks.First(b => b.Name == "bass-own"))!;
        Assert.Equal("riff-own", own.Pattern);
        Assert.Equal(new ClipSpot(9, 2 * NotePipeline.Beat), Assert.Single(own.Clips).At);
        Assert.Null(PlacedClips.Of(doc, doc.Blocks.First(b => b.Name == "bass")));   // the other clip is on its bar again
    }

    private static string Said(PlacedLine? line) =>
        line is null ? "in the header" : string.Join(' ', line.Clips.Select(c => $"{c.At.Bar}+{PlacedClips.Beats(c.At.In)}:{PlacedClips.Beats(c.Length)}@{PlacedClips.Beats(c.From)}"));

    private static string Said(JsonElement clips)
    {
        string N(JsonElement c, string field) => c.GetProperty(field).GetDecimal().ToString("0.######", CultureInfo.InvariantCulture);
        return clips.ValueKind == JsonValueKind.Null ? "in the header" : string.Join(' ', clips.EnumerateArray().Select(c => $"{N(c, "bar")}+{N(c, "beat")}:{N(c, "beats")}@{N(c, "from")}"));
    }

    // the word that is taken out takes its line along: an edit leaves no empty line behind in the block
    [Fact]
    public void A_split_of_the_only_clip_of_notes_that_begin_again_leaves_no_empty_line()
    {
        const string Song = "composition \"band\" { ample 4  tempo 120  master-seed 3 }\n\nmidi-clip riff at 1 for 4 {\n  notes 1:0:1:45:96 2:0:1:41:96 3:0:1:48:96 4:0:1:43:96\n"
            + "  placements restart\n}\n\nsynth bass at 1 for 4 {\n  from riff.notes -> notes\n}\n\nmaster out {\n  from bass.audio -> audio\n}\n";
        const string Op = """{"type":"clip.layout","block":"bass","clips":[{"clip":0,"bar":1,"beat":0,"beats":8},{"clip":0,"bar":3,"beat":0,"beats":8,"skip":8}]}""";
        using JsonDocument json = JsonDocument.Parse(Op);
        SongEditResult made = SongEdits.Run(Song, json.RootElement, Context);
        Assert.True(made.Ok, made.Error);
        Assert.Contains("midi-clip riff at 1 for 4 {\n  notes 1:0:1:45:96 2:0:1:41:96 3:0:1:48:96 4:0:1:43:96\n}\n", made.Text, StringComparison.Ordinal);
        Assert.Contains("synth bass at 1 for 2, 3 for 2 {", made.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("placements", made.Text, StringComparison.Ordinal);
    }

    private static string Lines(string text) => string.Join('\n', text.Split('\n').Where(l => l.Trim().Length > 0));

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Corpus.Spec);

    private static string Name(JsonElement one) => one.GetProperty("name").GetString()!;

    private static IReadOnlyList<JsonElement> Cases(string list)
    {
        using JsonDocument read = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot.Folder, "spec-tests", "clip-places", "cases.json")));
        return [.. read.RootElement.GetProperty(list).EnumerateArray().Select(c => c.Clone())];
    }
}
