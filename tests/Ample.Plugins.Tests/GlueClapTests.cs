using System.Text.Json.Nodes;
using Ample.Plugins.Glue;

namespace Ample.Plugins.Tests;

/// <summary>
/// The CLAP side of the glue against a plugin of our own (PLA-5, findings Q2 and C1): which thread asks the plugin what while its window is open, and that no note and no
/// move of a knob is lost. No window is shown: the plugin only says it has one.
/// </summary>
[Collection("Glue (one plugin per process)")]
public sealed class GlueClapTests
{
    private const int Param = 5;

    [Fact]
    public void Every_event_of_a_block_reaches_the_plugin_in_order()
    {
        using ClapBackend glue = Opened();
        List<Ev> events = [new(0, "on", 60, 127, string.Empty, 0)];
        for (int i = 0; i < 5000; i++) events.Add(new Ev(1 + (i / 10), "param", 0, 0, "7", i / 5000.0));
        events.Add(new Ev(511, "off", 60, 0, string.Empty, 0));
        for (int i = 0; i < 5000; i++) glue.SetParam("7", i);   // they wait for the block: the last one counts

        glue.Process(512, events, null, null, new float[1024]);

        (int Type, int Number, double Value)[] got = Assert.Single(FakeClapPlugin.Blocks);
        Assert.Equal(5003, got.Length);
        Assert.Equal([(Param, 7, 4999.0), (0, 60, 1.0)], got[..2]);
        Assert.Equal(Enumerable.Range(0, 5000).Select(i => (Param, 7, i / 5000.0)), got[2..^1]);
        Assert.Equal((1, 60, 0.0), got[^1]);
    }

    [Fact]
    public void A_move_the_plugin_tells_while_it_renders_reaches_the_host()
    {
        using ClapBackend glue = Opened();
        List<(string Id, double Value)> told = [];
        Assert.True(glue.OpenWindow("Test", 0, false, (id, value, _) => told.Add((id, value!.Value)), () => { }));
        FakeClapPlugin.Moves.Enqueue((7, 0.25));
        glue.Process(64, [], null, null, new float[128]);
        glue.Idle();
        Assert.Equal([("7", 0.25)], told);
    }

    // Pins: Odin 2 tells all its 256 parameters again after a state was loaded, with the values they have; each became a line in the song
    [Fact]
    public void A_value_the_host_has_already_is_no_move_and_a_knob_that_comes_back_is()
    {
        using ClapBackend glue = Opened();
        List<double> told = [];
        FakeClapPlugin.Has = 0.3;
        glue.OpenWindow("Test", 0, false, (_, value, _) => told.Add(value!.Value), () => { });
        Tells(0.3);
        FakeClapPlugin.Has = 0.4;
        glue.SetState([1]);
        Tells(0.4);
        Tells(0.4f);   // a plugin keeps it as a float
        Assert.Empty(told);
        glue.Process(64, [new Ev(0, "param", 0, 100, "7", 0.6)], null, null, new float[128]);
        Tells(0.6);
        Assert.Empty(told);
        Tells(0.7);
        Tells(0.6);
        Assert.Equal([0.7, 0.6], told);
        FakeClapPlugin.Has = 0.6;
        FakeClapPlugin.Rescan();   // CHOW Tape Model asks for it when its window opens
        Tells(0.6);
        Assert.Equal([0.7, 0.6], told);
        FakeClapPlugin.Has = 0.2;   // a preset changed it without a word
        FakeClapPlugin.Rescan();
        Tells(0.6);
        Assert.Equal([0.7, 0.6, 0.6], told);

        void Tells(double value)
        {
            FakeClapPlugin.Moves.Enqueue((7, value));
            glue.Process(64, [], null, null, new float[128]);
            glue.Idle();
        }
    }

    [Fact]
    public void The_last_move_before_the_window_closes_reaches_the_host_and_none_comes_back_in_the_next_window()
    {
        using ClapBackend glue = Opened();
        List<double> first = [], second = [];
        glue.OpenWindow("Test", 0, false, (_, value, _) => first.Add(value!.Value), () => { });
        FakeClapPlugin.Moves.Enqueue((7, 0.5));
        glue.Process(64, [], null, null, new float[128]);
        glue.CloseWindow();
        FakeClapPlugin.Moves.Enqueue((7, 0.75));   // no window: nobody moved a knob
        glue.Process(64, [], null, null, new float[128]);
        glue.OpenWindow("Test", 0, false, (_, value, _) => second.Add(value!.Value), () => { });
        glue.Idle();
        Assert.Equal([0.5], first);
        Assert.Empty(second);
    }

