using Ample.Audio.Engine;
using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// import-audio reads its offset in beats too and its crossfade in beats and bars (ImportAudio, AudioCut.SamplesOf). Such a value builds in ample 2, the migration keeps it,
/// and it plays what the same time in seconds plays (at 240 bpm a beat is 0.25 s and a bar is 1 s), as it did before AMP2113 came.
/// </summary>
public sealed class ImportAudioUnitRenderTests
{
    private static string Song(int version, string line) =>
        $"composition \"u\" {{ ample {version}  tempo 240  master-seed 7 }}\n" +
        $"import-audio clip at 1 for 4 {{\n  file samples/s.wav\n  loop on\n  {line}\n}}\nmaster master {{\n  from clip.audio -> audio\n}}\n";

    public static TheoryData<string, string, string> Lines() => new()
    {
        { "offset 2 beats", "offset 0.5", "offset 2" },
        { "offset 1 beat", "offset 0.25", "offset 1" },
        { "crossfade 1 bar", "crossfade 1", "crossfade 0.1" },
        { "crossfade 2 beats", "crossfade 0.5", "crossfade 0.1" },
    };

    private static readonly string[] Built = ["rendered", "cached"];

    [Theory]
    [MemberData(nameof(Lines))]
    public async Task Beats_and_bars_build_in_ample_2_survive_the_migration_and_play_their_time(string line, string seconds, string other)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        Directory.CreateDirectory(Path.Combine(rig.ProjectRoot, "samples"));
        short[] ramp = [.. Enumerable.Range(0, 44100 * 5 / 2).Select(i => (short)((i * 37 % 16000) - 8000))];
        await File.WriteAllBytesAsync(Path.Combine(rig.ProjectRoot, "samples", "s.wav"), Wav.Encode(ramp, 44100));

        string old = Song(1, line);
        AmpleDocument strict = EngineRig.Parse(Song(2, line));
        Assert.DoesNotContain(strict.Diagnostics, d => d.Severity == Severity.Error || d.Code is "AMP2099" or "AMP2115");
        Assert.DoesNotContain(EngineRig.Parse(old).Diagnostics, d => d.Code is "AMP2099" or "AMP2115");
        string migrated = AmpleMigration.Plan(old, EngineRig.Spec).Text;
        Assert.Contains("\n  " + line + "\n", migrated, StringComparison.Ordinal);

        BuildReport played = await rig.Engine.BuildAsync(EngineRig.Parse(old));
        Assert.All(played.Blocks, b => Assert.Contains(b.Status, Built));
        BuildReport after = await rig.Engine.BuildAsync(EngineRig.Parse(migrated));
        BuildReport two = await rig.Engine.BuildAsync(strict);
        BuildReport same = await rig.Engine.BuildAsync(EngineRig.Parse(Song(2, seconds)));
        Assert.Equal(rig.MasterSha(played), rig.MasterSha(after));
        Assert.Equal(rig.MasterSha(played), rig.MasterSha(two));
        Assert.Equal(rig.MasterSha(played), rig.MasterSha(same));
        // the comparison can fail: the number read as seconds plays other bytes
        BuildReport control = await rig.Engine.BuildAsync(EngineRig.Parse(Song(2, other)));
        Assert.NotEqual(rig.MasterSha(played), rig.MasterSha(control));
    }
}
