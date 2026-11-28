using Ample.Core.Abstractions;
using Ample.Storage.Quality;

namespace Ample.Core.Tests;

/// <summary>The way the quality check reads the true peak is chosen in the policy: BS.1770 Annex 2 by default, the older cubic estimate on request.</summary>
public sealed class QualityTruePeakTests
{
    private const int Rate = 48000;

    private static float[] Sine(double amplitude, double hertz, double seconds, double phase = 0) =>
        [.. Enumerable.Range(0, (int)(Rate * seconds)).Select(i => (float)(amplitude * Math.Sin((2 * Math.PI * hertz * i / Rate) + phase)))];

    [Fact]
    public void The_true_peak_is_read_per_bs1770_by_default_and_the_cubic_estimate_only_when_asked()
    {
        // a sine at a quarter of the rate, 45 degrees off the samples: every sample is at 0.707 of the peak between them
        float[] tricky = Sine(0.9, Rate / 4.0, 1, Math.PI / 4);
        AudioMetrics standard = AudioAnalysis.Measure([tricky], Rate);
        AudioMetrics fast = AudioAnalysis.Measure([tricky], Rate, TruePeakMethod.Fast);
        Assert.Equal(standard, AudioAnalysis.Measure([tricky], Rate, TruePeakMethod.Bs1770));
        Assert.True(standard.TruePeakDb > standard.PeakDb + 2.5, "the reconstructed peak lies between the samples");
        Assert.NotEqual(standard.TruePeakDb, fast.TruePeakDb, 3);
        Assert.Equal(standard.PeakDb, fast.PeakDb);
        Assert.Equal(standard.Lufs, fast.Lufs);
    }

    [Fact]
    public void The_policy_chooses_the_true_peak_reading_and_refuses_a_method_it_does_not_know()
    {
        string root = Directory.CreateTempSubdirectory("ample-qtp-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(root, ".ample"));
            Assert.Equal(TruePeakMethod.Bs1770, QualityPolicy.Default.TruePeakMethod);
            File.WriteAllText(QualityPolicy.FileOf(root), "{\"targetLufs\":-16}");
            Assert.Equal(TruePeakMethod.Bs1770, QualityPolicy.Read(root)!.TruePeakMethod);
            File.WriteAllText(QualityPolicy.FileOf(root), "{\"truePeak\":\"fast\"}");
            Assert.Equal(TruePeakMethod.Fast, QualityPolicy.Read(root)!.TruePeakMethod);
            File.WriteAllText(QualityPolicy.FileOf(root), "{\"truePeak\":\"bs1770\"}");
            Assert.Equal(TruePeakMethod.Bs1770, QualityPolicy.Read(root)!.TruePeakMethod);
            File.WriteAllText(QualityPolicy.FileOf(root), "{\"truePeak\":\"cubic\"}");
            Assert.Equal("AMP5331", Assert.Throws<AmpleException>(() => QualityPolicy.Read(root)).DiagnosticCode);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
