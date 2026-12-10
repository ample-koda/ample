namespace Ample.Serendipity.Tests;

/// <summary>The pad of the Delay Llama window (plan S1): the places of vowel and mouth, what Set writes and the curves a recording writes.</summary>
public sealed class LlamaPadTests
{
    [Fact]
    public void A_vowel_is_a_letter_or_a_number_and_a_curve_sits_in_the_middle()
    {
        Assert.Equal(0, LlamaPad.VowelOf("a"));
        Assert.Equal(0.75, LlamaPad.VowelOf("O"));
        Assert.Equal(0.3, LlamaPad.VowelOf("30"), 6);
        Assert.Equal(1, LlamaPad.VowelOf("250"));
        Assert.Equal(0.5, LlamaPad.VowelOf("auto(1:0, 4:100)"));
        Assert.Equal(0.6, LlamaPad.MouthOf(null));
        Assert.Equal(0.2, LlamaPad.MouthOf("\"20\""), 6);
    }

    [Fact]
    public void Set_writes_whole_numbers_and_leaves_a_curve_alone()
    {
        Assert.Equal([("vowel", "95"), ("mouth", "90")], LlamaPad.SetValues(0.951, 0.899, "50", "60"));
        Assert.Equal([("mouth", "10")], LlamaPad.SetValues(0.2, 0.1, "auto(1:0, 2:100)", "60"));
        Assert.Empty(LlamaPad.SetValues(0.2, 0.1, "lfo(2)", "env(1:0)"));
    }

    [Fact]
    public void A_recording_becomes_a_curve_in_bars_with_a_point_where_the_value_moved_and_the_last_point()
    {
        PadPoint[] points = [new(0, 0.10, 0.5), new(0.5, 0.11, 0.5), new(1, 0.30, 0.5), new(2, 0.31, 0.5)];
        Assert.Equal("auto(1:10, 1.5:30, 2:31)", LlamaPad.CurveText(points, true, 1, 120, 4));   // 120 bpm: a bar is 2 s
        Assert.Equal("auto(3:50, 4:50)", LlamaPad.CurveText(points, false, 3, 120, 4));
        Assert.Equal("40", LlamaPad.CurveText([new PadPoint(0, 0.4, 0.4)], true, 1, 120));
        PadPoint[] quick = [new(0, 0, 0), new(0.001, 0.5, 0), new(0.002, 1, 0)];
        Assert.Equal("auto(1:0, 1.01:50, 1.02:100)", LlamaPad.CurveText(quick, true, 1, 120));   // the bars always go up
    }

    [Fact]
    public void A_knob_reads_its_number_from_the_value_with_its_unit_and_writes_it_back()
    {
        Assert.Equal(60, LlamaPad.KnobValue("60 ms", 0));
        Assert.Equal(-6, LlamaPad.KnobValue("-6 dB", 0));
        Assert.Equal(30, LlamaPad.KnobValue("30%", 0));
        Assert.Equal(12, LlamaPad.KnobValue("auto(1:0)", 12));
        Assert.Equal("-7 dB", LlamaPad.KnobText(-6.6, " dB"));
        Assert.Equal("45%", LlamaPad.KnobText(45.2, "%"));
    }
}
