using Ample.Engine.Engine;

namespace Ample.Core.Tests;

/// <summary>A value with a prefixed unit of the declared one (1 kHz for Hz, 0.5 s for ms) is the same value in the build as in the browser: the server read "1 kHz" as 1 Hz.</summary>
public sealed class UnitPrefixBuildTests
{
    private static string Song(string cutoff) => "composition \"u\" { ample 1  tempo 120  master-seed 1 }\n\n"
        + "midi-clip notes {\n  chords Am\n  bars 1\n}\n\nsynth s {\n  wave saw\n  from notes.notes -> notes\n}\n\n"
        + "filter f {\n  type lowpass\n  cutoff " + cutoff + "\n  from s.audio -> audio\n}\n\nmaster master {\n  from f.audio -> audio\n}\n";

    private static async Task<(string Sha, string Take)> BuildAsync(EngineRig rig, string cutoff)
    {
        BuildReport report = await rig.Engine.BuildAsync(EngineRig.Parse(Song(cutoff)));
        return (rig.MasterSha(report), report.Blocks.Single(b => b.Block == "f").TakeId!);
    }

    [Theory]
    [InlineData("1 kHz", "1000 Hz")]
    [InlineData("1kHz", "1000 Hz")]
    [InlineData("1.5 kHz", "1500 Hz")]
    [InlineData("2 KHz", "2000 Hz")]
    [InlineData("auto(1:1 kHz, 3:3000)", "auto(1:1000, 3:3000)")]
    [InlineData("auto(1:200 Hz, 3:2 kHz, 5:500 Hz)", "auto(1:200, 3:2000, 5:500)")]
    public async Task A_cutoff_in_kHz_is_the_same_sound_and_the_same_take_as_in_Hz(string written, string inHertz)
    {
        using EngineRig rig = await EngineRig.CreateAsync();   // one project, so the same plan is the same take
        (string kilo, string kiloTake) = await BuildAsync(rig, written);
        (string plain, string plainTake) = await BuildAsync(rig, inHertz);
        Assert.Equal(plain, kilo);
        Assert.Equal(plainTake, kiloTake);
    }

    [Fact]
    public async Task A_cutoff_in_kHz_is_not_the_cutoff_of_its_bare_number()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        (string kilo, _) = await BuildAsync(rig, "1 kHz");
        (string one, _) = await BuildAsync(rig, "1 Hz");
        Assert.NotEqual(one, kilo);
    }
}