    // clap.render: 1 is offline; it is said before the plugin is activated, and never to one that must run in real time
    [Theory]
    [InlineData("offline", false, true)]
    [InlineData("offline", true, false)]
    [InlineData("live", false, false)]
    [InlineData("", false, false)]
    public void A_build_tells_the_plugin_that_it_renders(string word, bool needsRealTime, bool told)
    {
        nint entry = FakeClapPlugin.Fresh();
        FakeClapPlugin.NeedsRealTime = needsRealTime;
        JsonObject setup = word.Length == 0 ? [] : new JsonObject { [word] = true };
        using (GlueOnPipes glue = new("clap", () => ClapBackend.OpenEntry(entry), setup)) glue.Block([]);
        string[] order = [.. FakeClapPlugin.Order.Where(o => o == "activate" || o.StartsWith("render", StringComparison.Ordinal))];
        Assert.Equal(told ? ["render 1", "activate"] : ["activate"], order);
        if (told) Assert.Equal(FakeClapPlugin.Mains["activate"], FakeClapPlugin.Mains["render 1"]);
    }

    // Pins: CHOW Tape Model forgot its azimuth when it was activated again after it got the value
    [Fact]
    public void Other_values_reach_a_plugin_that_plays_on_and_it_is_not_activated_again()
    {
        nint entry = FakeClapPlugin.Fresh();
        using GlueOnPipes glue = new("clap", () => ClapBackend.OpenEntry(entry));
        glue.Block([]);
        FakeClapPlugin.Blocks.Clear();
        glue.Send(new JsonObject { ["type"] = "settle", ["params"] = new JsonObject { ["7"] = 0.5 } });
        Assert.Equal(0, (int?)glue.Wait("settled")["latency"]);
        Assert.Equal([(Param, 7, 0.5)], Assert.Single(FakeClapPlugin.Blocks));
        Assert.Equal(1, FakeClapPlugin.Order.Count(o => o == "activate"));
        glue.Block([]);
    }

    [Fact]
    public void An_extension_is_asked_for_once()
    {
        using ClapBackend glue = Opened();
        int before = FakeClapPlugin.Asked;
        glue.OpenWindow("Test", 0, false, (_, _, _) => { }, () => { });
        for (int i = 0; i < 20; i++)
        {
            glue.Idle();
            glue.Process(64, [], null, null, new float[128]);
        }

        Assert.Equal((0, 0), (glue.Latency, glue.Tail));
        Assert.Equal(before, FakeClapPlugin.Asked);
    }

    [Fact]
    public void While_the_window_is_open_only_the_thread_that_renders_asks_for_events()
    {
        using GlueOnPipes glue = Started();
        Show(glue);
        int sent = 0;
        // the window has a turn every 15 ms: blocks go on until it had some
        Assert.True(SpinWait.SpinUntil(
            () =>
            {
                glue.Block(new JsonArray(On(60), Off(60)));
                sent++;
                return FakeClapPlugin.Turns >= 10;
            },
            TimeSpan.FromSeconds(20)), "the window had no turn");
        // and now nothing plays: the glue asks for the moves itself
        Assert.True(SpinWait.SpinUntil(() => !FakeClapPlugin.Flushers.IsEmpty, TimeSpan.FromSeconds(20)), "no flush");

        Assert.Equal(FakeClapPlugin.Renderers.Keys, FakeClapPlugin.Flushers.Keys);
        Assert.Equal(0, FakeClapPlugin.AtOnce);
        Assert.Equal(sent, FakeClapPlugin.Blocks.Count);
        Assert.All(FakeClapPlugin.Blocks, b => Assert.Equal([(0, 60), (1, 60)], b.Select(e => (e.Type, e.Number))));
    }

