using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// A limiter with <c>true-peak on</c> finds the peaks between the samples with a longer filter from ample 4 on (<see cref="TruePeakFilter"/>); an older song and a block with the word keep
/// theirs.
/// </summary>
[Trait("Category", "Engine")]
public sealed class TruePeakFilterTests
{
    private const string Keep = "  true-peak-filter ample-legacy-v0.3.2\n", On = "  detector { true-peak on  oversample 4 }\n";

    private static string Song(int ample, string lines) =>
        $"composition \"x\" {{ ample {ample}  tempo 136  master-seed 1 }}\ndrums beat at 1 for 2 {{\n  kit 909\n  pattern beat-B\n  humanize 0\n}}\n"
        + "eq bright {\n  high 12\n  from beat.audio -> audio\n}\nlimiter safe {\n  ceiling -1.5 dB\n" + lines + "  input { gain 12 dB }\n  from bright.audio -> audio\n}\n"
        + "master out {\n  tail off\n  limiter 0 dB\n  from safe.audio -> audio\n}\n";

    // the bytes of the master take, and its true peak in dB by a finer filter than the limiter has
    private static async Task<(string Hash, double Finer)> LimiterAsync(string song)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = Parser.Parse(song, EngineRig.Spec, new ParseOptions { ApplyNoteFlow = true });
        Assert.Empty(doc.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Code + " " + d.Message));
        BuildReport built = await rig.Engine.BuildAsync(doc);
        foreach (BlockResult bad in built.Blocks.Where(b => b.TakeId is null)) Assert.Fail($"{bad.Block}: {bad.Status} {bad.Message}");
        using Stream data = rig.Bank.OpenData(rig.Bank.GetTake(built.MasterTakeId!).Data[0].DataId);
        using MemoryStream bytes = new();
        await data.CopyToAsync(bytes);
        (float[] left, _, _, _) = FloatTake.Decode(bytes.ToArray());   // the limiter's own sound: the master is at 0 dB
        return (Convert.ToHexStringLower(SHA256.HashData(bytes.ToArray())), 20 * Math.Log10(TruePeak.Levels([.. left.Select(v => (double)v)], 8, 64).Max()));
    }

    [Theory]
    [InlineData(2, "5a80a96a47509d7d6131be9d5dc3553879a7f2484c44a876a00826cc6058d121")]
    [InlineData(3, "c212a9d353fef4fa4ec4083d6ca2284306f1207071500d699948678d9bdd68c2")]
    public async Task An_older_song_and_its_migration_sound_as_they_did(int ample, string made)
    {
        string song = Song(ample, On), migrated = AmpleMigration.Plan(song, EngineRig.Spec).Text;
        Assert.Contains(Keep.Trim(), migrated, StringComparison.Ordinal);
        (string before, double peak) = await LimiterAsync(song);
        // the file that the build before the longer filter wrote for this song on linux-x64; the maths of an older song belongs to the machine, so elsewhere
        // only the comparisons on one machine below count
        if (OperatingSystem.IsLinux() && RuntimeInformation.ProcessArchitecture == Architecture.X64) Assert.Equal(made, before);
        Assert.Equal(before, (await LimiterAsync(migrated)).Hash);
        (string now, double lower) = await LimiterAsync(AmpleMigration.Plan(song, EngineRig.Spec, newSound: _ => true).Text);
        Assert.NotEqual(before, now);
        Assert.True(lower < peak - 0.1, $"the longer filter holds the peaks no better: {lower} against {peak}");
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("  detector { true-peak off }\n", false)]
    [InlineData("  detector { link 50 % }\n", false)]
    [InlineData(On, true)]
    [InlineData("  detector { true-peak on   # peaks between the samples\n  }\n", true)]
    public void The_migration_writes_the_word_only_where_true_peaks_count(string lines, bool writes) =>
        Assert.Equal(writes, AmpleMigration.Plan(Song(3, lines), EngineRig.Spec).Text.Contains(TruePeakFilter.Parameter, StringComparison.Ordinal));

    // a module file that hands the value on: the text does not say "on", a song that uses it may
    [Fact]
    public void A_module_that_takes_the_value_as_a_parameter_keeps_its_sound()
    {
        const string module = "ample 3\nmodule loud version 1\nparam peaks off\ninput sound\noutput audio safe.audio\n\n"
            + "limiter safe {\n  ceiling -1.5 dB\n  detector { true-peak $peaks }\n  from sound -> audio\n}\n";
        BlockNode safe = Parser.Parse(module, EngineRig.Spec).Blocks.Single(b => b.Type == "limiter");
        Assert.True(TruePeakFilter.CountsTruePeaks(safe));
        // a module is not migrated: its own "ample 3" keeps the sound, also in a song of ample 4
        Assert.Throws<InvalidOperationException>(() => AmpleMigration.Plan(module, EngineRig.Spec));
        BlockNode built = AmpleVersions.UpgradeBlock(safe, 3);
        Assert.Contains(built.Parameters, p => Keep.Trim() == p.Name + " " + p.Value);
    }

    // the live limiter and master read the words of the block as the build does: without a word, with it, and with a comment behind it
    public static TheoryData<int, string, string, bool> LiveCases
    {
        get
        {
            TheoryData<int, string, string, bool> cases = [];
            foreach (int version in new[] { 1, 2, 3, 4 })
            {
                cases.Add(version, "limiter", "  ceiling -2 dB\n  detector { true-peak on }\n", false);
                cases.Add(version, "limiter", "  ceiling -2 dB\n  detector { true-peak on   # loud\n  }\n", false);
                cases.Add(version, "limiter", "  ceiling -2 dB\n  true-peak-filter ample-legacy-v0.3.2   # as it was\n  detector { true-peak on }\n", false);
                cases.Add(version, "master", "  tail off\n  limiter -2 dB\n  true-peak on   # loud\n", false);
                cases.Add(version, "limiter", "  ceiling -12 dB\n", true);
                cases.Add(version, "limiter", "  ceiling -12 dB\n  key-input ample-legacy-v0.3.2   # its own sound\n", true);
                cases.Add(version, "gate", "  threshold -20 dB\n", true);
                cases.Add(version, "gate", "  threshold -20 dB\n  key-input ample-legacy-v0.3.2   # its own sound\n", true);
            }

            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(LiveCases))]
    public async Task The_live_twin_reads_the_words_as_the_build_does(int version, string type, string lines, bool keyed)
    {
        const int frames = 88200;
        float[] x = [.. Enumerable.Range(0, frames).Select(i => MathF.Round((float)(0.9 * Math.Sin((Math.PI / 2 * i) + (Math.PI / 4)) * ((i / 9000) % 2 == 0 ? 1 : 0.03)) * 32768f) / 32768f)];
        float[] k = [.. Enumerable.Range(0, frames).Select(i => MathF.Round((float)(0.8 * Math.Sin(i * 0.05) * ((i / 6000) % 2)) * 32768f) / 32768f)];
        LiveTwinRig.Sound sound = keyed ? new(x, x, k, k) : new(x, x);
        string song = $"composition \"x\" {{ ample {version}  tempo 120  master-seed 7 }}\nvolume a {{\n}}\nvolume k {{\n}}\n{type} fx {{\n{lines}  from a.audio -> audio\n"
            + (keyed ? "  from k.audio -> key\n" : string.Empty) + "}\n";
        BlockNode block = AmpleVersions.ForBuild(Parser.Parse(song, EngineRig.Spec)).Blocks.Single(b => b.Name == "fx");
        Assert.DoesNotContain(block.Parameters.Concat(block.Sections.SelectMany(s => s.Parameters)), p => p.Value.Contains('#', StringComparison.Ordinal));
        LiveTwinRig.Place at = new(version, version >= 3, frames, 1);
        (float[] Left, float[] Right) built = await LiveTwinRig.BuildAsync(block, at, sound);
        IStreamingEffect twin = LiveTwinRig.Twin(block, at, sound)!;
        Assert.NotNull(twin);
        int total = frames + twin.LatencyFrames;
        float[] left = new float[total], right = new float[total];
        LiveTwinRig.Play(twin, at.Floats, sound, 0, total, [441, 777], left, right);
        Assert.InRange(LiveTwinRig.Worst(built, left, right, 0, twin.LatencyFrames), 0, 1e-6);
    }
}
