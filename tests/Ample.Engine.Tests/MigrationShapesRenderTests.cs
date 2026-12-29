using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// Shapes of an ample 1 song that 0.1.32 builds (checked with the 0.1.32 release): the migration writes each of them, and the migrated song plays the same bytes.
/// A free text with a ";" whose grid the drum step rewrites, a parameter under another name, comments and CRLF line ends.
/// </summary>
public sealed class MigrationShapesRenderTests
{
    private const string Head = "composition \"c\" { ample 1  tempo 120  master-seed 7 }\n";
    private const string Master = "master master {\n  from d.audio -> audio\n}\n";

    public static TheoryData<string, string> Songs() => new()
    {
        { "a pattern with a ; after it", Head + "drums d at 1 for 2 {\n  pattern \"kick:x7..x...\"; kit 808\n}\n" + Master },
        { "a comment after a pattern", Head + "drums d at 1 for 2 {\n  pattern \"kick:x7..x...\"  # the beat\n}\n" + Master },
        { "a comment line", Head + "drums d at 1 for 2 {\n  # a comment line\n  pattern \"kick:x7..x...\"\n}\n" + Master },
        { "another name of rate", Head + "midi-clip m at 1 for 2 {\n  chords Am F\n}\narpeggiator a {\n  sync 1/12\n  from m.notes -> notes\n}\n"
            + "bass d at 1 for 2 {\n  from a.notes -> notes\n}\n" + Master },
        { "CRLF", (Head + "drums d at 1 for 2 {\n  pattern \"kick:x7..x...\"; kit 808\n}\n" + Master).Replace("\n", "\r\n", StringComparison.Ordinal) },
    };

    // a take another test already built is kept (cached); a failed or skipped block is not
    private static readonly string[] Built = ["rendered", "cached"];

