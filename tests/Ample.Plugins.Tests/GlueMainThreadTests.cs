using System.Text.Json.Nodes;
using Ample.Plugins.Glue;

namespace Ample.Plugins.Tests;

/// <summary>
/// The VST3 and the legacy side of the glue against plugins of our own (PLA-14): one thread makes the plugin, shows its window, keeps its state and ends it, and the thread
/// that renders is another one. The windows are made inside the window of messages, so none is on the screen.
/// </summary>
[Collection("Glue (one plugin per process)")]
public sealed class GlueMainThreadTests
{
    [WindowsFact("the window of a VST3 plugin is one of Windows")]
    public void One_thread_makes_a_VST3_plugin_shows_its_window_keeps_its_state_and_ends_it()
    {
        nint factory = FakeVst3Plugin.Fresh();
        using (GlueOnPipes glue = new("vst3", () => Vst3Backend.OpenFactory(factory)))
        {
            Use(glue);
            glue.Block(Tone(0.5));
            Assert.True(SpinWait.SpinUntil(() => FakeVst3Plugin.Shown is 0.5, TimeSpan.FromSeconds(20)), "the window does not show the value of the song");
            End(glue);
        }

        OneMain(FakeVst3Plugin.Mains, FakeVst3Plugin.Renderers.Keys, ["activate", "close window", "create", "destroy", "open window", "state", "value with a window"]);
    }

    [WindowsFact("the window of a legacy plugin is one of Windows")]
    public void One_thread_makes_a_legacy_plugin_shows_its_window_keeps_its_state_and_ends_it()
    {
        nint entry = FakeLegacyPlugin.Fresh();
        using (GlueOnPipes glue = new("legacy", () => LegacyBackend.OpenEntry(entry)))
        {
            Use(glue);
            glue.Send(new JsonObject { ["type"] = "reset" });
            glue.Block([]);
            Assert.Equal(1, FakeLegacyPlugin.Cleared);
            End(glue);
        }

        OneMain(FakeLegacyPlugin.Mains, FakeLegacyPlugin.Renderers.Keys, ["activate", "close window", "create", "destroy", "idle", "open", "open window", "state"]);
    }

    [Fact]
    public void Without_a_window_the_controller_of_a_VST3_plugin_has_the_value_before_the_block()
    {
        nint factory = FakeVst3Plugin.Fresh();
        using GlueOnPipes glue = new("vst3", () => Vst3Backend.OpenFactory(factory));
        glue.Block(Tone(0.5));
        Assert.Equal(0.5, FakeVst3Plugin.Shown);
        Assert.Equal([(7u, 0.5)], Assert.Single(FakeVst3Plugin.Blocks));
    }

    // PLA-24: the tests closed the pipe while the glue still read it, and now and then the whole test program ended
    [Fact]
    public void The_pipe_stays_open_until_a_glue_that_is_late_has_read_its_end()
    {
        nint factory = FakeVst3Plugin.Fresh();
        using (GlueOnPipes glue = new("vst3", () => Vst3Backend.OpenFactory(factory), readsLate: 100)) glue.Block(Tone(0.5));   // Dispose looks at the pipe
        Assert.Single(FakeVst3Plugin.Blocks);
    }

    [Fact]
    public void The_VST3_host_of_ample_3_keeps_its_one_thread()
    {
        nint factory = FakeVst3Plugin.Fresh();
        using MemoryStream input = new(), output = new();
        Wire wire = new(Stream.Null, input);
        wire.Send(new JsonObject { ["type"] = "hello" });
        wire.Send(new JsonObject { ["type"] = "setup" });
        wire.Send(new JsonObject { ["type"] = "end" });
        input.Position = 0;
        Assert.Equal(0, Ample.Plugins.Glue.Program.Serve("vst3", () => Vst3Backend.OpenFactory(factory), input, output, oneThread: true));
        Assert.Equal(Environment.CurrentManagedThreadId, FakeVst3Plugin.Mains["create"]);
        Assert.Equal(Environment.CurrentManagedThreadId, FakeVst3Plugin.Mains["destroy"]);
    }

