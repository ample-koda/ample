using System.Security.Cryptography;
using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The decimals of the volume and expression of a midi-clip as they sound (issue 3136): a gm and a midi-render play them from ample 4, an older song sounds as it did (0 dB),
/// and the migration keeps the sound or the number. The levels are worked out by hand: controller c is 40 * log10(127 / c) dB down.
/// </summary>
public sealed class ClipLevelsRenderTests
{
    private const string Keys = "  file font.sf2\n  program 5\n  level raw\n";

    private static async Task<EngineRig> RigAsync()
    {
        EngineRig rig = await EngineRig.CreateAsync();
        string root = global::Ample.Testing.RepoRoot.Find(AppContext.BaseDirectory)!;
        File.Copy(Path.Combine(root, "spec-tests", "sf2-twin", "fonts", "plain.sf2"), Path.Combine(rig.ProjectRoot, "font.sf2"));
        return rig;
    }

    private static string Song(int version, string type, string levels, string more = "") =>
        $"composition \"r\" {{ ample {version}  tempo 120  master-seed 7 }}\nmidi-clip tune at 1 for 2 {{\n  notes \"1:0:2:60:100 1:2:2:64:100 2:0:4:60:100\"\n{levels}}}\n"
        + $"{type} keys at 1 for 2 {{\n{(type is "gm" ? Keys : type is "midi-render" ? "  file font.sf2\n  program 5\n" : string.Empty)}  from tune.notes -> notes\n}}\n"
        + more + "master master {\n  from keys.audio -> audio\n}\n";

    private static async Task<(byte[] Sound, byte[] Notes, BuildReport Report)> Build(EngineRig rig, string song, string block = "keys")
    {
        BuildReport report = await rig.Engine.BuildAsync(EngineRig.Parse(song));
        Assert.All(report.Blocks, b => Assert.True(b.Status is "rendered" or "cached", $"{b.Block}: {b.Status} {b.Message}"));
        return (Data(rig, report, block, "audio"), Data(rig, report, "tune", "notes"), report);
    }

    private static byte[] Data(EngineRig rig, BuildReport report, string block, string role)
    {
        using Stream s = rig.Bank.OpenData(rig.Bank.GetTake(report.Blocks.Single(b => b.Block == block).TakeId!).Data.Single(d => d.Role == role).DataId);
        using MemoryStream m = new();
        s.CopyTo(m);
        return m.ToArray();
    }

    private static double Db(byte[] sound, byte[] reference) => 20 * Math.Log10(Rms(sound) / Rms(reference));

    private static double Rms(byte[] wav)
    {
        double sum = 0;
        if (FloatTake.Is(wav))
        {
            float[] left = FloatTake.Decode(wav).Left;
            foreach (float x in left) sum += (double)x * x;
            return Math.Sqrt(sum / left.Length);
        }

        short[] samples = ChannelAudio.Decode(wav).Buffer.Left;
        foreach (short x in samples) sum += x / 32768.0 * x / 32768.0;
        return Math.Sqrt(sum / samples.Length);
    }

