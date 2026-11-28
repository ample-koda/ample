using Ample.Audio.Engine;

namespace Ample.Audio.Tests;

/// <summary>A shift in cents: whole semitones are the old step, a fraction lies between them.</summary>
public sealed class DrumTuneTests
{
    [Fact]
    public void A_fraction_of_a_semitone_lies_between_the_whole_ones()
    {
        short[] sample = [.. Enumerable.Range(0, 4000).Select(i => (short)(i % 100 * 100))];
        Assert.Equal(SampleSet.Shift(sample, 2), SampleSet.ShiftCents(sample, 200));
        Assert.InRange(SampleSet.ShiftCents(sample, 150).Length, SampleSet.Shift(sample, 2).Length, SampleSet.Shift(sample, 1).Length);
        Assert.NotEqual(SampleSet.Shift(sample, 1).Length, SampleSet.ShiftCents(sample, 150).Length);
    }
}
