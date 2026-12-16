using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// A fraction after a melody note (<c>c4:1/8</c>) is a note value since AMPLE 2; an ample 1 song reads it as one beat, as 0.1.32 did, and its migration writes
/// <c>melody-lengths ample-legacy-v0.1.32</c> (the second upgrade step after the drum kit).
/// </summary>
public sealed class MelodyLengthsVersionTests
{
    private const string Melody = "c4:1/8 d4:1/2 r:3/8 e4:1/4 f4:2";

    private static string Song(int version, string melody, string extra = "") =>
        $"composition \"m\" {{ ample {version}{(version >= 3 ? "  takes 16" : "")}  tempo 120  master-seed 1 }}\n\nmidi-clip clip at 1 for 2 {{\n{extra}  melody \"{melody}\"\n}}\n";

    private static async Task<byte[]> Notes(string song)
    {
        BlockNode block = AmpleVersions.ForBuild(EngineRig.Parse(song)).Blocks.Single(b => b.Name == "clip");
        IBlockRenderer renderer = BuiltInRenderers.All.First(r => r.BlockType == "midi-clip");
        RenderRequest request = new(block, EngineRig.Spec.Templates["midi-clip"], 44100, 88200, 1, 2,
            new HashSet<int> { 1, 2 }, new Dictionary<string, byte[]>(), 7, Path.GetTempPath());
        IReadOnlyList<RenderOutput> outputs = await renderer.RenderAsync(request, CancellationToken.None);
        return outputs.First(o => o.Role == "notes").Data;
    }

    [Fact]
    public async Task An_ample_1_clip_plays_a_fraction_as_one_beat_as_0_1_32_did_and_as_its_migration()
    {
        byte[] played = await Notes(Song(1, Melody));
        Assert.Equal(await Notes(Song(2, "c4:1 d4:1 r:1 e4:1 f4:2")), played);   // the 0.1.32 reading: every fraction one beat
        string migrated = AmpleMigration.Plan(Song(1, Melody), EngineRig.Spec).Text;
        Assert.Equal(Song(AmpleVersions.Current, Melody, "  melody-lengths ample-legacy-v0.1.32\n"), migrated);
        Assert.Equal(played, await Notes(migrated));
        Assert.NotEqual(played, await Notes(Song(2, Melody)));   // ample 2 reads the note values
    }

    [Fact]
    public void A_melody_whose_fractions_are_one_beat_either_way_is_left_as_it_is()
    {
        string song = Song(1, "c4:1/4 d4:2/8 e4:2");
        Assert.DoesNotContain(EngineRig.Parse(song).Diagnostics, d => d.Code == "AMP1133" && d.Message.Contains("read differently", StringComparison.Ordinal));
        Assert.Equal(song.Replace("ample 1", "ample 2", StringComparison.Ordinal), AmpleMigration.Plan(song, EngineRig.Spec, to: 2).Text);
    }

    [Fact]
    public void The_check_reads_the_clip_of_an_ample_1_song_as_the_build_does()
    {
        // the length of a clip without bars comes from its melody: 5 beats in ample 1, 0.5 + 2 + 1.5 + 1 + 2 = 7 in ample 2 (both 2 bars of 4/4)
        // the flow has an entry for a clip with notes: a second clip reads the melody clip through a pipeline
        const string reader = "\nmidi-clip use at 1 for 2 {\n  notes clip.notes |> repeat(1)\n}\n";
        AmpleDocument old = EngineRig.Parse(Song(1, "c4:1/2 d4:1/2 e4:1/2") + reader);
        AmpleDocument now = EngineRig.Parse(Song(2, "c4:1/2 d4:1/2 e4:1/2") + reader);
        string tempo = "120";
        FlowEntry oldClip = NoteFlow.Analyze(old.Blocks, tempo, 10_000, null, version: 1)["use"];
        FlowEntry newClip = NoteFlow.Analyze(now.Blocks, tempo, 10_000, null, version: 2)["use"];
        Assert.Equal("1:0:1:60:96 1:1:1:62:96 1:2:1:64:96", Compact(oldClip));
        Assert.Equal("1:0:2:60:96 1:2:2:62:96 2:0:2:64:96", Compact(newClip));
    }

    private static string Compact(FlowEntry entry) => entry.Result.Notes ?? string.Empty;
}
