using System.IO;
#if EXPERIMENTAL
using System.Text.Json.Nodes;
#endif
using Ample.Serendipity.MidiLive;
#if EXPERIMENTAL
using Ample.Serendipity.Performance;
#endif

namespace Ample.Serendipity.Tests.MidiLive;

/// <summary>M25 LK7: what the values of a knob mean, how it takes a parameter over, the commands, and the bindings in the project.</summary>
public sealed class KnobBindingTests
{
    private const double Step = 1 / 127.0;

    [Theory]
    [InlineData(KnobEncoding.Relative64, 65, 1)]
    [InlineData(KnobEncoding.Relative64, 63, -1)]
    [InlineData(KnobEncoding.Relative64, 64, 0)]
    [InlineData(KnobEncoding.Relative64, 67, 3)]
    [InlineData(KnobEncoding.Twos, 1, 1)]
    [InlineData(KnobEncoding.Twos, 127, -1)]
    [InlineData(KnobEncoding.Twos, 0, 0)]
    [InlineData(KnobEncoding.SignBit, 1, 1)]
    [InlineData(KnobEncoding.SignBit, 65, -1)]
    [InlineData(KnobEncoding.SignBit, 64, 0)]
    [InlineData(KnobEncoding.Absolute, 90, 0)]
    public void A_step_is_read_by_its_encoding(KnobEncoding encoding, int value, int ticks) => Assert.Equal(ticks, KnobEncodings.Ticks(value, encoding));

#if EXPERIMENTAL
    [Fact]
    public void A_jog_around_64_turns_the_right_way_and_an_old_binding_stays_twos_complement()
    {
        Assert.Equal(1, JogController.TicksOf(65, KnobEncoding.Relative64));   // B6: this was -63
        Assert.Equal(-1, JogController.TicksOf(63, KnobEncoding.Relative64));
        Assert.Equal(-63, JogController.TicksOf(65));
        MidiMap old = MidiMap.Parse(JsonNode.Parse("""{"version":1,"bindings":[{"kind":"cc","channel":0,"number":85,"target":"jog-a"}]}"""));
        Assert.Equal(KnobEncoding.Twos, Assert.Single(old.Bindings).Encoding);
        Assert.False(old.ToJson()["bindings"]![0]!.AsObject().ContainsKey("encoding"));
        MidiMap changed = MidiMap.Parse(old.WithEncoding(MidiTargets.JogA, KnobEncoding.Relative64).ToJson());
        Assert.Equal(KnobEncoding.Relative64, Assert.Single(changed.Bindings).Encoding);
    }
#endif

    [Theory]
    [InlineData(new[] { 65, 65, 65, 66, 65 }, KnobEncoding.Relative64)]
    [InlineData(new[] { 65, 65, 63, 63, 63 }, KnobEncoding.Relative64)]
    [InlineData(new[] { 1, 1, 1, 2, 1 }, KnobEncoding.Twos)]
    [InlineData(new[] { 1, 1, 127, 127, 127 }, KnobEncoding.Twos)]
    [InlineData(new[] { 1, 1, 65, 65, 65 }, KnobEncoding.SignBit)]
    [InlineData(new[] { 63, 64, 65, 66, 67 }, KnobEncoding.Absolute)]
    [InlineData(new[] { 65, 66, 67, 68, 69 }, KnobEncoding.Absolute)]
    [InlineData(new[] { 0, 1, 2, 3, 4 }, KnobEncoding.Absolute)]
    public void The_first_values_tell_the_encoding(int[] values, KnobEncoding expected)
    {
        EncodingGuess guess = new();
        KnobEncoding? told = null;
        for (int i = 0; i < values.Length; i++)
        {
            told = guess.See(values[i]);
            if (i < 3) Assert.Null(told);   // too early
        }

        Assert.Equal(expected, told);
    }

    [Fact]
    public void Pick_up_waits_until_the_knob_passes_the_parameter_and_again_after_the_mouse()
    {
        KnobFollower follow = new();
        KnobMode mode = KnobMode.Default;
        double at = 0.5;
        Assert.Null(Turn(follow, mode, 100, ref at));
        Assert.Null(Turn(follow, mode, 80, ref at));
        Assert.Equal(60 * Step, Turn(follow, mode, 60, ref at)!.Value, 9);   // from 80 to 60 it passed 63.5
        Assert.Equal(90 * Step, Turn(follow, mode, 90, ref at)!.Value, 9);
        at = 0.1;   // the mouse
        Assert.Null(Turn(follow, mode, 91, ref at));
        Assert.Equal(0.1, at);
        Assert.Equal(5 * Step, Turn(follow, mode, 5, ref at)!.Value, 9);
    }

    [Fact]
    public void Direct_jumps_and_scale_reaches_the_end_together_with_the_knob()
    {
        double at = 0.5;
        Assert.Equal(1.0, Turn(new KnobFollower(), new KnobMode(Takeover: KnobTakeover.Direct), 127, ref at)!.Value, 9);
        KnobFollower scale = new();
        KnobMode mode = new(Takeover: KnobTakeover.Scale);
        at = 0.5;
        Assert.Null(Turn(scale, mode, 27, ref at));   // the first value only says where the knob stands
        Assert.Equal(0.75, Turn(scale, mode, 77, ref at)!.Value, 9);   // 50 of the 100 steps left: half of the way left
        Assert.Equal(1.0, Turn(scale, mode, 127, ref at)!.Value, 9);
    }

