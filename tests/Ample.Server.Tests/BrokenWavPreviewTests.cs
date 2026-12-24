using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Engine.Hum;

namespace Ample.Server.Tests;

/// <summary>SA-14: a broken WAV in the preview of an effect or in the hum reader is refused with its AMP code, never a server error.</summary>
public sealed class BrokenWavPreviewTests
{
    private static readonly short[] Sound = [.. Enumerable.Range(0, 4000).Select(i => (short)(i * 7))];

    private static IEnumerable<(string, byte[])> Files() =>
        BrokenFiles.Of(Wav.Encode(Sound, 8000), 0, 60).Concat(BrokenFiles.Of(StereoWav.Encode(new StereoBuffer(Sound, Sound), 8000), 0, 60));

    [Fact]
    public async Task The_cut_of_a_broken_key_is_a_cut_or_refused()
    {
        float[] floats = [.. Sound.Select(s => s / 32768f)];
        IEnumerable<(string, byte[])> all = Files().Concat(BrokenFiles.Of(FloatTake.Encode(floats, floats, 8000), 0, 60));
        int refused = await BrokenFiles.ReadAll(all, f => EffectPreviewRange.Cut(f, 100, int.MaxValue), typeof(AmpleException));
        Assert.True(refused > 100, $"{refused} files were refused");
    }

    [Theory]
    [InlineData(-8000)]
    [InlineData(0)]
    [InlineData(int.MaxValue)]
    public void A_range_at_a_senseless_sample_rate_is_refused(int rate) =>
        Assert.Equal("AMP5530", Assert.Throws<AmpleException>(() => EffectPreviewRange.Bounds(4000, rate, 0, int.MaxValue)).DiagnosticCode);

    [Fact]
    public async Task A_broken_hum_is_read_or_refused()
    {
        int refused = await BrokenFiles.ReadAll(Files(), f => HumTranscriber.ReadWav(f), typeof(AmpleException));
        Assert.True(refused > 100, $"{refused} files were refused");
    }
}
