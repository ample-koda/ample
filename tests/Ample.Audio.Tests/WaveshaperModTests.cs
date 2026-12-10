using Ample.Audio.Voice;

namespace Ample.Audio.Tests;

/// <summary>
/// The shaper as a destination of the matrix (plan instrument-depth M6 and M8): shaper.drive, shaper.bias and shaper.mix. The rendered cases are in
/// spec-tests/voice-synth/cases.json (VoiceSynthTests); the JavaScript side is web/lib/test/voice-shaper-mod.test.mjs.
/// </summary>
public sealed class WaveshaperModTests
{
    private static readonly (int, int, int, int) Counts = (1, 0, 0, 0);

    [Theory]
    [InlineData("shaper.drive")]
    [InlineData("shaper.bias")]
    [InlineData("shaper.mix")]
    public void A_shaper_destination_exists_only_for_a_block_with_a_shaper(string path)
    {
        Assert.Null(ModDestinations.Find(path, Counts));
        Assert.NotNull(ModDestinations.Find(path, Counts, 0, 0, true));
        Assert.Null(ModDestinations.Find("shaper1.drive", Counts, 0, 0, true));
        Assert.Null(ModDestinations.Find("shaper.steps", Counts, 0, 0, true));
    }

    [Fact]
    public void The_ranges_are_drive_0_to_48_dB_bias_minus_100_to_100_and_mix_0_to_100()
    {
        ModDestination drive = ModDestinations.Find("shaper.drive", Counts, 0, 0, true)!, bias = ModDestinations.Find("shaper.bias", Counts, 0, 0, true)!;
        ModDestination mix = ModDestinations.Find("shaper.mix", Counts, 0, 0, true)!;
        Assert.Equal(30, ModDestinations.Apply(drive, 6, 0.5));
        Assert.Equal(48, ModDestinations.Apply(drive, 6, 1));
        Assert.Equal(0, ModDestinations.Apply(drive, 6, -1));
        Assert.Equal(-15, ModDestinations.Apply(bias, 10, -0.25));
        Assert.Equal(65, ModDestinations.Apply(mix, 40, 0.25));
        Assert.Equal(0, ModDestinations.Apply(mix, 40, -1));
    }

    [Fact]
    public void A_slot_to_the_shaper_without_a_shaper_section_is_a_problem()
    {
        ModSlot[] slots = [new("lfo1", "shaper.drive")];
        Assert.Contains(ModMatrix.Problems(slots, (1, 0, 0, 1), null), p => p.Contains("not a destination", StringComparison.Ordinal));
        Assert.Empty(ModMatrix.Problems(slots, (1, 0, 0, 1), null, 0, 0, true));
    }

    [Theory]
    [InlineData("soft")]
    [InlineData("hard")]
    [InlineData("fold")]
    [InlineData("tube")]
    [InlineData("asym")]
    [InlineData("bits")]
    [InlineData("rate")]
    [InlineData("quantise")]
    public void Its_own_values_given_as_moved_values_give_the_same_samples(string type)
    {
        ShaperSpec spec = new(type, 9, 12, 70, false, 5, 3, 9, "normal");
        Waveshaper a = new(spec), b = new(spec);
        for (int i = 0; i < 400; i++)
        {
            double x = Math.Sin(i * 0.13) * 0.9;
            Assert.Equal(a.Process(x), b.Process(x, 9, 12, 70));
        }
    }

    [Fact]
    public void Moved_values_give_the_numbers_worked_out_by_hand()
    {
        Waveshaper w = new(new ShaperSpec("hard", 0, 0, 100, false, 8, 1, 8, "draft"));
        Assert.Equal(0.3, w.Process(0.3, 0, 0, 0));
        Assert.Equal(1, w.Process(0.3, 20, 0, 100));   // gain 10: 3 clips to 1
        Assert.Equal(0.2, w.Process(0.2, 0, 50, 100), 12);   // hard(0.7) - hard(0.5)
        Assert.Equal(0.95, w.Process(0.9, 20, 0, 50), 12);   // half of 0.9 and half of 1
    }
}
