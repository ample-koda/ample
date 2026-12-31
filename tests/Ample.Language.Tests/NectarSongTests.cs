using System.Text.Json;
using Ample.Testing;

namespace Ample.Language.Tests;

/// <summary>The tables that the web and the Studio share for the Nectar work on clips and routing (spec-tests/nectar), and that a clip that is played again sounds as the first one.</summary>
public sealed class NectarSongTests
{
    private static readonly SongEditContext Context = new(Corpus.Spec, Parse, () => new ParseOptions());

    private const string Tune = "composition \"s\" { ample 4  tempo 120  master-seed 1 }\n\n"
        + "midi-clip riff at 1 for 4 {\n  notes 1:0:1:45:96 2:0:1:41:96 3:0:1:48:96 4:0:1:43:96\n}\n\n"
        + "synth bass at 1 for 4 {\n  from riff.notes -> notes\n}\n\n"
        + "mixer console {\n  inputs 2\n  from bass.audio -> audio1\n}\n\nmaster out {\n  from console.audio -> audio\n}\n";

    [Fact]
    public void The_mixers_that_lead_to_the_master_come_in_the_order_of_the_table()
    {
        foreach (JsonElement one in Table("route-targets.json"))
        {
            List<string[]> cables = [.. one.GetProperty("cables").EnumerateArray().Select(Pair)];
            Dictionary<string, int> inputs = [];
            List<string> lines = ["composition \"s\" { ample 4  tempo 120  master-seed 1 }"];
            foreach (string[] block in one.GetProperty("blocks").EnumerateArray().Select(Pair))
            {
                lines.Add($"{block[1]} {block[0]} {{");
                foreach (string[] cable in cables.Where(c => c[1] == block[0]))
                {
                    inputs[block[0]] = inputs.GetValueOrDefault(block[0]) + 1;
                    lines.Add($"  from {cable[0]}.audio -> audio{(block[1] is "mixer" or "bus" ? inputs[block[0]].ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty)}");
                }

                lines.Add("}");
            }

            string[] wanted = [.. one.GetProperty("targets").EnumerateArray().Select(t => t.GetString()!)];
            Assert.Equal((Name(one), string.Join(' ', wanted)), (Name(one), string.Join(' ', RouteEdits.Targets(Parse(string.Join('\n', lines) + "\n")).Select(b => b.Name))));
        }
    }

    [Fact]
    public void A_sound_lands_on_the_track_of_the_table_and_can_be_put_on_another()
    {
        foreach (JsonElement one in Table("route-tracks.json"))
        {
            List<string> lines = ["composition \"s\" { ample 4  tempo 120  master-seed 1 }"];
            foreach (string[] block in one.GetProperty("blocks").EnumerateArray().Select(Pair))
            {
                lines.Add($"{block[1]} {block[0]} {{");
                lines.AddRange(one.GetProperty("cables").EnumerateArray().Select(Pair).Where(c => c[1] == block[0]).Select(c => $"  from {c[0]}.audio -> {c[2]}"));
                lines.Add("}");
            }

            string song = string.Join('\n', lines) + "\n";
            foreach (JsonProperty track in one.GetProperty("tracks").EnumerateObject())
            {
                (string, int)? wanted = track.Value.ValueKind == JsonValueKind.Null ? null : (track.Value[0].GetString()!, track.Value[1].GetInt32() - 1);
                Assert.Equal((Name(one), track.Name, wanted), (Name(one), track.Name, RouteEdits.TrackOf(Parse(song), Corpus.Spec, track.Name)));
                bool master = one.TryGetProperty("master", out JsonElement straight) && straight.EnumerateArray().Any(b => b.GetString() == track.Name);
                Assert.Equal((Name(one), track.Name, master), (Name(one), track.Name, RouteEdits.GoesToMaster(Parse(song), Corpus.Spec, track.Name)));
            }
        }

        AmpleDocument Moved(string text, bool off, int? to)
        {
            SongEditResult made = RouteEdits.Track(text, Context, "bass", off, to);
            Assert.True(made.Ok, made.Error);
            return Parse(made.Text!);
        }

        Assert.Equal(("console", 1), RouteEdits.TrackOf(Moved(Tune, false, 1), Corpus.Spec, "bass"));
        Assert.Equal(("console", 1), RouteEdits.TrackOf(Moved(Tune, false, null), Corpus.Spec, "bass"));   // the first free one
        Assert.Null(RouteEdits.TrackOf(Moved(Tune, true, null), Corpus.Spec, "bass"));
        string loose = RouteEdits.Track(Tune, Context, "bass", true, null).Text!;
        Assert.Equal(("console", 3), RouteEdits.TrackOf(Moved(loose, false, 3), Corpus.Spec, "bass"));
    }

