using Ample.Audio.Engine;

namespace Ample.Audio.Tests;

/// <summary>The tuning of samples is in cents: a part of a semitone changes the read step, whole semitones keep the old one.</summary>
public sealed class CentTuneTests
{
    [Fact]
    public void A_part_of_a_semitone_lies_between_no_shift_and_one()
    {
        short[] sample = [.. Enumerable.Range(0, 8000).Select(i => (short)(i % 100 * 100))];
        Assert.Equal(SampleSet.Shift(sample, -1), SampleSet.ShiftCents(sample, -100));
        Assert.InRange(SampleSet.ShiftCents(sample, 30).Length, SampleSet.Shift(sample, 1).Length, sample.Length - 1);
    }
}
