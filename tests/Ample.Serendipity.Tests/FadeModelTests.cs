using Ample.Audio.Engine;

namespace Ample.Serendipity.Tests;

/// <summary>The fade editor's model (plan I6): the text it writes is the text the engine reads, and the curve follows the engine's shapes.</summary>
public sealed class FadeModelTests
{
    [Fact]
    public void The_fields_make_a_fade_text_the_engine_reads_and_a_bad_field_makes_none()
    {
        Assert.Equal("fadeout(9 bars, 4 bars, equal)", FadeModel.FromFields(false, "9", false, "4", false, "equal"));
        Assert.Equal("fadein(12.5s, 0.5s, lin)", FadeModel.FromFields(true, "12,5", true, "0.5", true, "lin"));
        Assert.Null(FadeModel.FromFields(true, "0", false, "2", false, "lin"));   // a bar position starts at 1
        Assert.Null(FadeModel.FromFields(true, "5", false, "0", false, "lin"));   // a length above zero
        Assert.Null(FadeModel.FromFields(true, "five", false, "2", false, "lin"));
        Assert.NotNull(Fades.Parse(FadeModel.FromFields(false, "5.5", false, "2", false, "exp")!));
    }

    [Fact]
    public void A_fade_text_is_read_and_written_back_in_its_short_form()
    {
        FadeSpec spec = FadeModel.Parse("fadeout(33, 4.50)")!;
        Assert.Equal("fadeout(33 bars, 4.5 bars, lin)", FadeModel.Format(spec));
        Assert.Equal("fadein(1 bar, 1 bar, lin)", FadeModel.Format(FadeModel.Parse("fadein(1, 1 bar)")!));
        Assert.Equal("4.5", FadeModel.Value(spec.Length));
        Assert.Null(FadeModel.Parse("0.5"));
        Assert.Null(FadeModel.Parse("fadeout(33)"));
    }

    [Fact]
    public void The_curve_is_full_before_a_fade_out_silent_after_it_and_follows_the_shape()
    {
        FadeSpec fadeOut = FadeModel.Parse("fadeout(5, 2, lin)")!;
        const double Bar = 2.0;
        Assert.Equal(1, FadeModel.AmountAt(fadeOut, 0, Bar));
        Assert.Equal(0.5, FadeModel.AmountAt(fadeOut, 10, Bar), 6);   // bar 5 starts at 8 s, half way at 10 s
        Assert.Equal(0, FadeModel.AmountAt(fadeOut, 12, Bar));
        FadeSpec fadeIn = FadeModel.Parse("fadein(2s, 4s, exp)")!;
        Assert.Equal(0.25, FadeModel.AmountAt(fadeIn, 4, Bar), 6);
        Assert.Equal(Math.Sqrt(0.5), FadeModel.AmountAt(FadeModel.Parse("fadein(2s, 4s, equal)")!, 4, Bar), 6);
    }

    [Fact]
    public void A_fade_lives_on_the_gain_of_a_volume_and_the_mix_of_an_effect_and_a_ctrl_click_finds_its_line()
    {
        Assert.Equal("gain", FadeModel.FadeableParameter("volume"));
        Assert.Equal("mix", FadeModel.FadeableParameter("reverb"));
        Assert.Null(FadeModel.FadeableParameter("synth"));
        Assert.True(CodeEditor.IsFadeLine("  mix fadeout(9, 4, equal)"));
        Assert.False(CodeEditor.IsFadeLine("  mix 25"));
        Assert.False(CodeEditor.IsFadeLine("fadeout(9, 4)"));
    }
}