    [Fact]
    public void A_clip_without_notes_is_said_as_in_the_table_and_the_sentence_is_read_back()
    {
        foreach (JsonElement one in Table("silent-clips.json"))
        {
            string song = string.Join('\n', one.GetProperty("song").EnumerateArray().Select(l => l.GetString()));
            string[] said = [.. Parse(song).Diagnostics.Where(d => d.Code == "L015").Select(d => d.Message)];
            Assert.Equal((Name(one), Join(one.GetProperty("messages").EnumerateArray().Select(m => m.GetString()!))), (Name(one), Join(said)));
            string[] read = [.. said.Select(m => ClipSilence.Read(m)!.Value).Select(r => $"{r.Block}@{r.At}: {r.Why}")];
            Assert.Equal(Join(one.GetProperty("clips").EnumerateObject().Select(c => $"{c.Name}: {c.Value.GetString()}")), Join(read));
        }

        Assert.Null(ClipSilence.Read("something else"));
    }

    [Fact]
    public void A_second_part_alone_is_silent_and_a_clip_that_is_played_again_has_the_notes_of_the_first()
    {
        string part = ClipEdits.Add(Tune, Context, "bass", 15, 4).Text!;
        Assert.Single(Parse(part).Diagnostics, d => d.Code == "L015");   // what the owner saw: a clip on the screen and nothing to hear
        string again = ClipRepeats.Repeat(Tune, Context, "bass", 15, 4).Text!;
        AmpleDocument doc = Parse(again);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error || d.Code == "L015");
        List<(int Bar, int Pitch)> notes = [.. NotesOf(doc, "riff")];
        Assert.Equal([45, 41, 48, 43], notes.Where(n => n.Bar is >= 15 and <= 18).OrderBy(n => n.Bar).Select(n => n.Pitch));
        Assert.Equal(8, notes.Count);
        Assert.Equal(Tune.Split("synth bass", StringSplitOptions.None)[0].Split('\n')[0], again.Split('\n')[0]);   // the line of the song is untouched
    }

    [Fact]
    public void A_repeat_of_shared_notes_leaves_the_other_instrument_as_it_was()
    {
        string shared = Tune.Replace("mixer console {", "synth other at 1 for 4 {\n  from riff.notes -> notes\n}\n\nmixer console {", StringComparison.Ordinal);
        SongEditResult made = ClipRepeats.Repeat(shared, Context, "bass", 9, 4);
        Assert.True(made.Ok, made.Error);
        AmpleDocument doc = Parse(made.Text!);
        BlockNode other = doc.Blocks.First(b => b.Name == "other");
        string plays = other.Froms.First().Block;
        Assert.Equal(4, NotesOf(doc, plays).Count(n => n.Bar <= 4));
        Assert.Equal([(1, 4)], other.Parts.Select(p => (p.At, p.Length)));   // it plays the bars it played, with the notes it had
    }

    [Fact]
    public void The_word_takes_the_notes_along_when_a_clip_moves_gets_longer_or_goes()
    {
        string again = ClipRepeats.Repeat(Tune, Context, "bass", 15, 4, restart: true).Text!;
        string Placed(string text, string block) => string.Join(", ", Parse(text).Blocks.First(b => b.Name == block).Parts.Select(p => $"{p.At} for {p.Length}"));
        string Parts(string text, params Part[] parts) => Edits.Apply(text, Edits.SetParts(Parse(text), "bass", parts).Edits);
        Assert.Equal("1 for 4, 15 for 4", Placed(again, "riff"));
        Assert.DoesNotContain(Parse(again).Diagnostics, d => d.Code is "L015" or "AMP2264" || d.Severity == Severity.Error);
        string moved = Parts(again, new Part(1, 4, string.Empty), new Part(20, 4, string.Empty));
        Assert.Equal("1 for 4, 20 for 4", Placed(moved, "riff"));
        Assert.DoesNotContain(Parse(moved).Diagnostics, d => d.Code == "L015");
        Assert.Equal("1 for 4", Placed(Parts(again, new Part(1, 4, string.Empty)), "riff"));
        Assert.Equal("5 for 4, 15 for 4", Placed(Parts(again, new Part(5, 4, string.Empty), new Part(15, 4, string.Empty)), "riff"));
        // a clip that is split goes on inside itself
        Assert.Equal("1 for 4, 15 for 4", Placed(Parts(again, new Part(1, 4, string.Empty), new Part(15, 2, string.Empty), new Part(17, 2, string.Empty)), "riff"));
    }

    [Fact]
    public void The_word_is_not_written_where_another_instrument_would_hear_it_and_the_summary_says_why()
    {
        string shared = Tune.Replace("mixer console {", "synth other at 1 for 20 {\n  from riff.notes -> notes\n}\n\nmixer console {", StringComparison.Ordinal);
        SongEditResult made = ClipRepeats.Repeat(shared, Context, "bass", 15, 4, restart: true);
        Assert.True(made.Ok, made.Error);
        Assert.DoesNotContain("placements restart", made.Text, StringComparison.Ordinal);
        Assert.Contains("other would play the notes there too.", made.Summary, StringComparison.Ordinal);
        string going = ClipEdits.Add(Tune, Context, "bass", 5, 2).Text!;
        Assert.Contains("go on in the notes of riff", ClipRepeats.Repeat(going, Context, "bass", 15, 4, restart: true).Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void A_clip_that_is_made_unique_has_the_same_notes_and_leaves_no_error()
    {
        string again = ClipRepeats.Repeat(Tune, Context, "bass", 15, 4, restart: true).Text!;
        SongEditResult made = ClipRepeats.Unique(again, Context, "bass", 1);
        Assert.True(made.Ok, made.Error);
        AmpleDocument doc = Parse(made.Text!);
        Assert.Equal(NotesOf(doc, "riff"), NotesOf(doc, "riff-own"));
        Assert.Equal([(15, 4)], doc.Blocks.First(b => b.Name == "bass-own").Parts.Select(p => (p.At, p.Length)));
        Assert.DoesNotContain(doc.Diagnostics, d => d.Code is "L015" or "L007" || d.Severity == Severity.Error);
    }

    [Fact]
    public void A_new_rack_has_no_steps_is_connected_and_leaves_no_error()
    {
        SongEditResult made = EmbeddedSequence.NewRack(Tune, Context, new RackPlan(Bars: 4));
        Assert.True(made.Ok, made.Error);
        AmpleDocument doc = Parse(made.Text!);
        BlockNode rack = doc.Blocks.First(b => b.Name == made.Selection!.Names[0]);
        Assert.DoesNotContain('x', rack.Parameters.First(p => p.Name == "pattern").Value.Split(' ').SelectMany(v => v.Split(':')[1]));
        Assert.Contains(doc.Blocks.First(b => b.Name == "console").Froms, f => f.Block == rack.Name);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error || d.Code == "L007");
    }

    private static IEnumerable<(int Bar, int Pitch)> NotesOf(AmpleDocument doc, string clip)
    {
        string text = doc.Blocks.First(b => b.Name == clip).Parameters.First(p => p.Name == "notes").Value.Trim('"');
        Assert.True(StructuredMidiNotes.TryParse(text, StructuredMidiNotes.MicrobeatsPerBeat, out IReadOnlyList<StructuredMidiNote> notes,
            ClipBars.Of(doc.Project, doc.Blocks.First(b => b.Name == clip))), text);
        return notes.Select(n => (n.Bar, (int)n.Pitch));
    }

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Corpus.Spec);

    private static string Join(IEnumerable<string> lines) => string.Join('\n', lines);

    private static string Name(JsonElement one) => one.GetProperty("name").GetString()!;

    private static string[] Pair(JsonElement two) => [.. two.EnumerateArray().Select(t => t.GetString()!)];

    private static IReadOnlyList<JsonElement> Table(string file)
    {
        using JsonDocument read = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot.Folder, "spec-tests", "nectar", file)));
        return [.. read.RootElement.GetProperty("cases").EnumerateArray().Select(c => c.Clone())];
    }
}