    [Theory]
    [InlineData("gm")]
    [InlineData("midi-render")]
    [Trait("Speed", "Slow")]
    public async Task Ample_4_plays_the_written_decimal_and_the_older_versions_play_what_they_played(string type)
    {
        using EngineRig rig = await RigAsync();
        foreach (int version in new[] { 1, 2, 3 })
        {
            byte[] zero = (await Build(rig, Song(version, type, "  volume 0\n"))).Sound;
            foreach (string level in new[] { "volume -3.5", "expression -3.5", "volume -3.0", "volume -.5", "volume -3.5dB" })
            {
                Assert.Equal(zero, (await Build(rig, Song(version, type, $"  {level}\n"))).Sound);
            }
        }

        byte[] full = (await Build(rig, Song(4, type, "  volume 0\n"))).Sound, whole = (await Build(rig, Song(4, type, "  volume -3\n"))).Sound;
        double range = Db(whole, full) / -2.977;   // the font of this test turns its notes down a little less than the controller says: the scale of a whole number
        Assert.InRange(range, 0.95, 1.0);
        // controllers 104, 123 and 82: -3.471, -0.556 and -7.599 dB
        Assert.InRange(Db((await Build(rig, Song(4, type, "  volume -3.5\n"))).Sound, full) / range, -3.55, -3.40);
        Assert.InRange(Db((await Build(rig, Song(4, type, "  expression -.5\n"))).Sound, full) / range, -0.62, -0.50);
        Assert.InRange(Db((await Build(rig, Song(4, type, "  volume -7.6\n"))).Sound, full) / range, -7.75, -7.45);
        Assert.Equal(whole, (await Build(rig, Song(4, type, "  volume -3.0\n"))).Sound);
        // a curve with decimals that stands still is the number, and it stopped the build before
        Assert.Equal((await Build(rig, Song(4, type, "  volume -3.5\n"))).Sound, (await Build(rig, Song(4, type, "  volume auto(1:-3.5, 2:-3.5)\n"))).Sound);
        BuildReport refused = await rig.Engine.BuildAsync(EngineRig.Parse(Song(3, type, "  volume auto(1:-3.5, 2:-3.5)\n")));
        Assert.Contains("AMP5371", refused.Blocks.Single(b => b.Block == "keys").Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("piano")]
    [InlineData("synth")]
    [InlineData("modal")]
    [Trait("Speed", "Slow")]
    public async Task Another_instrument_sounds_the_same_with_both_words(string type)
    {
        using EngineRig rig = await RigAsync();
        byte[] full = (await Build(rig, Song(4, type, string.Empty))).Sound, soft = (await Build(rig, Song(4, type, "  volume -3.5\n"))).Sound;
        Assert.InRange(Db(soft, full), -3.51, -3.49);
        Assert.Equal(soft, (await Build(rig, Song(4, type, "  volume -3.5\n  level-decimals ample-legacy-v0.3.1\n"))).Sound);
    }

    [Theory]
    [InlineData("gm", "")]
    [InlineData("midi-render", "")]
    [InlineData("gm", "piano grand at 1 for 2 {\n  from tune.notes -> notes\n}\n")]
    [Trait("Speed", "Slow")]
    public async Task The_migration_keeps_the_sound_or_the_number(string type, string more)
    {
        using EngineRig rig = await RigAsync();
        foreach (int version in new[] { 1, 2, 3 })
        {
            string old = Song(version, type, "  volume -3.5\n  expression -1.5\n", more);
            string kept = AmpleMigration.Plan(old, EngineRig.Spec).Text;
            string written = AmpleMigration.Plan(old, EngineRig.Spec, newSound: b => b.Name == "tune").Text;
            byte[] before = (await Build(rig, old)).Sound;
            Assert.Equal(before, (await Build(rig, kept)).Sound);
            Assert.InRange(Db((await Build(rig, written)).Sound, before), -5.2, -4.6);   // -5 dB as written (controllers 104 and 116)
            if (more.Length > 0) Assert.Equal((await Build(rig, old, "grand")).Sound, (await Build(rig, kept, "grand")).Sound);
        }
    }

    // the notes a clip of ample 1, 2 and 3 made and the identity of its block, recorded on main before the change (12b425be3)
    [Theory]
    [InlineData("  volume -3.5\n", "42de8bf67188", "0b5f07265acf44bf", "96856d24c063bbb2")]
    [InlineData("  volume -3\n", "a2b7b0bf9745", "58f291c3166f1b40", "6db2a1f8684407e3")]
    [InlineData("  volume auto(1:-3, 2:-6)\n", "c94b2984155b", "1b4bcc271eaf63c1", "a8873f22d4ecd9c0")]
    [Trait("Speed", "Slow")]
    public async Task An_older_clip_keeps_its_notes_and_its_identity(string levels, string notes, string first, string identity)
    {
        using EngineRig rig = await RigAsync();
        foreach (int version in new[] { 1, 2, 3 })
        {
            string song = Song(version, "piano", levels);
            Assert.Equal(notes, Sha((await Build(rig, song)).Notes));
            Assert.Equal(version == 1 ? first : identity, Short(BuildEngine.Fingerprint(AmpleVersions.ForBuild(EngineRig.Parse(song)).Blocks.Single(b => b.Name == "tune"))));
        }

        // ample 4: the same for whole numbers (a project of its own, so the notes are made and not found)
        using EngineRig fresh = await RigAsync();
        bool same = !levels.Contains('.', StringComparison.Ordinal);
        string four = Song(4, "piano", levels);
        Assert.Equal(same, notes == Sha((await Build(fresh, four)).Notes));
        Assert.Equal(same, identity == Short(BuildEngine.Fingerprint(EngineRig.Parse(four).Blocks.Single(b => b.Name == "tune"))));
    }

    [Fact]
    public async Task The_plan_of_an_older_clip_does_not_know_the_line()
    {
        using EngineRig rig = await RigAsync();
        string Settings(BuildReport r) => rig.Bank.GetPlan(rig.Bank.GetTake(r.Blocks.Single(b => b.Block == "tune").TakeId!).PlanId).Plan.SettingsJson;
        Assert.DoesNotContain(ClipLevels.Parameter, Settings((await Build(rig, Song(3, "gm", "  volume -3.5\n"))).Report), StringComparison.Ordinal);
        Assert.DoesNotContain(ClipLevels.Parameter, Settings((await Build(rig, Song(4, "gm", "  volume -3\n"))).Report), StringComparison.Ordinal);
        Assert.Contains(ClipLevels.Parameter, Settings((await Build(rig, Song(4, "gm", "  volume -3.5\n"))).Report), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public async Task The_live_twin_of_a_gm_plays_the_level_of_its_take(int version)
    {
        using EngineRig rig = await RigAsync();
        string song = Song(version, "gm", "  volume -7.5\n");
        (byte[] sound, byte[] notes, _) = await Build(rig, song);
        BlockNode node = AmpleVersions.ForBuild(EngineRig.Parse(song)).Blocks.Single(b => b.Name == "keys");
        IStreamingInstrument twin = StreamingInstruments.Create(
            node, EngineRig.Spec.Templates["gm"], notes, Ample.Testing.TwinTimings.Sixteen(1, 88200, 44100, 44100), 2, 0, rig.ProjectRoot)!;
        int frames = (int)twin.LengthFrames;
        int[] played = new int[2 * frames];
        twin.Render(played, frames, 2);
        double sum = 0;
        for (int f = 0; f < frames; f++) sum += played[2 * f] / 32768.0 * played[2 * f] / 32768.0;
        Assert.InRange(20 * Math.Log10(Math.Sqrt(sum / frames) / Rms(sound)), -0.02, 0.02);
    }

    [Fact]
    public void The_migration_window_lists_the_clip_with_both_levels()
    {
        AmpleDocument doc = EngineRig.Parse(Song(3, "gm", "  volume -3.5\n"));
        (SoundChange change, SoundChangeHit hit) = Assert.Single(SoundChanges.Rows(doc, 4), r => r.Change.Key == "ClipLevels.ExactFrom");
        Assert.Equal(SoundChangeKind.Choice, change.Kind);
        Assert.Equal(("tune", 2, true), (hit.Block, hit.Line, hit.Certain));
        Assert.Equal("\"keys\" (gm) skipped volume -3.5 (line 4): 0 dB in ample 3, -3.5 dB as written, so 3.5 dB softer.", hit.Detail);
        Assert.DoesNotContain(SoundChanges.Rows(EngineRig.Parse(Song(3, "gm", "  volume -3\n")), 4), r => r.Change.Key == "ClipLevels.ExactFrom");
        Assert.DoesNotContain(SoundChanges.Rows(EngineRig.Parse(Song(3, "piano", "  volume -3.5\n")), 4), r => r.Change.Key == "ClipLevels.ExactFrom");
    }

    private static string Sha(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes))[..12];

    private static string Short(string fingerprint) => fingerprint["sha256:".Length..][..16];
}