    [Fact]
    public void Steps_move_from_where_the_parameter_is_and_small_steps_add_up_on_a_coarse_one()
    {
        KnobFollower follow = new();
        KnobMode mode = new(KnobEncoding.Relative64);
        double at = 0.5;
        Assert.Equal(0.5 + Step, Turn(follow, mode, 65, ref at)!.Value, 9);
        at = 0.2;   // the mouse
        Assert.Equal(0.2 - (2 * Step), Turn(follow, mode, 62, ref at)!.Value, 9);

        // a parameter with the places 0, 1/3, 2/3 and 1: it goes on after 22 steps (1/6 of the way is 21.2 steps)
        KnobFollower coarse = new();
        double place = 0;
        int steps = 0;
        while (place == 0 && steps < 100)
        {
            double next = coarse.Move("k", mode, 65, place)!.Value;
            place = Math.Round(next * 3) / 3;
            coarse.Landed("k", place);
            steps++;
        }

        Assert.Equal(22, steps);
    }

    [Fact]
    public void A_button_presses_once_also_when_it_sends_no_release()
    {
        CommandPress press = new();
        Assert.True(press.Is("k", 127));
        Assert.False(press.Is("k", 0));
        Assert.True(press.Is("k", 127));
        Assert.True(press.Is("k", 127));   // no release came between
        Assert.False(press.Is("k", 100));   // a knob that turns
    }

    [Fact]
    public void The_text_has_the_mode_only_when_it_is_not_the_default_and_reads_back()
    {
        KnobLearnState state = new();
        state.Load("""
            {"1:21":{"block":"a","name":"gain"},"1:22":{"block":"b","name":"mix","encoding":"relative64","takeover":"scale"},
             "1:115":{"command":"play"},"1:116":{"command":"not one"},"1:23":{"block":"c","name":"x","encoding":"odd"}}
            """);
        Assert.Equal(["1:21", "1:22", "1:115", "1:23"], state.Bindings.Keys);   // a text that is no word of an action is left out
        Assert.Equal(new KnobMode(KnobEncoding.Relative64, KnobTakeover.Scale), state.ModeOf("1:22"));
        Assert.Equal(KnobMode.Default, state.ModeOf("1:23"));
        Assert.Equal("play", state.Lookup(1, 115)!.Command);
        Assert.Equal("later (unknown action)", LearnTarget.For("later")!.Label);   // of a newer version: kept, and named as such
        Assert.Equal(
            """{"1:21":{"block":"a","name":"gain"},"1:22":{"block":"b","name":"mix","encoding":"relative64","takeover":"scale"},"1:115":{"command":"play"},"1:23":{"block":"c","name":"x"}}""",
            state.Serialize());
    }

    [Fact]
    public void A_controller_that_gets_another_target_starts_with_the_default_mode()
    {
        KnobLearnState state = new();
        state.Load("""{"1:22":{"block":"b","name":"mix","encoding":"twos"}}""");
        state.Listen(new LearnTarget("a", "gain"));
        state.Hear(1, 22);
        Assert.Equal(KnobMode.Default, state.ModeOf("1:22"));
    }

#if EXPERIMENTAL
    [Fact]
    public void The_bindings_of_the_settings_go_into_the_project_once_and_the_project_counts_first() => InProject(root =>
    {
        PerformanceStore.SaveKey(root, "snapshots", JsonValue.Create("kept"));
        PerformanceStore.SaveKey(root, "learn", JsonNode.Parse("""{"1:21":{"block":"web","name":"gain"}}"""));
        const string old = """{"1:21":{"block":"old","name":"mix"},"1:22":{"block":"old","name":"pan"},"1:23":{"block":"web","name":"gain"}}""";
        (KnobLearnState state, string? error) = LearnStore.Load(root, old, mayWrite: true);
        Assert.Null(error);
        Assert.Equal(["web.gain", "old.pan"], state.Bindings.Values.Select(t => t.Key));
        Assert.Equal(["1:21", "1:22"], PerformanceStore.LoadKey(root, "learn")!.AsObject().Select(p => p.Key));
        Assert.Equal("kept", PerformanceStore.LoadKey(root, "snapshots")!.GetValue<string>());

        state.Clear(new LearnTarget("old", "pan"));   // cleared later: the old copy does not come back
        LearnStore.Save(root, state);
        Assert.Equal(["1:21"], LearnStore.Load(root, old, mayWrite: true).State.Bindings.Keys);
    });
#endif

    [Fact]
    public void A_project_that_is_only_looked_at_has_the_old_bindings_and_is_not_written() => InProject(root =>
    {
        const string old = """{"1:22":{"block":"old","name":"pan"}}""";
        Assert.Equal(["1:22"], LearnStore.Load(root, old, mayWrite: false).State.Bindings.Keys);
        Assert.False(File.Exists(Path.Combine(root, ".ample", "ui-state.json")));
    });

    private static double? Turn(KnobFollower follow, KnobMode mode, int value, ref double at)
    {
        double? next = follow.Move("k", mode, value, at);
        if (next is { } place)
        {
            at = place;
            follow.Landed("k", place);
        }

        return next;
    }

    private static void InProject(Action<string> body)
    {
        string root = Directory.CreateTempSubdirectory("ample-learn-").FullName;
        try
        {
            body(root);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
