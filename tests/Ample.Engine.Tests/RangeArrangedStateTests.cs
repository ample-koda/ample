using Ample.Audio.Engine;
using Ample.Engine.Engine;

namespace Ample.Core.Tests;

/// <summary>
/// A range build must give the same samples as the same bars of the full build. An effect after a mixer (arranged) started cold at the range: the echoes
/// of a delay from the sound before the range were lost, and a limiter did not see the peaks past the end of the range (its look-ahead).
/// </summary>
public sealed class RangeArrangedStateTests
{
    private static string Song(string effect, string master = "") =>
        "composition \"range\" { ample 2  tempo 120  master-seed 7 }\n"
        + "drums drums at 1 for 4 {\n  pattern beat-A\n}\n"
        + "mixer mix {\n  from drums.audio -> audio1\n}\n"
        + effect
        + "master out {\n" + master + "  from fx.audio -> audio\n}\n";

    // the range build of bars first .. first + bars - 1 against the same frames of the full build: the largest difference in samples
    private static async Task<(int Worst, int At, int Length)> RangeAgainstFullAsync(string effect, int first, int bars)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        BuildReport full = await rig.Engine.BuildAsync(EngineRig.Parse(Song(effect)));
        BuildReport range = await rig.Engine.BuildAsync(EngineRig.Parse(Song(effect)), new BuildOptions("bake", new BarRange(first, bars)));
        return Compare(rig, full, range, first, bars);
    }

    private static (int Worst, int At, int Length) Compare(EngineRig rig, BuildReport full, BuildReport range, int first, int bars)
    {
        Assert.DoesNotContain(full.Blocks.Concat(range.Blocks), b => b.Status == "failed");
        short[] whole = Wav.Decode(rig.Master(full)).Samples, part = Wav.Decode(rig.Master(range)).Samples;
        // a bar from the clock: the full take of an ample 2 song runs on after bar 4 while its tail sounds (#2282)
        int perBar = BuildEngine.Clock(EngineRig.Parse(Song(string.Empty))).SamplesPerBar;
        Assert.Equal(bars * perBar, part.Length);
        int worst = 0, at = -1;
        for (int i = 0; i < part.Length; i++)
        {
            int difference = Math.Abs(part[i] - whole[((first - 1) * perBar) + i]);
            if (difference > worst)
            {
                worst = difference;
                at = i;
            }
        }

        return (worst, at, part.Length);
    }

    [Fact]
    public async Task A_delay_after_the_mixer_carries_the_echoes_of_the_bars_before_the_range()
    {
        (int worst, int at, int length) = await RangeAgainstFullAsync("delay fx {\n  time 375 ms\n  feedback 70 %\n  mix 50 %\n  from mix.audio -> audio\n}\n", 3, 2);
        Assert.True(worst <= 1, $"largest difference {worst} at sample {at} of {length}");
    }

    [Fact]
    public async Task A_limiter_after_the_mixer_sees_the_peaks_past_the_end_of_the_range()
    {
        (int worst, int at, int length) = await RangeAgainstFullAsync("limiter fx {\n  ceiling -12 dB\n  lookahead 20 ms\n  release 50 ms\n  from mix.audio -> audio\n}\n", 2, 1);
        Assert.True(worst <= 1, $"largest difference {worst} at sample {at} of {length}");
    }

    private const string ShortEcho = "delay fx {\n  time 375 ms\n  feedback 10 %\n  mix 50 %\n  from mix.audio -> audio\n}\n";
    private const string MidEcho = "delay fx {\n  time 375 ms\n  feedback 35 %\n  mix 50 %\n  from mix.audio -> audio\n}\n";
    private const string LongEcho = "delay fx {\n  time 375 ms\n  feedback 70 %\n  mix 50 %\n  from mix.audio -> audio\n}\n";
    private const string PlainMaster = "  limiter 0 dB\n";   // the master's limiter only acts above full scale (it is per sample with 100 ms release; it normalises nothing)

    private static async Task<(int Worst, int At, int Length)> DraftAgainstFullAsync(string effect, string master)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        BuildReport full = await rig.Engine.BuildAsync(EngineRig.Parse(Song(effect, master)));
        BuildReport draft = await rig.Engine.BuildAsync(EngineRig.Parse(Song(effect, master)), new BuildOptions("bake", new BarRange(4, 1)) { PreRollBars = 1 });
        return Compare(rig, full, draft, 4, 1);
    }

    // Bar 4 with one bar before it: the draft starts at bar 3, so it lacks the echoes of bars 1 and 2. The last hit of bar 2 ends at 4 s and bar 4 starts
    // at 6 s: 2 s or 5.3 repeats of 375 ms. At 10 % feedback that is 0.1^5.3 (5e-6) of the hit, below one step; at 35 % it is 0.35^5.3 (4e-3), several
    // steps of a loud hit, so the 35 % case (first written with "4 s and more") misses the bound, with or without the master's limiter.
    [Theory]
    [InlineData("")]
    [InlineData(PlainMaster)]
    public async Task A_fast_draft_is_the_exact_take_when_the_echo_dies_within_its_bars_before(string master)
    {
        (int worst, int at, int length) = await DraftAgainstFullAsync(ShortEcho, master);
        Assert.True(worst <= 2, $"largest difference {worst} at sample {at} of {length}");
    }

    [Fact]
    public async Task A_fast_draft_misses_an_echo_that_reaches_back_further_also_with_a_master_that_does_not_limit()
    {
        (int worst, int at, int length) = await DraftAgainstFullAsync(MidEcho, PlainMaster);
        Assert.True(worst > 2, $"the echo of bar 2 is in bar 4 (largest difference {worst} at sample {at} of {length})");
    }

    [Fact]
    public async Task A_fast_draft_is_a_take_of_its_own_and_the_exact_build_after_it_is_the_full_bars()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        BuildReport full = await rig.Engine.BuildAsync(EngineRig.Parse(Song(LongEcho)));
        BuildReport draft = await rig.Engine.BuildAsync(EngineRig.Parse(Song(LongEcho)), new BuildOptions("bake", new BarRange(4, 1)) { PreRollBars = 1 });
        (int draftWorst, _, _) = Compare(rig, full, draft, 4, 1);
        Assert.True(draftWorst > 2, "70 % feedback reaches back further than one bar, so the draft differs");
        foreach (string arranged in new[] { "mix", "fx", "out" })   // the blocks after the mixer are made over the draft's bars, not over the whole song
        {
            string? whole = full.Blocks.Single(b => b.Block == arranged).TakeId, made = draft.Blocks.Single(b => b.Block == arranged).TakeId;
            Assert.NotNull(made);
            Assert.NotEqual(whole, made);
        }

        Assert.Equal(full.Blocks.Single(b => b.Block == "drums").TakeId, draft.Blocks.Single(b => b.Block == "drums").TakeId);   // not arranged: its own take
        BuildReport exact = await rig.Engine.BuildAsync(EngineRig.Parse(Song(LongEcho)), new BuildOptions("bake", new BarRange(4, 1)));
        Assert.NotEqual(draft.MasterTakeId, exact.MasterTakeId);
        (int worst, int at, int length) = Compare(rig, full, exact, 4, 1);
        Assert.True(worst <= 1, $"largest difference {worst} at sample {at} of {length}");
    }

    [Theory]
    [InlineData(4, 1, 2, 16, 2, 4)]   // two bars before, the bar after the range
    [InlineData(2, 1, 4, 16, 1, 3)]   // not before bar 1
    [InlineData(15, 2, 1, 16, 14, 3)]   // not past the song
    public void The_bars_of_a_fast_draft_are_its_bars_before_the_range_and_one_after(int first, int bars, int preRoll, int songBars, int expectedFirst, int expectedBars)
    {
        BarRange? span = BuildEngine.DraftSpan(new BuildOptions("bake", new BarRange(first, bars)) { PreRollBars = preRoll }, songBars);
        Assert.Equal(new BarRange(expectedFirst, expectedBars), span);
        Assert.Null(BuildEngine.DraftSpan(new BuildOptions("bake", new BarRange(first, bars)), songBars));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_volume_after_the_mixer_is_already_the_same_bars()
    {
        (int worst, int at, int length) = await RangeAgainstFullAsync("volume fx {\n  gain -6 dB\n  from mix.audio -> audio\n}\n", 3, 2);
        Assert.True(worst <= 1, $"largest difference {worst} at sample {at} of {length}");
    }
}
