using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The hard rule of the value controls (owner, 2026-12-10): a control never writes an invalid value. Typed entries (<see cref="OptionEntry"/>): an invalid one is not
/// written and keeps its error, Enter refuses it, Esc and leaving the box put the previous value back. A value that is already invalid in the song
/// (<see cref="OptionFade"/>): the control is faded, Esc keeps that text unwritten, a valid entry is written and a move writes the nearest valid value.
/// </summary>
public sealed class OptionEntryTests
{
    private static readonly OptionLimits Cutoff = new("number", 20, 20000, Unit: "Hz");

    [Fact]
    public void An_invalid_typed_entry_is_not_written_and_keeps_its_error_on_Enter()
    {
        OptionEntry entry = new(Cutoff, "300 Hz");
        OptionEntryResult r = entry.Enter("30000");
        Assert.Equal((OptionEntryAction.Refused, null, "30000", "20 to 20000 Hz"), (r.Action, r.Write, r.Shown, r.Error));
        Assert.Equal("20 to 20000 Hz", entry.Error);
        Assert.Equal(OptionEntryAction.Refused, entry.Enter("30000").Action);   // Enter again: still refused, still in the box
        Assert.Equal("not a number", entry.Enter("abc").Error);
        Assert.Equal("the unit dB is not taken", entry.Enter("300 dB").Error);
    }

    [Fact]
    public void Esc_and_leaving_the_box_put_the_previous_valid_value_back_and_write_nothing()
    {
        OptionEntry entry = new(Cutoff, "300 Hz");
        entry.Enter("30000");
        OptionEntryResult esc = entry.Escape();
        Assert.Equal((OptionEntryAction.Reverted, null, "300 Hz", null), (esc.Action, esc.Write, esc.Shown, esc.Error));
        Assert.Null(entry.Error);
        OptionEntryResult left = entry.Leave("-5");
        Assert.Equal((OptionEntryAction.Reverted, null, "300 Hz"), (left.Action, left.Write, left.Shown));
    }

    [Fact]
    public void A_valid_entry_is_written_with_the_unit_and_becomes_the_previous_value()
    {
        OptionEntry entry = new(Cutoff, "300 Hz");
        OptionEntryResult r = entry.Enter("440");
        Assert.Equal((OptionEntryAction.Write, "440 Hz"), (r.Action, r.Write));
        Assert.Equal("440 Hz", entry.Previous);
        Assert.Equal(OptionEntryAction.Write, entry.Leave("1 kHz").Action);   // leaving with a valid entry writes it, as before
        Assert.Equal(OptionEntryAction.Unchanged, entry.Enter("1 kHz").Action);
        Assert.Equal("40%", new OptionEntry(new OptionLimits("number", 0, 100, Unit: "%"), "10%").Enter("40").Write);
        Assert.Equal("40 %", new OptionEntry(new OptionLimits("number", 0, 100, Unit: "%"), "10 %", tightPercent: false).Enter("40").Write);
        Assert.Equal("12", new OptionEntry(new OptionLimits("number", 0, 127, Unit: "GM program"), "0").Enter("12").Write);   // a label is not written
    }

    [Fact]
    public void A_whole_number_and_a_choice_refuse_what_they_do_not_take()
    {
        Assert.Equal("not a whole number", new OptionEntry(new OptionLimits("number", 0, 127, Whole: true), "1").Enter("2.5").Error);
        OptionEntry shape = new(new OptionLimits("choice", Choices: ["sine", "square"]), "sine");
        Assert.Equal("not a choice", shape.Enter("squre").Error);
        Assert.Equal("square", shape.Enter("square").Write);
    }

    [Fact]
    public void A_value_already_invalid_in_the_song_is_faded_Esc_keeps_it_and_a_valid_entry_writes()
    {
        OptionFade fade = OptionFade.Of(Cutoff, "30000 Hz", "1000 Hz");
        Assert.True(fade.Faded);
        Assert.Equal(OptionFade.FadedOpacity, fade.Opacity);
        Assert.Equal("30000 Hz: 20 to 20000 Hz", fade.Tip);
        Assert.Equal(20000, fade.Start);   // a move starts from the nearest valid value
        Assert.True(fade.ShouldWrite("20000", "20000"));   // the first move writes even the value that is shown

        OptionEntry entry = new(Cutoff, fade.Raw);
        Assert.Equal(OptionEntryAction.Unchanged, entry.Leave("30000 Hz").Action);   // opened and left as it was: nothing written
        entry.Enter("40000");
        OptionEntryResult esc = entry.Escape();
        Assert.Equal((OptionEntryAction.Reverted, null, "30000 Hz"), (esc.Action, esc.Write, esc.Shown));   // still invalid, still unwritten
        Assert.Equal("15000 Hz", entry.Enter("15000").Write);

        fade.Moved();
        Assert.False(fade.Faded);
        Assert.Equal(1, fade.Opacity);
        Assert.False(fade.ShouldWrite("20000", "20000"));
    }

    [Theory]
    [InlineData("", false, 1000.0)]   // nothing written: the default
    [InlineData("300 Hz", false, 300.0)]
    [InlineData("abc", true, 1000.0)]   // not a number: the move starts from the default
    [InlineData("5 Hz", true, 20.0)]
    [InlineData("auto(1:300, 2:900)", false, 1000.0)]   // a curve is not judged here
    public void The_fade_and_the_start_of_a_move(string written, bool faded, double start)
    {
        OptionFade fade = OptionFade.Of(Cutoff, written, "1000 Hz");
        Assert.Equal((faded, start), (fade.Faded, fade.Start));
    }

    [Fact]
    public void A_word_that_is_not_a_choice_fades_and_a_combo_kind_is_not_judged()
    {
        SectionRow shape = new("shape", "lfo1.shape", "squre", true, ["sine", "square"], string.Empty);
        Assert.Equal("squre: not a choice", OptionFade.Of(shape.Limits, shape.Value, "sine").Tip);
        SectionRow combo = new("sing", "sing", "anything", true, ["a", "b"], string.Empty) { Kind = "combo" };
        Assert.False(OptionFade.Of(combo.Limits, combo.Value, null).Faded);
    }

    [Fact]
    public void A_knob_of_a_section_writes_valid_values_at_both_ends()
    {
        // the lfo rate (0.001 to 200 Hz) wrote "rate 0 Hz" at the left end of the knob, which the build refuses (AMP5351)
        SectionRow rate = new("rate", "lfo1.rate", string.Empty, false, null, string.Empty, "Hz", 0.001, 200);
        Assert.Equal("0.001", OptionValues.NearestText(rate.Limits, LogScale.ToValue(0, 0.001, 200), 2));
        Assert.Equal("200", OptionValues.NearestText(rate.Limits, LogScale.ToValue(1, 0.001, 200), 0));
        Assert.Equal("40 Hz", EffectPanels.ValidWritten(new OptionLimits("number", 20, 20000, Unit: "Hz"), 39.6, 0));
        Assert.Equal("20000 Hz", EffectPanels.ValidWritten(new OptionLimits("number", 20, 20000, Unit: "Hz"), 25000, 0));
    }
}
