using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// In ample 2 the piano (built-in and from a sample set) plays a note tied over a bar line as one held note, on and off the grid; an ample 1 song strikes
/// every piece again, as 0.1.32 did, and its migration writes <c>ties restrike</c> where a tie can reach the piano (owner, 2026-12-07).
/// </summary>
public sealed class PianoTieTests
{
    private const int Rate = 8000, Bar = Rate * 2;

    private static object[] Pieces(double beat, bool tie = true) =>
        tie
            ? [new { bar = 1, beat, beats = 4 - beat, pitch = 60, velocity = 100 }, new { bar = 2, beat = 0.0, beats = 2.0, pitch = 60, velocity = 100, tie = true }]
            : [new { bar = 1, beat, beats = 4 - beat, pitch = 60, velocity = 100 }, new { bar = 2, beat = 0.0, beats = 2.0, pitch = 60, velocity = 100 }];

    private static RenderRequest Request(BlockNode block, object[] notes, int version, string root = "fixture") =>
        new(block, EngineRig.Spec.Templates["piano"], Rate, Bar, 1, 3, new HashSet<int> { 1, 2, 3 },
            new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["notes"] = JsonSerializer.SerializeToUtf8Bytes(new { notes }) }, 5, root)
        { AmpleVersion = version };

    private static BlockNode Piano(string? ties = null, string? set = null)
    {
        BlockNode block = new() { Type = "piano", Name = "keys" };
        if (set is not null) block.Parameters.Add(new Parameter("set", set, 0));
        if (ties is not null) block.Parameters.Add(new Parameter("ties", ties, 0));
        return block;
    }

    // a first piece on the grid (beat 2) and one off it (beat 0.0133: 26.6 frames, so it ends a frame before the bar line)
    [Theory]
    [InlineData(2.0)]
    [InlineData(0.0133)]
    public void The_built_in_piano_of_ample_2_holds_a_tied_note_and_ample_1_strikes_it_again(double beat)
    {
        List<ToneHit> two = BuiltInRenderers.ToneHitsOf(Request(Piano(), Pieces(beat), 2))!;
        ToneHit held = Assert.Single(two);
        Assert.InRange(held.Start + held.Total, Bar + (Bar / 2) - 2, Bar + (Bar / 2) + 2);   // up to the end of the second piece
        Assert.Equal(2, BuiltInRenderers.ToneHitsOf(Request(Piano(), Pieces(beat), 1))!.Count);
        Assert.Equal(2, BuiltInRenderers.ToneHitsOf(Request(Piano("restrike"), Pieces(beat), 2))!.Count);
        Assert.Single(BuiltInRenderers.ToneHitsOf(Request(Piano("join"), Pieces(beat), 1))!);
        Assert.Equal(2, BuiltInRenderers.ToneHitsOf(Request(Piano(), Pieces(beat, tie: false), 2))!.Count);   // no tie: two notes
    }

    [Theory]
    [InlineData(2.0, false)]
    [InlineData(0.0133, false)]
    [InlineData(2.0, true)]
    [InlineData(0.0133, true)]
    public void A_sample_set_piano_of_ample_2_holds_a_tied_note_and_ample_1_strikes_it_again(double beat, bool expressive)
    {
        string root = Directory.CreateTempSubdirectory("ample-piano-tie-").FullName;
        try
        {
            string set = Path.Combine(root, "samples", "keys");
            Directory.CreateDirectory(set);
            short[] tone = [.. Enumerable.Range(0, Bar * 2).Select(i => (short)(8000 * Math.Sin(i / 6.0)))];
            File.WriteAllBytes(Path.Combine(set, "c4.wav"), Wav.Encode(tone, Rate));
            object[] notes = expressive
                ? [new { bar = 1, beat, beats = 4 - beat, pitch = 60, velocity = 100, pan = 20 }, new { bar = 2, beat = 0.0, beats = 2.0, pitch = 60, velocity = 100, pan = 20, tie = true }]
                : Pieces(beat);
            int Hits(BlockNode block, int version)
            {
                SampledInstruments.HitSink sink = new(null);
                SampledInstruments.KeysInto(Request(block, notes, version, root), "samples/keys", sink);
                return sink.Hits.Count;
            }

            Assert.Equal(1, Hits(Piano(set: "samples/keys"), 2));
            Assert.Equal(2, Hits(Piano(set: "samples/keys"), 1));
            Assert.Equal(2, Hits(Piano("restrike", "samples/keys"), 2));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    // review of #2031 (P2): two channels play one pitch; a tied piece goes on with the note of its own channel (JS joinTiedNotes keys on both too)
    [Fact]
    public void A_tied_piece_goes_on_with_the_note_of_its_own_channel()
    {
        Assert.Equal([-1, -1, 0], TieJoin.Heads([(Bar / 2, Bar, 60, false, 0), (Bar * 3 / 4, Bar, 60, false, 1), (Bar, Bar + (Bar / 2), 60, true, 0)]));
        object[] notes =
        [
            new { bar = 1, beat = 2.0, beats = 2.0, pitch = 60, velocity = 100, channel = 0 },
            new { bar = 1, beat = 3.0, beats = 1.0, pitch = 60, velocity = 100, channel = 1 },
            new { bar = 2, beat = 0.0, beats = 2.0, pitch = 60, velocity = 100, channel = 0, tie = true },
        ];
        List<ToneHit> hits = BuiltInRenderers.ToneHitsOf(Request(Piano(), notes, 2))!;
        Assert.Equal(2, hits.Count);
        Assert.InRange(hits.Single(h => h.Start < Bar * 5 / 8).Start + hits.Single(h => h.Start < Bar * 5 / 8).Total, Bar + (Bar / 2) - 2, Bar + (Bar / 2) + 2);
    }

    // review of #2031 (P2): a piano from a module file of ample 2 in an ample 1 song keeps its version through ForBuild (the build asks with the song's version)
    [Fact]
    public void A_module_piano_of_ample_2_in_an_ample_1_song_holds_a_tied_note()
    {
        AmpleDocument doc = EngineRig.Parse(Song(1, "1:2:4:60:100"));
        BlockNode written = doc.Blocks.Single(b => b.Name == "keys");
        written.AmpleVersion = 2;
        BlockNode built = AmpleVersions.ForBuild(doc).Blocks.Single(b => b.Name == "keys");
        Assert.DoesNotContain(built.Parameters, p => p.Name == "ties");
        Assert.Equal(AmpleVersions.Current, AmpleVersions.OfBlock(built, 1));
        Assert.Single(BuiltInRenderers.ToneHitsOf(Request(built, Pieces(2), 1))!);
    }

    // the step to ample 3 writes math ample-legacy-v0.2.2 into the block (the old song keeps the platform maths, #2515); an added line goes right after the header,
    // so the line of the later step comes first
    private static readonly string LegacyMath = "  math " + MathReading.Legacy + "\n";

    private static string Song(int version, string notes, string extra = "") =>
        $"composition \"t\" {{ ample {version}{(version >= 3 ? "  takes 16" : "")}  tempo 120  master-seed 1 }}\n\nmidi-clip c {{\n  notes {notes}\n}}\n\n"
        + $"piano keys {{\n{extra}  from c.notes -> notes\n}}\n";

    [Fact]
    public void An_ample_1_piano_that_a_tie_can_reach_migrates_with_ties_restrike_and_plays_as_before()
    {
        const string crossing = "1:2:4:60:100", inside = "1:0:2:60:100";
        string migrated = AmpleMigration.Plan(Song(1, crossing), EngineRig.Spec).Text;
        Assert.Equal(Song(AmpleVersions.Current, crossing, LegacyMath + "  ties restrike\n"), migrated);
        Assert.Equal(Song(2, inside), AmpleMigration.Plan(Song(1, inside), EngineRig.Spec, to: 2).Text);   // no tie can reach it: no word
        const string marked = "\"1:0:4:60:100;tie=1 2:0:4:60:100;tie=1\"";   // pieces saved with their tie id
        Assert.Equal(Song(2, marked, "  ties restrike\n"), AmpleMigration.Plan(Song(1, marked), EngineRig.Spec, to: 2).Text);
        BlockNode old = AmpleVersions.ForBuild(EngineRig.Parse(Song(1, crossing))).Blocks.Single(b => b.Name == "keys");
        BlockNode after = AmpleVersions.ForBuild(EngineRig.Parse(migrated)).Blocks.Single(b => b.Name == "keys");
        Assert.Equal(2, BuiltInRenderers.ToneHitsOf(Request(old, Pieces(2), 1))!.Count);
        Assert.Equal(2, BuiltInRenderers.ToneHitsOf(Request(after, Pieces(2), 2))!.Count);
        Assert.Single(BuiltInRenderers.ToneHitsOf(Request(AmpleVersions.ForBuild(EngineRig.Parse(Song(2, crossing))).Blocks.Single(b => b.Name == "keys"), Pieces(2), 2))!);
    }
}
