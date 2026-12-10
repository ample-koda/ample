namespace Ample.Serendipity.Tests;

/// <summary>K3, MIDI-learn (the twin of web/lib/midi-learn-model.mjs; written while builds were stopped, not run yet).</summary>
public sealed class KnobLearnTests
{
    private static readonly LearnTarget Cutoff = new("filter", "cutoff");
    private static readonly LearnTarget Mix = new("verb", "mix");

    [Fact]
    public void A_controller_is_bound_only_while_a_target_waits()
    {
        KnobLearnState state = new();
        Assert.Null(state.Hear(1, 21));
        state.Listen(Cutoff);
        Assert.Equal(Cutoff, state.Hear(1, 21));
        Assert.Null(state.Waiting);
        Assert.Equal(Cutoff, state.Lookup(1, 21));
        Assert.Null(state.Lookup(2, 21));   // another channel is another controller
    }

    [Fact]
    public void A_target_has_one_controller_and_a_controller_one_target()
    {
        KnobLearnState state = new();
        state.Listen(Cutoff);
        state.Hear(1, 21);
        state.Listen(Cutoff);
        state.Hear(1, 22);   // the target moves to the new controller
        Assert.Null(state.Lookup(1, 21));
        Assert.Equal("1:22", state.ControllerOf(Cutoff));
        state.Listen(Mix);
        state.Hear(1, 22);   // the controller moves to the new target
        Assert.Equal(Mix, state.Lookup(1, 22));
        Assert.Null(state.ControllerOf(Cutoff));
    }

    [Fact]
    public void The_bindings_survive_the_text_and_a_bad_text_starts_empty()
    {
        KnobLearnState state = new();
        state.Listen(Cutoff);
        state.Hear(3, 74);
        KnobLearnState back = new();
        back.Load(state.Serialize());
        Assert.Equal(Cutoff, back.Lookup(3, 74));
        back.Load("{not json");
        Assert.Empty(back.Bindings);
        back.Load("""{"17:1":{"block":"a","name":"b"},"1:128":{"block":"a","name":"b"},"1:5":{"block":"","name":"b"},"1:6":{"block":"a","name":"b"}}""");
        Assert.Equal(["1:6"], back.Bindings.Keys);   // channel 17, controller 128 and an empty block are left out
    }

    [Theory]
    [InlineData("1:21", "CC 21")]
    [InlineData("3:74", "CC 74 ch 3")]
    public void A_controller_label_names_the_channel_only_when_it_is_not_1(string key, string label)
    {
        Assert.Equal(label, KnobLearnState.Label(key));
    }

    [Fact]
    public void A_controller_value_is_spread_over_0_to_1()
    {
        Assert.Equal(0, KnobLearnState.CcToNorm(-5));
        Assert.Equal(1, KnobLearnState.CcToNorm(127));
        Assert.Equal(1, KnobLearnState.CcToNorm(300));
        Assert.Equal(64 / 127.0, KnobLearnState.CcToNorm(64), 9);
    }
}
