using System.Security.Cryptography;
using System.Text;
using Ample.Audio.Engine;

namespace Ample.Core.Tests;

/// <summary>
/// #2515: the browser twin of <see cref="FixedAudio"/> (web/lib/fixed-math.mjs) sums its tables in whole numbers instead of System.Decimal. Both sides hash
/// the gain of every hundredth of a decibel and the phase step of every note at 44.1 kHz to the same text, and pin the same hash (sample-math-twins.test.mjs),
/// so a change of the decimal sums on either side is found.
/// </summary>
public sealed class FixedGainTableTests
{
    private const string Tables = "47c8952fe51a0aed935e8ebcabc01c17ced4683170dfc534ea40420c51abdd9c";

    [Fact]
    public void The_gains_of_every_hundredth_and_the_steps_of_every_note_are_the_ones_the_browser_twin_pins()
    {
        StringBuilder text = new();
        for (int c = -6000; c <= 4800; c++) text.Append("gain ").Append(c).Append(' ').Append(FixedAudio.GainFromCentiDb(c)).Append('\n');
        for (int n = 0; n < 128; n++) text.Append("step ").Append(n).Append(' ').Append(FixedAudio.Increment(n, 44100)).Append('\n');
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()))).ToLowerInvariant();
        Assert.Equal(Tables, hash);
        Assert.Equal(16423, FixedAudio.GainFromCentiDb(-600));
    }
}