    [Fact]
    public void One_thread_makes_the_plugin_shows_its_window_keeps_its_state_and_ends_it()
    {
        // a plugin made on one thread and shown from another can wait for itself for good: the window of Surge XT did not open
        using (GlueOnPipes glue = Started())
        {
            Show(glue);
            glue.Block([]);
            glue.Send(new JsonObject { ["type"] = "state.get" });
            glue.Wait("state");
            glue.Send(new JsonObject { ["type"] = "state.set", ["data"] = "AAAA" });
            glue.Send(new JsonObject { ["type"] = "gui.close" });
            glue.Wait("gui.closed");
        }

        Assert.Equal(["activate", "close window", "create", "destroy", "open window", "state"], FakeClapPlugin.Mains.Keys.Order());
        int main = Assert.Single(FakeClapPlugin.Mains.Values.Distinct());
        Assert.NotEqual(-1, main);
        int renders = Assert.Single(FakeClapPlugin.Renderers.Keys);
        Assert.NotEqual(main, renders);
        Assert.Equal([renders, renders], FakeClapPlugin.StartStop);
    }

    [Fact]
    public void While_a_menu_of_the_plugin_is_open_the_blocks_go_on_and_the_state_is_given_later()
    {
        using ManualResetEventSlim closes = new();
        using GlueOnPipes glue = Started();
        Show(glue);
        FakeClapPlugin.Menu = closes;
        try
        {
            Assert.True(SpinWait.SpinUntil(() => FakeClapPlugin.Mains.ContainsKey("menu"), TimeSpan.FromSeconds(20)), "the menu did not open");
            glue.Send(new JsonObject { ["type"] = "state.get" });
            JsonObject busy = glue.Wait("state");
            Assert.True((bool?)busy["busy"]);
            Assert.Null(busy["data"]);
            glue.Send(new JsonObject { ["type"] = "state.set", ["data"] = "AAAA" });
            glue.Block([]);   // would not come: the main thread is held

            // the sound waits for each question: a short while, not 100 ms every time
            long before = Environment.TickCount64;
            for (int i = 0; i < 20; i++)
            {
                glue.Send(new JsonObject { ["type"] = "state.get" });
                Assert.True((bool?)glue.Wait("state")["busy"]);
            }

            Assert.InRange(Environment.TickCount64 - before, 0, 1500);
            Assert.False(FakeClapPlugin.Mains.ContainsKey("state"));
        }
        finally
        {
            FakeClapPlugin.Menu = null;
            closes.Set();
        }

        // the state that was given waited for the menu; the question that was given up did not come after all, and a new one is answered
        Assert.True(SpinWait.SpinUntil(() => FakeClapPlugin.Mains.ContainsKey("state"), TimeSpan.FromSeconds(20)), "the state was not loaded");
        glue.Send(new JsonObject { ["type"] = "state.get" });
        Assert.NotNull(glue.Wait("state")["data"]);
    }

    [Fact]
    public void A_plugin_that_says_at_its_end_that_its_window_closed_is_not_told_on()
    {
        int closed = 0;
        ClapBackend glue = Opened();
        FakeClapPlugin.ClosesAtTheEnd = true;
        glue.OpenWindow("Test", 0, false, (_, _, _) => { }, () => closed++);
        glue.Dispose();
        Assert.Equal(1, FakeClapPlugin.Mains.Count(m => m.Key == "destroy"));
        Assert.Equal(0, closed);
    }

    [Fact]
    public void A_move_just_before_the_host_closes_the_window_is_told_before_it_is_closed()
    {
        using GlueOnPipes glue = Started();
        Show(glue);
        FakeClapPlugin.Moves.Enqueue((7, 0.6));
        glue.Send(new JsonObject { ["type"] = "gui.close" });
        Assert.Equal(0.6, (double)glue.Wait("edited")["value"]!);
        glue.Wait("gui.closed");
    }

