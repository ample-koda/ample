using Ample.Language;

namespace Ample.Serendipity.Tests;

public sealed class OptionCardLogicTests
{
    private static SectionRow Row(string name, bool written = false, string[]? choices = null, string? unit = null, double? min = null, double? max = null, string doc = "", string? def = null) =>
        new(name, "op1." + name, written ? "1" : string.Empty, written, choices, doc, unit, min, max, def);

    [Fact]
    public void Control_follows_choices_unit_and_range()
    {
        Assert.Equal(OptionControlKind.Toggle, OptionCardLogic.KindOf(Row("a", choices: ["on", "off"])));
        Assert.Equal(OptionControlKind.Segmented, OptionCardLogic.KindOf(Row("a", choices: ["a", "b", "c", "d", "e", "f"])));
        Assert.Equal(OptionControlKind.Dropdown, OptionCardLogic.KindOf(Row("a", choices: ["a", "b", "c", "d", "e", "f", "g"])));
        Assert.Equal(OptionControlKind.Slider, OptionCardLogic.KindOf(Row("a", unit: "%", min: 0, max: 100)));
        Assert.Equal(OptionControlKind.Slider, OptionCardLogic.KindOf(Row("a", unit: "ms", min: 0, max: 3600000)));
        Assert.Equal(OptionControlKind.Number, OptionCardLogic.KindOf(Row("a", unit: "cents", min: 0, max: 3600000)));
        Assert.Equal(OptionControlKind.Text, OptionCardLogic.KindOf(Row("a")));
    }

    [Fact]
    public void A_card_shows_written_added_and_default_options()
    {
        SectionRow[] rows = [Row("wave"), Row("ratio"), Row("detune", written: true), Row("fine"), Row("feedback")];
        Assert.Equal(["wave", "ratio", "detune", "feedback"], OptionCardLogic.Shown("op", rows, new HashSet<string> { "feedback" }, false).Select(r => r.Name));
        Assert.Equal(5, OptionCardLogic.Shown("op", rows, new HashSet<string>(), true).Count);
        Assert.Equal(["detune"], OptionCardLogic.Shown("x", rows, new HashSet<string>(), false).Select(r => r.Name));
    }

    [Fact]
    public void The_picker_searches_names_before_docs()
    {
        SectionRow[] rows = [Row("detune", doc: "Moves the pitch"), Row("tune", doc: "x"), Row("fine", doc: "A small tune step"), Row("wave", doc: "shape")];
        Assert.Equal(["tune", "detune", "fine"], OptionCardLogic.Search(rows, "tune").Select(r => r.Name));
        Assert.Equal(4, OptionCardLogic.Search(rows, "  ").Count);
        Assert.Empty(OptionCardLogic.Search(rows, "zzz"));
    }

    [Fact]
    public void The_menu_has_the_actions_that_apply()
    {
        Assert.Equal(["remove", "reset", "raw", "help"], OptionCardLogic.MenuActions(Row("a", written: true, doc: "d", def: "5"), false).Select(i => i.Id));
        Assert.Equal(["raw"], OptionCardLogic.MenuActions(Row("a"), false).Select(i => i.Id));
        Assert.Equal("Show controls", OptionCardLogic.MenuActions(Row("a"), true)[0].Text);
        Assert.Equal("Reset to 5", OptionCardLogic.MenuActions(Row("a", written: true, def: "5"), false)[1].Text);
    }

    [Fact]
    public void A_long_press_fires_once_after_500_ms_and_a_move_cancels_it()
    {
        LongPressTracker t = new();
        t.Start(10, 10, 1000);
        Assert.Equal(0.5, t.Progress(1250), 3);
        Assert.False(t.Due(1499));
        Assert.True(t.Due(1500));
        Assert.False(t.Due(1600));
        t.Start(10, 10, 0);
        Assert.True(t.Move(14, 14));
        Assert.False(t.Move(30, 10));
        Assert.False(t.Due(900));
        Assert.Equal(0, t.Progress(900));
    }

    [Fact]
    public void A_section_spec_without_options_has_no_envelope_and_no_choices()
    {
        SectionSpec bare = new("env", "Envelope", []);   // a template section written as a plain kind, or without "options"
        Assert.Null(bare.Options);
        Assert.False(OptionCardLogic.HasEnvelopeOptions(bare));
        Assert.False(OptionCardLogic.HasEnvelopeOptions(null));
        Assert.Null(OptionCardLogic.ChoicesOf(bare, "wave"));
        Assert.Null(OptionCardLogic.ChoicesOf(null, "wave"));
    }

    [Fact]
    public void A_section_spec_with_options_gives_the_envelope_and_the_choices()
    {
        SectionOption[] adsr = [new("attack", ""), new("decay", ""), new("sustain", ""), new("release", "")];
        Assert.True(OptionCardLogic.HasEnvelopeOptions(new SectionSpec("env", "Envelope", [], Options: adsr)));
        Assert.False(OptionCardLogic.HasEnvelopeOptions(new SectionSpec("env", "Envelope", [], Options: adsr[..3])));
        SectionOption wave = new("wave", "", "choice", ["sine", "saw"]);
        SectionSpec op = new("op", "Operator", [], Options: [wave, new SectionOption("level", "")]);
        Assert.Equal(["sine", "saw"], OptionCardLogic.ChoicesOf(op, "wave"));
        Assert.Null(OptionCardLogic.ChoicesOf(op, "level"));
        Assert.Null(OptionCardLogic.ChoicesOf(op, "missing"));
    }
}
