using System.IO;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>The waveform of a take: the lowest and highest sample per column, and a stream that is not sound.</summary>
public sealed class WavePeaksTests
{
    private static MemoryStream Wav(int channels, params (double Seconds, float Level)[] parts)
    {
        const int Rate = 8000;
        MemoryStream stream = new();
        using (WaveFileWriter writer = new(stream, WaveFormat.CreateIeeeFloatWaveFormat(Rate, channels)))
        {
            foreach ((double seconds, float level) in parts)
            {
                for (int i = 0; i < (int)(seconds * Rate); i++)
                {
                    float[] frame = new float[channels];
                    for (int c = 0; c < channels; c++) frame[c] = c == 0 ? level : -level / 2;
                    writer.WriteSamples(frame, 0, channels);
                }
            }
        }

        return new MemoryStream(stream.ToArray());
    }

    [Fact]
    public void Each_column_holds_the_lowest_and_the_highest_sample_of_its_stretch()
    {
        using MemoryStream wav = Wav(2, (1.0, 0.25f), (1.0, 0.8f));
        WavePeaks? peaks = WavePeaks.Compute(wav, 10, CancellationToken.None);
        Assert.NotNull(peaks);
        Assert.Equal(10, peaks.Columns);
        Assert.Equal(2.0, peaks.Seconds, 3);
        Assert.Equal(0.25f, peaks.Max[0], 3);      // the first half is quiet: the left channel at 0.25, the right at -0.125
        Assert.Equal(-0.125f, peaks.Min[0], 3);
        Assert.Equal(0.8f, peaks.Max[9], 3);       // the second half is loud
        Assert.Equal(-0.4f, peaks.Min[9], 3);
        Assert.All(Enumerable.Range(0, 10), i => Assert.True(peaks.Min[i] <= peaks.Max[i]));
    }

    [Fact]
    public void A_mono_take_and_a_take_shorter_than_the_columns_are_read_too()
    {
        using MemoryStream wav = Wav(1, (0.001, 0.5f));   // 8 frames
        WavePeaks? peaks = WavePeaks.Compute(wav, 200, CancellationToken.None);
        Assert.NotNull(peaks);
        Assert.Equal(8, peaks.Columns);   // never more columns than sample frames
        Assert.All(peaks.Max, m => Assert.Equal(0.5f, m, 3));
    }

    [Fact]
    public void Something_that_is_not_sound_gives_nothing_instead_of_failing()
    {
        using MemoryStream junk = new([1, 2, 3, 4, 5, 6, 7, 8]);
        Assert.Null(WavePeaks.Compute(junk, 100, CancellationToken.None));
        using MemoryStream notes = new(System.Text.Encoding.UTF8.GetBytes("1:0:1:60:96 1:1:1:64:96"));   // the output of a midi clip
        Assert.Null(WavePeaks.Compute(notes, 100, CancellationToken.None));
    }

    [Fact]
    public void A_cancelled_read_stops()
    {
        using MemoryStream wav = Wav(2, (4.0, 0.5f));
        using CancellationTokenSource cancel = new();
        cancel.Cancel();
        Assert.Throws<OperationCanceledException>(() => WavePeaks.Compute(wav, 100, cancel.Token));
    }

    [Theory]
    [InlineData(0.0, 0)]
    [InlineData(1.0, 5)]
    [InlineData(1.99, 9)]
    [InlineData(5.0, 9)]     // a moment after the end is the last column
    [InlineData(-3.0, 0)]    // and before the start the first
    public void A_moment_is_found_in_its_column(double seconds, int column)
    {
        WavePeaks peaks = new(new float[10], new float[10], 2.0);
        Assert.Equal(column, peaks.ColumnAt(seconds));
    }

    [Fact]
    public void A_long_read_reports_the_part_read_so_far_and_leaves_the_rest_flat()
    {
        using MemoryStream wav = Wav(1, (4.0, 0.5f));
        List<WavePeaks> parts = [];
        WavePeaks? whole = WavePeaks.Compute(wav, 100, CancellationToken.None, progress: parts.Add, progressMs: 0);
        Assert.NotNull(whole);
        Assert.NotEmpty(parts);
        WavePeaks first = parts[0];
        Assert.Equal(100, first.Columns);
        Assert.Equal(whole.Seconds, first.Seconds);
        Assert.Equal(0f, first.Max[^1]);   // not read yet: flat
        Assert.InRange(first.ReadPart, 0, 0.999);   // and it says how far it got
        Assert.Equal(1, whole.ReadPart);
        Assert.Equal(0.5f, parts[^1].Max[0], 3);   // read: the level
    }
}

/// <summary>Folding a waveform into fewer columns keeps every peak (the cards of the board draw at most 200 columns).</summary>
public sealed class WavePeaksFoldTests
{
    [Fact]
    public void A_fold_keeps_the_lowest_and_highest_sample_of_the_columns_it_covers()
    {
        float[] min = new float[1024], max = new float[1024];
        for (int i = 0; i < 1024; i++)
        {
            min[i] = -0.1f;
            max[i] = 0.1f;
        }

        max[517] = 0.9f;   // one short peak
        min[3] = -0.8f;
        WavePeaks folded = new WavePeaks(min, max, 4).Fold(200);
        Assert.Equal(200, folded.Columns);
        Assert.Equal(0.9f, folded.Max.Max());
        Assert.Equal(-0.8f, folded.Min.Min());
        Assert.Equal(4, folded.Seconds);
        Assert.InRange(Array.IndexOf(folded.Max, 0.9f), 100, 101);   // the peak stays at its place (sample 517 of 1024 is about column 101 of 200)
    }

    [Fact]
    public void A_waveform_that_is_small_enough_is_kept_as_it_is()
    {
        WavePeaks small = new([-0.1f, -0.2f], [0.1f, 0.2f], 1);
        Assert.Same(small, small.Fold(200));
    }
}
