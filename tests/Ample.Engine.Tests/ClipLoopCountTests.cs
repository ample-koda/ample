using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Language;
using Ample.Testing;

namespace Ample.Core.Tests;

/// <summary>
/// <c>loop N</c> in a clip with a pipeline (<see cref="LoopCount"/>): N times from ample 4 on, N times N before it, and the word that keeps that. The cases are those of clip-loop.test.mjs.
/// </summary>
public sealed class ClipLoopCountTests
{
    private static List<JsonElement> Cases()
    {
        using JsonDocument read = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot.Folder, "spec-tests", "clip-loop", "cases.json")));
        return [.. read.RootElement.GetProperty("cases").EnumerateArray().Select(c => c.Clone())];
    }

    public static TheoryData<string> Names() => [.. Cases().Select(c => c.GetProperty("name").GetString()!)];

    private static string Song(int ample, string notes, string loop, int bars, string? word = null) =>
        $"composition \"t\" {{ ample {ample}  tempo 120  master-seed 7 }}\n\nmidi-clip one {{\n  notes {notes}\n}}\n\n"
        + $"midi-clip clip at 1 for {bars} {{\n  notes one.notes |> transpose(1)\n  loop {loop}\n{(word is null ? string.Empty : $"  loop-count {word}\n")}}}\n";

    // the block as a build reads it: the pipeline worked out, then the steps of the version
    private static BlockNode Built(string song)
    {
        AmpleDocument doc = Parser.Parse(song, EngineRig.Spec, new ParseOptions { ApplyNoteFlow = true });
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        return AmpleVersions.ForBuild(doc).Blocks.First(b => b.Name == "clip");
    }

    private static async Task<List<int>> Heard(string song, int bars)
    {
        RenderRequest request = new(Built(song), EngineRig.Spec.Templates["midi-clip"], 44100, 88200, 1, bars, Enumerable.Range(1, bars).ToHashSet(),
            new Dictionary<string, byte[]>(), 7, Path.GetTempPath());
        IReadOnlyList<RenderOutput> made = await BuiltInRenderers.All.First(r => r.BlockType == "midi-clip").RenderAsync(request, CancellationToken.None);
        using JsonDocument notes = JsonDocument.Parse(made.First(o => o.Role == "notes").Data);
        return [.. notes.RootElement.GetProperty("notes").EnumerateArray().Select(n => n.GetProperty("bar").GetInt32()).Order()];
    }

    [Theory]
    [MemberData(nameof(Names))]
    public async Task The_take_of_the_clip_plays_the_bars_of_the_case(string name)
    {
        JsonElement one = Cases().First(c => c.GetProperty("name").GetString() == name);
        string notes = string.Join(' ', one.GetProperty("notes").EnumerateArray().Select(b => $"{b.GetInt32()}:0:1:60:96"));
        string song = Song(one.GetProperty("ample").GetInt32(), notes, one.GetProperty("loop").GetString()!, one.GetProperty("bars").GetInt32(),
            one.TryGetProperty("word", out JsonElement word) ? word.GetString() : null);
        Assert.Equal(one.GetProperty("plays").EnumerateArray().Select(b => b.GetInt32()), await Heard(song, one.GetProperty("bars").GetInt32()));
    }

    [Fact]
    public async Task A_migrated_song_keeps_its_sound_and_the_new_sound_can_be_taken()
    {
        string old = Song(3, "1:0:1:60:96", "2", 8);
        BlockNode clip = EngineRig.Parse(old).Blocks.First(b => b.Name == "clip");
        BlockNode kept = LoopCount.KeepLegacy(clip);
        Assert.Equal(LoopCount.Legacy, kept.Parameters.Single(p => p.Name == LoopCount.Parameter).Value);
        Assert.Same(kept, LoopCount.KeepLegacy(kept));
        Assert.Equal(await Heard(old, 8), await Heard(Song(4, "1:0:1:60:96", "2", 8, LoopCount.Legacy), 8));
        Assert.Equal([1, 2], await Heard(Song(4, "1:0:1:60:96", "2", 8), 8));
    }

    [Fact]
    public void The_migration_names_the_clip_and_says_why_and_leaves_the_others_out()
    {
        Assert.Contains(AmpleVersions.Steps, s => s is { Key: "LoopCount.ExactFrom", Choice: true, From: 3 });
        (SoundChange change, SoundChangeHit hit) = Assert.Single(SoundChanges.Rows(EngineRig.Parse(Song(3, "1:0:1:60:96", "2", 8)), 4), r => r.Change.Key == "LoopCount.ExactFrom");
        Assert.Equal("clip", hit.Block);
        Assert.Contains("4 times", hit.Detail, StringComparison.Ordinal);
        Assert.Equal(SoundChangeKind.Choice, change.Kind);
        foreach (string same in new[] { Song(3, "1:0:1:60:96", "on", 8), Song(3, "1:0:1:60:96", "1", 8), Song(3, "1:0:1:60:96", "2", 8, "exact") })
        {
            Assert.DoesNotContain(SoundChanges.Rows(EngineRig.Parse(same), 4), r => r.Change.Key == "LoopCount.ExactFrom");
        }
    }

    [Fact]
    public void A_build_of_an_older_song_gets_no_new_word_so_its_takes_stay()
    {
        Assert.DoesNotContain(Built(Song(3, "1:0:1:60:96", "2", 8)).Parameters, p => p.Name == LoopCount.Parameter);
    }
}