    [WindowsFact("the window of a VST3 plugin is one of Windows")]
    public void An_undone_value_shows_in_the_window_of_a_VST3_plugin_while_no_block_comes()
    {
        nint factory = FakeVst3Plugin.Fresh();
        using GlueOnPipes glue = new("vst3", () => Vst3Backend.OpenFactory(factory));
        glue.OpenWindow();
        glue.Wait("gui.size");
        glue.Send(new JsonObject { ["type"] = "param", ["id"] = "7", ["value"] = 0.25 });
        Assert.True(SpinWait.SpinUntil(() => FakeVst3Plugin.Shown is 0.25, TimeSpan.FromSeconds(20)), "the window does not show the value");
        End(glue);
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 2)]
    public void A_VST3_plugin_hears_whether_it_plays_live_or_renders_a_build(bool live, int mode)
    {
        nint factory = FakeVst3Plugin.Fresh();
        using GlueOnPipes glue = new("vst3", () => Vst3Backend.OpenFactory(factory), live ? new JsonObject { ["live"] = true } : null);
        glue.Block([]);
        Assert.Equal([mode, mode], FakeVst3Plugin.Modes);
    }

    [Theory]
    [InlineData(true, 0.75)]
    [InlineData(false, 0.5)]
    public void What_the_sound_of_a_VST3_plugin_changes_itself_reaches_its_controller_while_it_plays_live(bool live, double shown)
    {
        nint factory = FakeVst3Plugin.Fresh();
        using GlueOnPipes glue = new("vst3", () => Vst3Backend.OpenFactory(factory), new JsonObject { ["live"] = live });
        FakeVst3Plugin.Own.Enqueue((7, 0.6));
        FakeVst3Plugin.Own.Enqueue((7, 0.75));
        glue.Block(Tone(0.5));
        Assert.Equal(shown, FakeVst3Plugin.Shown);
    }

    [WindowsFact("the window of a VST3 plugin is one of Windows")]
    public void What_the_sound_changes_reaches_an_open_window_on_the_thread_of_the_window()
    {
        nint factory = FakeVst3Plugin.Fresh();
        using (GlueOnPipes glue = new("vst3", () => Vst3Backend.OpenFactory(factory), new JsonObject { ["live"] = true }))
        {
            glue.OpenWindow();
            glue.Wait("gui.size");
            FakeVst3Plugin.Own.Enqueue((7, 0.75));
            glue.Block(Tone(0.5));
            Assert.True(SpinWait.SpinUntil(() => FakeVst3Plugin.Shown is 0.75, TimeSpan.FromSeconds(20)), "the window does not show what the sound changed");
            End(glue);
        }

        Assert.Equal(FakeVst3Plugin.Mains["open window"], FakeVst3Plugin.Mains["value with a window"]);
    }

    [WindowsFact("the window of a VST3 plugin is one of Windows")]
    public void A_preset_of_a_VST3_plugin_is_said_and_the_state_has_the_value_of_every_knob()
    {
        nint factory = FakeVst3Plugin.Fresh();
        using GlueOnPipes glue = new("vst3", () => Vst3Backend.OpenFactory(factory), new JsonObject { ["live"] = true });
        glue.OpenWindow();
        glue.Wait("gui.size");
        FakeVst3Plugin.Choose(0.125);
        FakeVst3Plugin.Restart(4);
        glue.Wait("stateDirty");
        Assert.Equal(0.125, (double?)State(glue)["values"]!["7"]);
        End(glue);
    }

    [Fact]
    public void Another_page_of_a_VST3_window_gives_the_state_of_before_and_another_sound_keeps_the_page()
    {
        nint factory = FakeVst3Plugin.Fresh();
        string? first, page, sound;
        using (GlueOnPipes glue = new("vst3", () => Vst3Backend.OpenFactory(factory)))
        {
            first = (string?)State(glue)["data"];
            FakeVst3Plugin.Page = [10];
            page = (string?)State(glue)["data"];
            FakeVst3Plugin.Sound = [4, 5];
            sound = (string?)State(glue)["data"];
        }

        Assert.Equal(first, page);
        Assert.NotEqual(first, sound);
        factory = FakeVst3Plugin.Fresh();
        using GlueOnPipes again = new("vst3", () => Vst3Backend.OpenFactory(factory), new JsonObject { ["state"] = sound });
        Assert.Equal([4, 5], FakeVst3Plugin.Sound);
        Assert.Equal([10], FakeVst3Plugin.Page);
        Assert.Equal(sound, (string?)State(again)["data"]);
    }

    [Fact]
    public void A_state_of_a_VST3_plugin_from_before_the_page_was_kept_loads_and_comes_back_as_it_was()
    {
        nint factory = FakeVst3Plugin.Fresh();
        string old = Convert.ToBase64String([6, 7, 8]);
        using GlueOnPipes glue = new("vst3", () => Vst3Backend.OpenFactory(factory), new JsonObject { ["state"] = old });
        Assert.Equal([6, 7, 8], FakeVst3Plugin.Sound);
        Assert.Equal([9], FakeVst3Plugin.Page);
        Assert.Equal(old, (string?)State(glue)["data"]);
    }

    [Theory]
    [InlineData(true, 2)]
    [InlineData(false, 1)]
    public void A_VST3_plugin_with_another_latency_is_switched_off_and_on_while_it_plays_live_and_not_in_a_build(bool live, int started)
    {
        nint factory = FakeVst3Plugin.Fresh();
        using GlueOnPipes glue = new("vst3", () => Vst3Backend.OpenFactory(factory), new JsonObject { ["live"] = live });
        Assert.Equal(0, (int?)glue.Ready["latency"]);
        FakeVst3Plugin.Restart(8);   // the same latency: its sound is not cut for that
        glue.Block([]);
        Assert.Equal(1, FakeVst3Plugin.Started);
        FakeVst3Plugin.Late = 32;
        FakeVst3Plugin.Restart(8);
        glue.Send(new JsonObject { ["type"] = "process", ["frames"] = 64, ["events"] = new JsonArray() });
        if (live) Assert.Equal(32, (int?)glue.Wait("latency")["latency"]);
        glue.Block([]);
        Assert.Equal(started, FakeVst3Plugin.Started);
    }

    // Pins: a plugin that plays on with other values says the latency it has then, or that it does not know it when it asks to be switched off and on
    [Theory]
    [InlineData(false, 32)]
    [InlineData(true, -1)]
    public void A_VST3_plugin_that_gets_other_values_says_its_latency(bool asks, int said)
    {
        nint factory = FakeVst3Plugin.Fresh();
        using GlueOnPipes glue = new("vst3", () => Vst3Backend.OpenFactory(factory));
        glue.Block([]);
        FakeVst3Plugin.Late = 32;
        if (asks) FakeVst3Plugin.Restart(8);
        glue.Send(new JsonObject { ["type"] = "settle", ["params"] = new JsonObject { ["7"] = 0.5 } });
        Assert.Equal(said, (int?)glue.Wait("settled")["latency"]);
        Assert.Equal(1, FakeVst3Plugin.Started);
        glue.Block([]);
    }

    [WindowsFact("the window of a VST3 plugin is one of Windows")]
    public void A_window_that_opens_again_tells_its_size_again()
    {
        nint factory = FakeVst3Plugin.Fresh();
        using GlueOnPipes glue = new("vst3", () => Vst3Backend.OpenFactory(factory));
        for (int i = 0; i < 2; i++)
        {
            glue.OpenWindow();
            Assert.Equal(200, (int?)glue.Wait("gui.size")["width"]);
            End(glue);
        }
    }

    // the hand takes the knob, moves it and lets it go: only the move has a place. A 0 with the other two put the knob of a plugin at its lowest place
    [WindowsFact("the window of a VST3 plugin is one of Windows")]
    public void A_knob_of_a_VST3_window_that_is_let_go_says_the_gesture_and_no_place()
    {
        nint factory = FakeVst3Plugin.Fresh();
        using GlueOnPipes glue = new("vst3", () => Vst3Backend.OpenFactory(factory));
        glue.OpenWindow();
        glue.Wait("gui.size");
        FakeVst3Plugin.Move(0.8);
        List<(string? Gesture, double? Value)> said = [];
        for (int i = 0; i < 3; i++)
        {
            JsonObject edited = glue.Wait("edited");
            said.Add(((string?)edited["gesture"], (double?)edited["value"]));
        }

        Assert.Equal(["begin", string.Empty, "end"], said.Select(s => s.Gesture));
        Assert.Null(said[0].Value);
        Assert.NotNull(said[1].Value);
        Assert.NotEqual(0, said[1].Value);
        Assert.Null(said[2].Value);
        End(glue);
    }

    private static JsonObject State(GlueOnPipes glue)
    {
        glue.Send(new JsonObject { ["type"] = "state.get" });
        return glue.Wait("state");
    }

    private static JsonArray Tone(double value) => [new JsonObject { ["type"] = "param", ["at"] = 0, ["id"] = "7", ["value"] = value }];

    private static void Use(GlueOnPipes glue)
    {
        glue.OpenWindow();
        glue.Wait("gui.size");
        glue.Block([]);
        glue.Send(new JsonObject { ["type"] = "state.get" });
        string? state = (string?)glue.Wait("state")["data"];
        Assert.NotNull(state);
        glue.Send(new JsonObject { ["type"] = "state.set", ["data"] = state });
    }

    private static void End(GlueOnPipes glue)
    {
        glue.Send(new JsonObject { ["type"] = "gui.close" });
        glue.Wait("gui.closed");
    }

    private static void OneMain(IReadOnlyDictionary<string, int> mains, IEnumerable<int> renderers, string[] did)
    {
        Assert.Equal(did, mains.Keys.Where(k => k != "value").Order(StringComparer.Ordinal));
        int main = Assert.Single(mains.Where(m => m.Key != "value").Select(m => m.Value).Distinct());
        Assert.NotEqual(-1, main);
        Assert.NotEqual(main, Assert.Single(renderers));
    }
}
