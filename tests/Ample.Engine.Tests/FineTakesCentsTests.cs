using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The <c>fine</c> of a synth oscillator counts in cents, and takes the word as <c>detune</c> does (external feedback B9: <c>fine 7 cents</c> was
/// refused with AMP2113). The number alone plays as before. The <c>fine</c> of an FM operator is hundredths of <c>coarse</c> and takes no unit.
/// </summary>
public sealed class FineTakesCentsTests
{
    private static string Song(int ample, string oscillator) =>
        $"composition \"f\" {{ ample {ample}  tempo 120  master-seed 7 }}\nmidi-clip c at 1 for 1 {{\n  notes 1:0:2:57:100 1:2:2:60:100\n}}\n"
        + $"synth s {{\n  {oscillator}\n  from c.notes -> notes\n}}\nmaster out {{\n  from s.audio -> audio\n}}\n";

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task Fine_in_cents_plays_the_bytes_of_the_number_alone(int ample)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        string plain = await Master(rig, Song(ample, "osc 1 { wave saw  fine 7 }"));
        Assert.Equal(plain, await Master(rig, Song(ample, "osc 1 { wave saw  fine 7 cents }")));
        // the comparison can fail: another number plays other bytes
        Assert.NotEqual(plain, await Master(rig, Song(ample, "osc 1 { wave saw  fine 9 cents }")));
    }

    [Theory]
    [InlineData("osc 1 { wave saw  fine 7 Hz }")]
    [InlineData("op 1 { coarse 2  fine 7 cents }")]
    public void Another_unit_and_the_fine_of_an_operator_are_still_refused(string oscillator)
        => Assert.Contains(EngineRig.Parse(Song(4, oscillator)).Diagnostics, d => d.Severity == Severity.Error);

    private static async Task<string> Master(EngineRig rig, string song)
    {
        AmpleDocument parsed = EngineRig.Parse(song);
        // AMP1133 is the advice of an ample 1 song to migrate; a unit that is not taken is AMP2099 there
        Assert.DoesNotContain(parsed.Diagnostics, d => d.Severity is Severity.Error || d.Code == "AMP2099");
        return rig.MasterSha(await rig.Engine.BuildAsync(parsed));
    }
}
