using System.Text;
using Ample.Audio.Engine;
using Ample.Audio.Live;
using Ample.Audio.Streaming;
using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>The keys of a drum-voice block: every voice has one, no key is silent, a key that had a voice keeps it, and the build says which notes no voice plays.</summary>
public sealed class DrumKeysTests
{
    private const string Own = "  voice tick { preset 808-rim }\n  voice blip { preset chip-snare }\n  voice knock { preset 808-tom }\n";

    private static readonly Dictionary<int, string> NoMap = [];

    private static AmpleDocument Song(string body, int version = 4) =>
        EngineRig.Parse($"composition \"keys\" {{ ample {version}  tempo 120  master-seed 7 }}\n\ndrum-voice beat at 1 for 1 {{\n{body}}}\nmaster out {{\n  from beat.audio -> audio\n}}\n");

    private static LiveKit KitOf(AmpleDocument doc)
    {
        BlockNode block = doc.Blocks.Single(b => b.Name == "beat");
        (int rate, int perBar) = BuildEngine.Clock(doc);
        StreamTiming timing = new(1, perBar, rate, rate, 4, AmpleVersions.Of(doc.Project), false, false);
        return LiveKitMaker.Of(block, EngineRig.Spec.Templates["drum-voice"], timing, BuildEngine.RenderSeed(doc, block), ".", DrumKitSources.VoiceBlocks(doc.Blocks))!;
    }

    // Pins: a block with tick, blip and knock was silent on every key, and a voice the pattern does not play was not in the kit at all
    [Theory]
    [InlineData("  pattern tick:x...x...x...x... blip:..x...x...x...x. knock:....x.......x...\n")]
    [InlineData("  pattern tick:x...x...x...x...\n")]
    public void Every_voice_with_a_name_of_its_own_has_a_key(string pattern)
    {
        using LiveKit kit = KitOf(Song(Own + pattern));
        Assert.Equal(["tick", "blip", "knock"], Enumerable.Range(36, 3).Select(kit.VoiceAt));
        Assert.Equal(["tick", "blip", "knock", "tick"], Enumerable.Range(60, 4).Select(kit.VoiceAt));
        Assert.All(Enumerable.Range(0, 128), p => Assert.NotNull(kit.VoiceAt(p)));
    }

    [Fact]
    public void A_kick_stays_on_its_keys_beside_a_voice_with_a_name_of_its_own()
    {
        using LiveKit kit = KitOf(Song("  voice tick { preset 808-rim }\n  voice kick { preset 808-kick }\n  pattern tick:x...x...x...x... kick:x.......x.......\n"));
        Assert.Equal(["kick", "kick", "tick"], Enumerable.Range(35, 3).Select(kit.VoiceAt));
    }

    [Fact]
    public void One_voice_plays_on_every_key_and_two_take_turns()
    {
        Assert.All(DrumKeys.Of(["hat"], NoMap).Names, n => Assert.Equal("hat", n));
        IReadOnlyList<string?> two = DrumKeys.Of(["clap", "snare"], NoMap).Names;
        Assert.Equal(["snare", "clap", "snare"], Enumerable.Range(38, 3).Select(p => two[p]));
        Assert.Equal(["clap", "snare", "clap", "snare"], Enumerable.Range(60, 4).Select(p => two[p]));
        Assert.DoesNotContain(null, two);
    }

    [Fact]
    public void A_key_of_the_map_is_left_as_it_is_written_and_a_voice_without_a_key_is_named()
    {
        DrumKeys mapped = DrumKeys.Of(["tick", "knock"], new Dictionary<int, string> { [36] = "knock", [37] = "crash" });
        Assert.Equal(("knock", null, "tick"), (mapped.Names[36], mapped.Names[37], mapped.Names[38]));   // 37 names a voice that is not there
        string[] full = ["kick", "snare", "rim", "clap", "tom-low", "tom", "tom-hi", "open", "crash", "ride", "hat"];
        Assert.Empty(DrumKeys.Of(full, NoMap).Unreached);
        Assert.Equal(["tick", "knock"], DrumKeys.Of([.. full, "tick", "knock"], NoMap).Unreached);
    }

