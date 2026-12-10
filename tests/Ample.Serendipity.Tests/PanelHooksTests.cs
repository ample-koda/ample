using System.IO;
using Ample.Audio.Streaming;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>The hooks of the effect panels (PULSE2 item 6, F4): the true reduction of a compressor, the live spectrum of a block, several values heard at once.</summary>
public sealed class PanelHooksTests
{
    private const int Rate = 44100;

    private static Func<string, string> Values(params (string Name, string Value)[] values) =>
        name => values.FirstOrDefault(v => v.Name == name).Value ?? string.Empty;

    [Fact]
    public void A_compressor_says_how_much_it_turned_a_loud_sound_down()
    {
        IStreamingEffect compressor = StreamingEffects.Create("compressor", Values(("threshold", "-24"), ("ratio", "6"), ("attack", "1")), Rate, 2)!;
        IGainReductionMeter meter = Assert.IsAssignableFrom<IGainReductionMeter>(compressor);
        Assert.Equal(32768, meter.LastGainQ15);   // nothing ran yet: no reduction
        int[] quiet = new int[2048 * 2];
        compressor.Process(quiet, 2048);
        Assert.Equal(32768, meter.LastGainQ15);   // silence is not turned down
        int[] loud = new int[2048 * 2];
        for (int f = 0; f < 2048; f++) loud[f * 2] = loud[(f * 2) + 1] = f % 2 == 0 ? 30000 : -30000;
        compressor.Process(loud, 2048);
        Assert.True(meter.LastGainQ15 < 32768 / 2, "a sound 24 dB over the threshold at 6:1 is turned down by more than 6 dB: " + meter.LastGainQ15);
    }

    [Fact]
    public void The_meter_of_a_block_gives_its_reduction_in_decibels_and_none_for_a_block_without_one()
    {
        BlockMeter meter = new();
        Assert.Null(meter.ReductionDb);
        meter.Capture(new int[8], 4, 2, Rate, 16384);
        Assert.Equal(6.02, meter.ReductionDb!.Value, 2);   // half the gain
        meter.Capture(new int[8], 4, 2, Rate, -1);
        Assert.Null(meter.ReductionDb);
    }

    [Fact]
    public void The_live_spectrum_of_a_tone_peaks_in_its_own_band()
    {
        BlockMeter meter = new();
        int[] tone = new int[BlockMeter.SpectrumFrames * 2];
        for (int f = 0; f < BlockMeter.SpectrumFrames; f++) tone[f * 2] = tone[(f * 2) + 1] = (int)(16000 * Math.Sin(2 * Math.PI * 1000 * f / Rate));
        meter.Capture(tone, BlockMeter.SpectrumFrames, 2, Rate, -1);
        IReadOnlyList<double> bands = LiveSpectrum.Bands(meter.Recent(), meter.Rate);
        Assert.Equal(LiveSpectrum.BandCount, bands.Count);
        int loudest = bands.Select((d, i) => (d, i)).MaxBy(p => p.d).i;
        double low = Math.Log(20), high = Math.Log(20000);
        double from = Math.Exp(low + ((high - low) * loudest / LiveSpectrum.BandCount)), to = Math.Exp(low + ((high - low) * (loudest + 1) / LiveSpectrum.BandCount));
        Assert.InRange(1000, from, to);   // the band that holds 1 kHz is the loudest
        Assert.InRange(bands[loudest], -12, 3);   // about -6 dB for a half-scale tone
        Assert.True(bands[0] < bands[loudest] - 40, "a low band is far below the tone");
    }

    [Fact]
    public void Several_drafts_are_read_at_once_and_the_rest_comes_from_the_block()
    {
        Ample.Language.SpecData spec = Ample.Docs.SpecRoot.At(FindRoot()).LoadSpecData();
        Ample.Language.AmpleDocument doc = Ample.Language.Parser.Parse(
            "composition \"t\" { ample 1  tempo 120  master-seed 7 }\n\neq tone {\n  low 3\n  high 2\n}\n", spec, new Ample.Language.ParseOptions { RequireProjectLine = false });
        Func<string, string> read = FuseParameters.Of(doc.Blocks.Single(b => b.Name == "tone"), spec, [("low", "-4"), ("mid", "1")]);
        Assert.Equal("-4", read("low"));   // a draft wins
        Assert.Equal("1", read("mid"));
        Assert.Equal("2", read("high"));   // the block's own value
    }

    private static string FindRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("spec");
    }
}
