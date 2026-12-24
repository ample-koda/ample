using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Plugins.Package;

namespace Ample.Plugins.Tests;

/// <summary>SA-14: the facts of a WAV file for a package are read from any bytes, or AMP5433.</summary>
public sealed class BrokenWavFactsTests
{
    [Fact]
    public async Task A_broken_wav_gives_facts_that_can_be_or_is_refused()
    {
        byte[] good = Wav.Encode(new short[4000], 8000);
        Assert.Equal((8000, 1, 16, 0.5), TxExport.WavInfo(new MemoryStream(good)));
        int refused = await BrokenFiles.ReadAll(
            BrokenFiles.Of(good, 0, 60),
            f =>
            {
                double seconds = TxExport.WavInfo(new MemoryStream(f)).Seconds;
                Assert.True(double.IsFinite(seconds) && seconds >= 0, $"{seconds} seconds");
            },
            typeof(AmpleException));
        Assert.True(refused > 20, $"{refused} files were refused");
    }
}