    // The keys as they were before every key was filled, written out a second time on purpose. The kit was made from the lanes of the pattern, then from the names of General MIDI,
    // and the first voice of the kind of drum answered: the order of the pattern decided, not the order the voices are written in.
    private static string?[] Before(IReadOnlyList<string> written, string pattern, IReadOnlyDictionary<int, string> map)
    {
        static bool Known(string name) => DrumKits.Classify(name) != "hat" || name.Contains("hat", StringComparison.Ordinal) || name.StartsWith("hh", StringComparison.Ordinal);
        IEnumerable<string> lanes = System.Text.RegularExpressions.Regex.Matches(pattern, @"(?<![\w-])([A-Za-z][\w-]*):").Select(m => m.Groups[1].Value.ToLowerInvariant());
        List<string> made = [.. lanes.Concat(Enumerable.Range(0, 128).Select(DrumNoteMap.Gm)).Distinct().Where(written.Contains)];
        return [.. Enumerable.Range(0, 128).Select(pitch =>
        {
            string name = DrumNoteMap.VoiceOf(pitch, map);
            return made.Find(v => v == name) ?? made.Find(v => v == DrumKits.Classify(name)) ?? made.Find(v => DrumKits.Classify(v) == DrumKits.Classify(name) && Known(v));
        })];
    }

    private static int SameKeys(string where, AmpleDocument doc)
    {
        int blocks = 0;
        IReadOnlyDictionary<string, BlockNode> kits = DrumKitSources.VoiceBlocks(doc.Blocks);
        foreach (BlockNode block in doc.Blocks.Where(b => b.Type == "drum-voice"))
        {
            if (DrumKeys.OfBlock(block, null, kits) is not { } keys || !DrumNoteMap.TryParse(DrumKeys.MapText(block), out IReadOnlyDictionary<int, string> map, out _)) continue;
            string pattern = string.Join(' ', block.Parameters.Where(p => p.Name is "pattern" or "patterns").Select(p => p.Value));
            string?[] before = Before(DrumKeys.VoicesOf(block, null, kits), pattern, map);
            for (int p = 0; p < 128; p++) if (before[p] is { } had) Assert.True(had == keys.Names[p], $"{where}: {block.Name}, key {p}: {had} is now {keys.Names[p]}");
            blocks++;
        }

        return blocks;
    }

    // Pins: snare-b was on 38, since the pattern plays it, and snare-a took the key because it is written first
    [Theory]
    [InlineData("snare-a snare-b", "snare-b:x...x...", 38, "snare-b")]
    [InlineData("snare-a snare-b", "snare-a:x...x...", 38, "snare-a")]
    [InlineData("tom-one kick-two kick-one", "kick-one:x... kick-two:..x.", 36, "kick-one")]
    [InlineData("hat-soft hh", "hh:x.x. hat-soft:.x.x", 42, "hh")]
    public void The_voice_of_a_kind_that_the_pattern_names_first_keeps_the_key(string voices, string pattern, int key, string expected)
    {
        AmpleDocument doc = Song(string.Concat(voices.Split(' ').Select(v => $"  voice {v} {{ preset 808-rim }}\n")) + $"  pattern {pattern}\n");
        Assert.Equal(1, SameKeys("two of a kind", doc));
        using LiveKit kit = KitOf(doc);
        Assert.Equal(expected, kit.VoiceAt(key));
        Assert.Equal(expected, DrumKeys.OfBlock(doc.Blocks.Single(b => b.Name == "beat"), null, null)!.Names[key]);   // the screen says the same
    }