    // Pins: a state that waited for a menu of the plugin loaded over a value that was set after it
    [Fact]
    public void A_value_that_is_set_while_the_state_waits_goes_over_the_state()
    {
        using ManualResetEventSlim closes = new();
        using GlueOnPipes glue = Started();
        Show(glue);
        FakeClapPlugin.Menu = closes;
        try
        {
            Assert.True(SpinWait.SpinUntil(() => FakeClapPlugin.Mains.ContainsKey("menu"), TimeSpan.FromSeconds(20)), "the menu did not open");
            glue.Send(new JsonObject { ["type"] = "state.set", ["data"] = "AAAA" });
            glue.Send(new JsonObject { ["type"] = "param", ["id"] = "7", ["value"] = 0.6 });
            glue.Block([]);
            Assert.False(FakeClapPlugin.Mains.ContainsKey("state"));
        }
        finally
        {
            FakeClapPlugin.Menu = null;
            closes.Set();
        }

        Assert.True(SpinWait.SpinUntil(() => FakeClapPlugin.Mains.ContainsKey("state"), TimeSpan.FromSeconds(20)), "the state was not loaded");
        glue.Send(new JsonObject { ["type"] = "state.get" });   // answered after the state was loaded whole
        Assert.NotNull(glue.Wait("state")["data"]);
        FakeClapPlugin.Blocks.Clear();
        glue.Block([]);
        Assert.Contains(FakeClapPlugin.Blocks.SelectMany(b => b), change => (change.Number, change.Value) == (7, 0.6));
    }

    [Fact]
    public void A_move_reaches_the_host_when_nothing_plays_and_is_not_given_back_to_the_plugin()
    {
        using GlueOnPipes glue = Started();
        Show(glue);
        FakeClapPlugin.Moves.Enqueue((7, 0.4));
        JsonObject edited = glue.Wait("edited");
        Assert.Equal(("7", 0.4), ((string)edited["id"]!, (double)edited["value"]!));

        // the plugin has the value: given back a block later, it would undo a newer move
        glue.Block([]);
        Assert.Empty(Assert.Single(FakeClapPlugin.Blocks));
    }

    // Pins: a window that draws without a rest (CHOW Tape Model) kept the thread of the window for itself: its moves were never told and its state was never given
    [WindowsTheory("the messages are those of Windows")]
    [InlineData(0.6)]
    public void A_window_that_never_rests_still_tells_its_moves_and_gives_its_state(double value)
    {
        using GlueOnPipes glue = Started();
        FakeClapPlugin.Restless = true;
        try
        {
            Show(glue);
            FakeClapPlugin.Moves.Enqueue((7, value));
            Assert.Equal(value, (double)glue.Wait("edited")["value"]!);
            glue.Send(new JsonObject { ["type"] = "state.get" });
            Assert.Null(glue.Wait("state")["busy"]);
        }
        finally
        {
            FakeClapPlugin.Restless = false;
        }
    }

    // Pins: the host hears whether the window is there. A plugin that is in the frame and says no to show (Odin 2) has its window; one that does neither has none
    [WindowsTheory("the frame is a window of Windows")]
    [InlineData(true, false, "gui.opened")]
    [InlineData(false, true, "gui.opened")]
    [InlineData(false, false, "gui.closed")]
    public void The_host_hears_whether_the_window_of_a_plugin_is_there(bool takes, bool shows, string hears)
    {
        using GlueOnPipes glue = Started();
        FakeClapPlugin.Embeds = (true, takes, shows);
        glue.OpenWindow();
        glue.Wait(hears);
        if (hears == "gui.opened") Assert.Equal(320, (int)glue.Wait("gui.size")["width"]!);
    }

    private static ClapBackend Opened()
    {
        ClapBackend glue = ClapBackend.OpenEntry(FakeClapPlugin.Fresh());
        glue.Setup(44100, 512, 120);
        glue.StartRendering();
        return glue;
    }

    private static GlueOnPipes Started()
    {
        nint entry = FakeClapPlugin.Fresh();
        return new GlueOnPipes("clap", () => ClapBackend.OpenEntry(entry));
    }

    // this window floats: the plugin says it has one, and none is made
    private static void Show(GlueOnPipes glue)
    {
        glue.Send(new JsonObject { ["type"] = "gui.open", ["title"] = "Test" });
        Assert.True(SpinWait.SpinUntil(() => FakeClapPlugin.Turns > 0, TimeSpan.FromSeconds(20)), "the window did not open");
    }

    private static JsonObject On(int note) => new JsonObject { ["type"] = "on", ["at"] = 0, ["note"] = note, ["velocity"] = 100 };

    private static JsonObject Off(int note) => new JsonObject { ["type"] = "off", ["at"] = 60, ["note"] = note };
}