    [Theory]
    [MemberData(nameof(Songs))]
    public async Task An_ample_1_song_migrates_and_plays_the_same_bytes(string shape, string old)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        BuildReport played = await rig.Engine.BuildAsync(EngineRig.Parse(old.Replace("\r\n", "\n", StringComparison.Ordinal)));
        Assert.All(played.Blocks, b => Assert.Contains(b.Status, Built));
        string migrated = AmpleMigration.Plan(old, EngineRig.Spec).Text;
        Assert.StartsWith($"composition \"c\" {{ {AmpleVersions.Stated}", migrated, StringComparison.Ordinal);
        BuildReport after = await rig.Engine.BuildAsync(EngineRig.Parse(migrated));
        Assert.All(after.Blocks, b => Assert.Contains(b.Status, Built));
        Assert.True(rig.MasterSha(played) == rig.MasterSha(after), shape);
    }

    private const string LongChords = "midi-clip m at 1 for 4 {\n  chords Am F\n  bars 4\n}\n";

    // C4 and E4 from beat 3 of bar 1 for four beats, so the build cuts them at the bar line and ties the second piece; tie-off.mid starts them
    // 6 ticks (1/80 beat) later, off the frame grid (the same files gave the same master in the 0.1.32 release as in both head builds)
    private static byte[] Midi(int start)
    {
        List<byte> track = [.. Vlq(start), 0x90, 60, 100, 0, 0x90, 64, 100, .. Vlq(1920), 0x80, 60, 0, 0, 0x80, 64, 0, 0, 0xff, 0x2f, 0];
        byte[] head = [0x4d, 0x54, 0x68, 0x64, 0, 0, 0, 6, 0, 0, 0, 1, 0x01, 0xe0, 0x4d, 0x54, 0x72, 0x6b, 0, 0, 0, (byte)track.Count];
        return [.. head, .. track];
    }

    private static byte[] Vlq(int value)
    {
        List<byte> bytes = [(byte)(value & 0x7f)];
        while ((value >>= 7) > 0) bytes.Insert(0, (byte)((value & 0x7f) | 0x80));
        return [.. bytes];
    }

    // the ways notes reach an instrument in a 0.1.32 song: a clip (its notes fit in a bar, AMP2012, so nothing is tied and no word is written),
    // a chord block over a clip, a MIDI file, an arpeggiator, humanize; the migration writes the old tie reading where a tie may come, and the
    // migrated song plays the same bytes. Where the last value is true, the song without the word plays other bytes: the word keeps the old sound
    public static TheoryData<string, string, string?, bool> TieSongs() => new()
    {
        { "chords over two bars into a synth", LongChords + "synth d at 1 for 4 {\n  from m.notes -> notes\n}\n", null, false },
        { "a chord block over a clip into a piano", LongChords + "chord c {\n  from m.notes -> notes\n}\n" + "piano d at 1 for 4 {\n  from c.notes -> notes\n}\n", null, false },
        { "a MIDI file tie into a piano", "midi m at 1 for 4 {\n  file \"tie.mid\"\n}\n" + "piano d at 1 for 4 {\n  from m.notes -> notes\n}\n", "ties restrike", true },
        { "a MIDI file tie off the grid into a piano", "midi m at 1 for 4 {\n  file \"tie-off.mid\"\n}\n" + "piano d at 1 for 4 {\n  from m.notes -> notes\n}\n", "ties restrike", true },
        { "a MIDI file tie off the grid into a synth", "midi m at 1 for 4 {\n  file \"tie-off.mid\"\n}\n" + "synth d at 1 for 4 {\n  from m.notes -> notes\n}\n", "ties ample-legacy-v0.1.32", true },
        { "a MIDI file tie on the grid into a synth", "midi m at 1 for 4 {\n  file \"tie.mid\"\n}\n" + "synth d at 1 for 4 {\n  from m.notes -> notes\n}\n", "ties ample-legacy-v0.1.32", false },
        { "an arpeggiator into a synth", LongChords + "arpeggiator a {\n  from m.notes -> notes\n}\n" + "synth d at 1 for 4 {\n  from a.notes -> notes\n}\n", "ties ample-legacy-v0.1.32", false },
        { "humanize into a piano", LongChords + "midi-humanize h {\n  from m.notes -> notes\n}\n" + "piano d at 1 for 4 {\n  from h.notes -> notes\n}\n", "ties restrike", false },
    };

    [Theory]
    [MemberData(nameof(TieSongs))]
    public async Task An_ample_1_song_with_tied_notes_migrates_with_the_old_tie_reading_and_plays_the_same_bytes(string shape, string body, string? ties, bool wordMatters)
    {
        foreach (string old in new[] { Head + body + Master, (Head + body + Master).Replace("\n", "\r\n", StringComparison.Ordinal) })
        {
            using EngineRig rig = await EngineRig.CreateAsync();
            rig.UseMiniGmPack();
            await File.WriteAllBytesAsync(Path.Combine(rig.ProjectRoot, "tie.mid"), Midi(960));
            await File.WriteAllBytesAsync(Path.Combine(rig.ProjectRoot, "tie-off.mid"), Midi(966));
            AmpleDocument read = EngineRig.Parse(old.Replace("\r\n", "\n", StringComparison.Ordinal));
            BuildReport played = await rig.Engine.BuildAsync(read);
            Assert.All(played.Blocks, b => Assert.Contains(b.Status, Built));
            // a branch where the instrument has no ties setting yet (synth and piano before the tie join of #2031) writes nothing and plays as before
            if (!EngineRig.Spec.Templates[read.Blocks.Single(b => b.Name == "d").Type].ParameterSpecs.ContainsKey("ties")) (ties, wordMatters) = (null, false);
            string migrated = AmpleMigration.Plan(old, EngineRig.Spec).Text.Replace("\r\n", "\n", StringComparison.Ordinal);
            if (ties is null) Assert.DoesNotContain("ties ", migrated, StringComparison.Ordinal);
            else Assert.Contains("  " + ties + "\n", migrated, StringComparison.Ordinal);
            BuildReport after = await rig.Engine.BuildAsync(EngineRig.Parse(migrated));
            Assert.All(after.Blocks, b => Assert.Contains(b.Status, Built));
            Assert.True(rig.MasterSha(played) == rig.MasterSha(after), shape);
            if (!wordMatters) continue;
            BuildReport joined = await rig.Engine.BuildAsync(EngineRig.Parse(migrated.Replace("  " + ties + "\n", string.Empty, StringComparison.Ordinal)));
            Assert.True(rig.MasterSha(joined) != rig.MasterSha(after), shape + ": the song without the word should join the tie");
        }
    }

    private const string Notes = "midi-clip c at 1 for 1 {\n  notes 1:0:1:60:100 1:2:1:64:100\n}\n";
    private const string Keys = "component koda.fx.keys version 1.0.0 current {\n  input notes: Notes\n  output audio: Audio\n  process {\n    emit notes\n      |> piano()\n"
        + "      |> compressor(ratio=40, threshold=-30dB)\n  }\n}\n";

    // the blocks a component of the song makes follow the version of the song: the migration writes their old words into the process
    [Theory]
    [InlineData("a component of the song", Keys + Notes + "koda.fx.keys d at 1 for 1 {\n  from c.notes -> notes\n}\n")]
    [InlineData("a block named default that draws nothing", "midi-clip default at 1 for 1 {\n  notes 1:0:1:60:100\n}\nsynth d at 1 for 1 {\n  from default.notes -> notes\n}\n")]
    public async Task A_song_that_is_expanded_or_renamed_migrates_and_plays_the_same_bytes(string shape, string body)
    {
        string old = Head + body + Master, migrated = AmpleMigration.Plan(old, EngineRig.Spec).Text;
        Assert.NotEqual(old, migrated);
        using EngineRig rig = await EngineRig.CreateAsync();
        using Ample.Engine.Modules.ModuleService modules = new(rig.ProjectRoot, (Ample.Storage.Library.Library?)null);
        BuildReport played = await rig.Engine.BuildAsync(modules.ParseExpanded(old, EngineRig.Spec));
        BuildReport after = await rig.Engine.BuildAsync(modules.ParseExpanded(migrated, EngineRig.Spec));
        Assert.All(played.Blocks.Concat(after.Blocks), b => Assert.Contains(b.Status, Built));
        Assert.True(rig.MasterSha(played) == rig.MasterSha(after), shape);
    }

    [Fact]
    public void A_block_the_migration_may_rename_draws_nothing_from_its_name() =>
        Assert.All(AmpleMigration.NameIsNoSeed, type =>
        {
            Assert.True(BuildEngine.IsSeedFree(type), type);
            Assert.Contains(type, EngineRig.Spec.Templates.Keys);
        });
}
