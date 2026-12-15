using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

public sealed class PluginControlHintsTests
{
    private static PluginParam Num(string control = "") => new("decay", "Decay", 0, 10, 2) { Control = control };

    private static PluginParam Choice(params string[] labels) => new("shape", "Shape", 0, labels.Length - 1, 0, labels) { Step = 1 };

    [Fact]
    public void Guess_knob_for_a_number_and_toggle_for_a_switch()
    {
        Assert.Equal("knob", PluginControlHints.Guess(Num()));
        Assert.Equal("toggle", PluginControlHints.Guess(new PluginParam("on", "On", 0, 1, 0) { Step = 1 }));
    }

    [Fact]
    public void Guess_wave_for_wave_names_and_rotary_for_other_choices()
    {
        Assert.Equal("wave", PluginControlHints.Guess(Choice("Sine", "Triangle", "Saw", "Square")));
        Assert.Equal("rotary", PluginControlHints.Guess(Choice("1/4", "1/8", "1/16")));
        Assert.Equal("rotary", PluginControlHints.Guess(Choice("Sine", "Warm")));
    }

    [Fact]
    public void The_plugins_own_control_is_a_hint_and_old_names_work()
    {
        Assert.Equal("fader", PluginControlHints.Resolve(Num("slider")).Kind);
        Assert.Equal("rotary", PluginControlHints.Resolve(Choice("a", "b", "c") with { Control = "choice" }).Kind);
    }

    [Fact]
    public void The_deepest_layer_wins()
    {
        ControlHint project = new("fader", "alt", "Project"), song = new(Label: "Song"), block = new("knob");
        ResolvedControl r = PluginControlHints.Resolve(Num(), project, song, block);
        Assert.Equal("knob", r.Kind);
        Assert.Equal("Song", r.Label);
        Assert.True(r.Alt);
        Assert.Equal("fader", PluginControlHints.Resolve(Num(), project, null, null).Kind);
    }

    [Fact]
    public void A_kind_that_does_not_fit_is_ignored()
    {
        Assert.Equal("knob", PluginControlHints.Resolve(Num(), new ControlHint("rotary")).Kind);
        Assert.Equal("rotary", PluginControlHints.Resolve(Choice("1/4", "1/8", "1/16"), new ControlHint("toggle")).Kind);
        Assert.Equal("fader", PluginControlHints.Resolve(Num(), new ControlHint("wave"), new ControlHint("fader")).Kind);
    }

    [Fact]
    public void Bounds_only_narrow()
    {
        ResolvedControl r = PluginControlHints.Resolve(Num(), new ControlHint(Min: 2, Max: 8), new ControlHint(Min: -5, Max: 40));
        Assert.Equal((0, 10), (r.Min, r.Max));
        r = PluginControlHints.Resolve(Num(), new ControlHint(Min: 2, Max: 8));
        Assert.Equal((2, 8), (r.Min, r.Max));
        r = PluginControlHints.Resolve(Num(), new ControlHint(Min: 9, Max: 3));
        Assert.Equal((0, 10), (r.Min, r.Max));
    }

    [Fact]
    public void Scale_is_kept_between_the_limits_and_the_group_is_taken_from_the_deepest_layer()
    {
        ResolvedControl r = PluginControlHints.Resolve(Num(), new ControlHint(Scale: 5, Group: "Project"), new ControlHint(Group: "Block"));
        Assert.Equal((1.5, "Block"), (r.Scale, r.Group));
        Assert.Equal(0.75, PluginControlHints.Resolve(Num(), new ControlHint(Scale: 0.1)).Scale);
        Assert.Equal((1.0, (string?)null), (PluginControlHints.Resolve(Num()).Scale, PluginControlHints.Resolve(Num()).Group));
    }

    [Fact]
    public void The_tint_comes_from_the_deepest_layer_and_a_bad_one_is_ignored()
    {
        Assert.Equal("cyan", PluginControlHints.Resolve(Num(), new ControlHint(Color: "pink"), new ControlHint(Color: "Cyan")).Color);
        Assert.Equal("#ff8800", PluginControlHints.Resolve(Num(), new ControlHint(Color: "#FF8800")).Color);
        Assert.Equal("pink", PluginControlHints.Resolve(Num(), new ControlHint(Color: "pink"), new ControlHint(Color: "mauve")).Color);
        Assert.Null(PluginControlHints.Resolve(Num()).Color);
    }

    [Fact]
    public void The_word_default_drops_the_layers_before_it()
    {
        ResolvedControl r = PluginControlHints.Resolve(Num(), new ControlHint(Kind: "fader", Color: "pink", Group: "A", Scale: 1.5),
            new ControlHint(Reset: true, Color: "cyan"));
        Assert.Equal("cyan", r.Color);
        Assert.Null(r.Group);
        Assert.Equal(1, r.Scale);
        Assert.Equal("knob", r.Kind);
    }

    [Fact]
    public void Defaults_without_layers()
    {
        ResolvedControl r = PluginControlHints.Resolve(Num());
        Assert.Equal(("knob", false, "Decay", 0.0, 10.0), (r.Kind, r.Alt, r.Label, r.Min, r.Max));
    }
}