    [Fact]
    public void Every_key_that_had_a_voice_keeps_it_in_the_examples_of_the_repository_and_the_built_in_kits()
    {
        int blocks = DrumKits.VoiceKits.Sum(kit => SameKeys(kit, Song($"  kit {kit}\n")));
        Assert.Equal(DrumKits.VoiceKits.Count, blocks);
        // no song of the repository has a drum-voice block: they stand in the documents, between fences
        string[] folders = ["docs", "docs-site/content"];
        foreach (string folder in folders.Select(f => Path.Combine(global::Ample.Testing.RepoRoot.Folder, f)))
        {
            foreach (string file in Directory.EnumerateFiles(folder, "*.md", SearchOption.AllDirectories))
            {
                string[] parts = File.ReadAllText(file).ReplaceLineEndings("\n").Split("```");
                foreach (string example in parts.Where((p, i) => i % 2 == 1 && p.Contains("drum-voice ", StringComparison.Ordinal)))
                {
                    blocks += SameKeys(file, EngineRig.Parse(example[(example.IndexOf('\n', StringComparison.Ordinal) + 1)..]));
                }
            }
        }

        Assert.True(blocks > DrumKits.VoiceKits.Count, "no example with a drum-voice block was read");
    }

    private static async Task<string> WarningsOf(string body, int version, params int[] pitches)
    {
        BlockNode block = Song(body, version).Blocks.Single(b => b.Name == "beat");
        string notes = "{\"notes\":[" + string.Join(',', pitches.Select(p => $"{{\"bar\":1,\"beat\":0,\"beats\":0.5,\"pitch\":{p},\"velocity\":100}}")) + "]}";
        RenderRequest request = new(block, EngineRig.Spec.Templates["drum-voice"], 16000, 32000, 1, 1, new HashSet<int> { 1 },
            new Dictionary<string, byte[]> { ["notes"] = Encoding.UTF8.GetBytes(notes) }, 1, Path.GetTempPath())
        { AmpleVersion = version };
        IReadOnlyList<RenderOutput> made = await new DrumVoiceRenderer().RenderAsync(request, CancellationToken.None);
        return string.Concat(made.Where(o => o.Role == "warnings").Select(o => Encoding.UTF8.GetString(o.Data)));
    }

    [Fact]
    public async Task The_build_names_the_notes_that_no_voice_plays_from_ample_4_on()
    {
        string said = await WarningsOf(Own, 4, 38, 36, 36);
        Assert.StartsWith("AMP5355: beat has no voice for the notes 36 (kick), 38 (snare): silent.", said, StringComparison.Ordinal);
        Assert.DoesNotContain("AMP5355", await WarningsOf(Own + "  map \"36=tick; 38=knock\"\n", 4, 38, 36), StringComparison.Ordinal);
        Assert.DoesNotContain("AMP5355", await WarningsOf(Own, 3, 38, 36), StringComparison.Ordinal);
    }

    // strict makes the warnings of the check errors; this one comes from the render, so a strict song still builds and keeps it in the take
    [Fact]
    public async Task A_strict_song_builds_with_notes_that_no_voice_plays()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse("composition \"keys\" { ample 4  tempo 120  master-seed 7  strict on }\nmidi-clip riff at 1 for 1 {\n  notes 1:0:1:36:100 1:1:1:38:100\n}\n"
            + "drum-voice beat at 1 for 1 {\n" + Own + "  from riff.notes -> notes\n}\nmaster out {\n  from beat.audio -> audio\n}\n");
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Assert.All(report.Blocks, b => Assert.Equal("rendered", b.Status));
        Ample.Storage.Takes.TakeRecord take = rig.Bank.GetTake(report.Blocks.Single(b => b.Block == "beat").TakeId!);
        using StreamReader said = new(rig.Bank.OpenData(take.Data.Single(d => d.Role == "warnings").DataId));
        Assert.StartsWith("AMP5355: beat has no voice for the notes 36 (kick), 38 (snare): silent.", await said.ReadToEndAsync(), StringComparison.Ordinal);
    }
}
