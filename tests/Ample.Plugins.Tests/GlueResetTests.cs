using System.Globalization;
using System.Text.Json.Nodes;
using Ample.Plugins.Glue;

namespace Ample.Plugins.Tests;

/// <summary>
/// A jump in the song: the glue clears a plugin where it stands. No note plays on, what rings runs out unheard, and only a plugin that does not get silent is started again.
/// </summary>
[Collection("Glue (one plugin per process)")]
public sealed class GlueResetTests
{
    private const int Second = 44100;

    public static TheoryData<string> Formats => ["clap", "vst3"];

    [Theory]
    [MemberData(nameof(Formats))]
    public void A_note_that_is_held_at_a_jump_does_not_play_on(string format)
    {
        using GlueOnPipes glue = Start(format);
        Assert.Equal(0.5f, glue.Block(On(60))[^2]);
        Jump(glue);
        Assert.All(glue.Block([]), v => Assert.Equal(0, v));
        Assert.Equal(0.5f, glue.Block(On(64))[^2]);
        Assert.Equal(1, Made(format));
    }

    [WindowsFact("the window of a VST3 plugin is one of Windows")]
    public void A_note_that_is_held_does_not_play_on_in_a_VST3_plugin_with_its_window_open()
    {
        using GlueOnPipes glue = Start("vst3");
        glue.OpenWindow();
        glue.Wait("gui.size");
        glue.Block(On(60));
        Jump(glue);
        Assert.All(glue.Block([]), v => Assert.Equal(0, v));
        Assert.Equal(1, FakeVst3Plugin.Made);
        glue.Send(new JsonObject { ["type"] = "gui.close" });
        glue.Wait("gui.closed");
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public void An_echo_of_the_plugin_runs_out_before_the_new_place(string format)
    {
        using GlueOnPipes glue = Start(format);
        Voice(format).Tail = 3 * Second;
        glue.Block(On(60));
        Jump(glue);
        Assert.All(glue.Block([]), v => Assert.Equal(0, v));
        Assert.Equal(1, Made(format));
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public void A_plugin_that_does_not_get_silent_is_started_again_and_at_the_next_jump_at_once(string format)
    {
        using GlueOnPipes glue = Start(format);
        Voice(format).Drones = true;
        glue.Block([]);
        Jump(glue);
        glue.Block([]);
        Assert.Equal(2, Made(format));
        int before = Blocks(format);
        Jump(glue);
        glue.Block([]);
        Assert.Equal((3, before + 1), (Made(format), Blocks(format)));   // nothing was tried first
    }

    [Fact]
    public void A_VST3_plugin_that_is_started_again_and_one_that_ends_are_let_go()
    {
        using (GlueOnPipes glue = Start("vst3"))
        {
            int one = FakeVst3Plugin.References;
            Assert.True(one > 0);
            FakeVst3Plugin.Voice.Drones = true;
            for (int i = 0; i < 5; i++) Jump(glue);
            glue.Block([]);
            Assert.Equal((6, one), (FakeVst3Plugin.Made, FakeVst3Plugin.References));
        }

        Assert.Equal(0, FakeVst3Plugin.References);
    }

    // Pins: CHOW Tape Model as VST3 lost the sound of its azimuth at every jump, because it was switched off and on. A plugin that sounds on after the first way was still switched off
    // and on, and went on without the sound of a value it shows; it is made again now
    [Theory]
    [InlineData("", false, 1)]
    [InlineData("processing", true, 1)]
    [InlineData("activate", true, 2)]
    public void A_VST3_plugin_that_still_sounds_is_made_again_and_never_switched_off_and_on(string forgets, bool drones, int made)
    {
        using GlueOnPipes glue = Start("vst3");
        FakeVst3Plugin.Forgets = forgets;
        FakeVst3Plugin.Voice.Drones = drones;
        glue.Block([]);
        Jump(glue);
        glue.Block([]);
        Assert.Equal((made, made), (FakeVst3Plugin.Started, FakeVst3Plugin.Made));
    }

    // Pins: a plugin that was slow, or whose echoes lie far apart, counted as silent when the last block before the limit of time was
    [Theory]
    [InlineData("clap")]
    [InlineData("vst3")]
    public void A_short_silence_between_two_echoes_is_not_the_end_of_the_sound(string format)
    {
        using GlueOnPipes glue = Start(format);
        Voice(format).EchoEvery = Second / 2;
        Voice(format).Works = TimeSpan.FromMilliseconds(30);
        glue.Block([]);
        Jump(glue);
        glue.Block([]);
        Assert.Equal(2, Made(format));
    }

    // Pins: what the plugin answered was not looked at: one that did not go on was silent, and so counted as cleared
    [Theory]
    [InlineData(true, 0, 2)]
    [InlineData(false, 1, 1)]
    public void A_VST3_plugin_whose_sound_does_not_go_on_is_made_again(bool refuses, int answers, int made)
    {
        nint factory = FakeVst3Plugin.Fresh();
        FakeVst3Plugin.ProcessingAnswer = answers;   // from its start on: that is how this plugin answers, and no failure
        using GlueOnPipes glue = new("vst3", () => Vst3Backend.OpenFactory(factory));
        glue.Block([]);
        FakeVst3Plugin.RefusesToGoOn = refuses;
        Jump(glue);
        glue.Block([]);
        Assert.Equal(made, FakeVst3Plugin.Made);
    }

    // Pins: a jump that could not clear a plugin with a menu open made the next one switch it off and on, where CHOW Tape Model loses the sound of its azimuth
    [WindowsFact("the window of a VST3 plugin is one of Windows")]
    public void A_jump_while_a_menu_of_a_VST3_plugin_is_open_leaves_it_as_it_is_and_the_next_one_clears_it_the_first_way()
    {
        using ManualResetEventSlim closes = new();
        using GlueOnPipes glue = Start("vst3");
        glue.OpenWindow();
        glue.Wait("gui.size");
        FakeVst3Plugin.Forgets = "processing";
        FakeVst3Plugin.Voice.Drones = true;
        FakeVst3Plugin.Menu = closes;
        try
        {
            Set(glue, 0.6);   // the window shows it, and the menu holds that thread
            Assert.True(SpinWait.SpinUntil(() => FakeVst3Plugin.Mains.ContainsKey("menu"), TimeSpan.FromSeconds(20)), "the menu did not open");
            glue.Block([]);
            FakeVst3Plugin.Points.Clear();
            Jump(glue);
            Assert.NotEqual(0, glue.Block([])[^2]);
            Assert.Empty(FakeVst3Plugin.Points);
        }
        finally
        {
            FakeVst3Plugin.Menu = null;
            closes.Set();
        }

        Assert.True(SpinWait.SpinUntil(() => HasData(glue), TimeSpan.FromSeconds(20)), "the main thread did not come back");
        Jump(glue);
        Assert.All(glue.Block([]), v => Assert.Equal(0, v));
        Assert.Equal((1, 1), (FakeVst3Plugin.Started, FakeVst3Plugin.Made));
        Assert.Empty(FakeVst3Plugin.Points);
        glue.Send(new JsonObject { ["type"] = "gui.close" });
        glue.Wait("gui.closed");
    }

    // without a window a busy main thread is no menu that can stay open: the plugin is made again, as one that has no reset, and it is not kept as one that never gets silent
    [WindowsFact("the main thread of the stand-in is held by a timer of Windows")]
    public void A_jump_while_the_main_thread_is_busy_without_a_window_lets_nothing_ring_on()
    {
        using ManualResetEventSlim done = new();
        using GlueOnPipes glue = Start("vst3");
        FakeVst3Plugin.Voice.Tail = long.MaxValue / 2;
        glue.Block(On(60));
        FakeVst3Plugin.Menu = done;
        FakeVst3Plugin.AtState = FakeVst3Plugin.WorkOnMain;
        try
        {
            glue.Send(new JsonObject { ["type"] = "state.get" });
            glue.Wait("state");
            Assert.True(SpinWait.SpinUntil(() => FakeVst3Plugin.Mains.ContainsKey("work"), TimeSpan.FromSeconds(20)), "the main thread is not busy");
            int before = FakeVst3Plugin.Heard.Count;
            Jump(glue);
            // the note is let go and the echo runs: the clearing was given up by then
            Assert.True(SpinWait.SpinUntil(() => FakeVst3Plugin.Heard.Count > before + 1, TimeSpan.FromSeconds(20)), "the jump did not go on");
        }
        finally
        {
            FakeVst3Plugin.Menu = null;
            done.Set();
        }

        Assert.All(glue.Block([]), v => Assert.Equal(0, v));
        Assert.Equal(2, FakeVst3Plugin.Made);
        FakeVst3Plugin.Voice.Tail = Second;
        glue.Block(On(60));
        Jump(glue);
        Assert.All(glue.Block([]), v => Assert.Equal(0, v));
        Assert.Equal(2, FakeVst3Plugin.Made);
    }

    private static bool HasData(GlueOnPipes glue)
    {
        glue.Send(new JsonObject { ["type"] = "state.get" });
        return glue.Wait("state")["data"] is not null;
    }

    // Pins: a value of before a preset went over the preset when the plugin was made again at a jump; one that came after it still has to
    [Fact]
    public void A_plugin_that_is_made_again_gets_no_value_that_is_older_than_its_state()
    {
        using GlueOnPipes glue = Start("vst3");
        Set(glue, 0.2);
        glue.Block([]);
        FakeVst3Plugin.Carried = 0.9;
        glue.Send(new JsonObject { ["type"] = "state.set", ["data"] = "AAAA" });
        FakeVst3Plugin.Voice.Drones = true;
        FakeVst3Plugin.Blocks.Clear();
        Jump(glue);
        glue.Block([]);
        Assert.Equal(2, FakeVst3Plugin.Made);
        Assert.Empty(FakeVst3Plugin.Blocks.SelectMany(b => b));
        Set(glue, 0.6);
        glue.Block([]);
        FakeVst3Plugin.Blocks.Clear();
        Jump(glue);
        glue.Block([]);
        Assert.Equal(3, FakeVst3Plugin.Made);
        Assert.Equal([(7u, 0.6)], FakeVst3Plugin.Blocks.SelectMany(b => b));
    }

    // Pins: a preset chosen in the window went away when the plugin was made again at a jump: the state of before came back, and the values of before over it.
    // A value the plugin still says, and one that waits for its block, are as new as the preset
    [Theory]
    [InlineData(0.9, false, "")]
    [InlineData(0.2, false, "0.2")]
    [InlineData(0.9, true, "0.6")]
    public void A_plugin_that_is_made_again_has_the_preset_that_was_chosen_in_it(double says, bool waits, string over)
    {
        using GlueOnPipes glue = Start("vst3", live: true);   // as every plugin with a window
        glue.Send(new JsonObject { ["type"] = "state.set", ["data"] = "AAAA" });
        Set(glue, 0.2);
        glue.Block([]);
        FakeVst3Plugin.Sound = [9, 9];
        FakeVst3Plugin.Choose(says);
        if (waits) Set(glue, 0.6);
        Assert.True(HasData(glue));
        FakeVst3Plugin.Voice.Drones = true;
        if (!waits) glue.Block([]);
        FakeVst3Plugin.Blocks.Clear();
        Jump(glue);
        glue.Block([]);
        Assert.Equal(2, FakeVst3Plugin.Made);
        Assert.Equal([9, 9], FakeVst3Plugin.Sound);
        Assert.Equal(over, string.Join(' ', FakeVst3Plugin.Blocks.SelectMany(b => b).Select(b => b.Value.ToString(CultureInfo.InvariantCulture)).Distinct()));
    }

    // A build of a tracker clears its plugins at its start. One that is made again there gets the state and the values of the song, whatever it says of itself: only where it plays live can
    // a preset have been chosen in it
    [Theory]
    [InlineData(false, false, "1, 2")]
    [InlineData(false, true, "1, 2")]
    [InlineData(true, false, "9, 9")]
    [InlineData(true, true, "9, 9")]
    public void Only_a_plugin_that_plays_live_is_made_again_with_its_own_state(bool live, bool asked, string state)
    {
        nint made = FakeVst3Plugin.Fresh();
        using GlueOnPipes glue = new(
            "vst3",
            () => Vst3Backend.OpenFactory(made),
            new JsonObject { ["live"] = live, ["state"] = Convert.ToBase64String([1, 2]), ["params"] = new JsonObject { ["7"] = 0.2 } });
        FakeVst3Plugin.Sound = [9, 9];
        FakeVst3Plugin.Choose(0.9);
        FakeVst3Plugin.Restart(4);   // it says that its values changed
        if (asked)
        {
            glue.Send(new JsonObject { ["type"] = "state.get" });
            Assert.Equal([9, 9], Convert.FromBase64String((string)glue.Wait("state")["data"]!)[^2..]);   // the answer is what the plugin has now, in a build too
        }

        FakeVst3Plugin.Voice.Drones = true;
        Jump(glue);
        glue.Block([]);
        Assert.Equal(2, FakeVst3Plugin.Made);
        Assert.Equal(state, string.Join(", ", FakeVst3Plugin.Sound));
        Assert.Equal(0.2, FakeVst3Plugin.Blocks.SelectMany(b => b).Last().Value);   // the song's value goes over it, no block had taken it
    }

    // Pins: a value of before a state that was given stays when the plugin still says it: its state does not carry it
    [Theory]
    [InlineData(0.2, "0.2")]
    [InlineData(0.9, "")]
    public void A_plugin_that_is_made_again_keeps_a_knob_its_state_does_not_carry(double says, string over)
    {
        using GlueOnPipes glue = Start("vst3");
        Set(glue, 0.2);
        glue.Block([]);
        FakeVst3Plugin.Choose(says);
        glue.Send(new JsonObject { ["type"] = "state.set", ["data"] = "AAAA" });
        FakeVst3Plugin.Voice.Drones = true;
        glue.Block([]);
        FakeVst3Plugin.Blocks.Clear();
        Jump(glue);
        glue.Block([]);
        Assert.Equal(2, FakeVst3Plugin.Made);
        Assert.Equal(over, string.Join(' ', FakeVst3Plugin.Blocks.SelectMany(b => b).Select(b => b.Value.ToString(CultureInfo.InvariantCulture)).Distinct()));
    }

    private static void Set(GlueOnPipes glue, double value) => glue.Send(new JsonObject { ["type"] = "param", ["id"] = "7", ["value"] = value });

    private static GlueOnPipes Start(string format, bool live = false)
    {
        nint made = format == "clap" ? FakeClapPlugin.Fresh() : FakeVst3Plugin.Fresh();
        return new GlueOnPipes(format, () => format == "clap" ? ClapBackend.OpenEntry(made) : Vst3Backend.OpenFactory(made), live ? new JsonObject { ["live"] = true } : null);
    }

    private static FakeVoice Voice(string format) => format == "clap" ? FakeClapPlugin.Voice : FakeVst3Plugin.Voice;

    private static int Made(string format) => format == "clap" ? FakeClapPlugin.Order.Count(o => o == "create") : FakeVst3Plugin.Made;

    private static int Blocks(string format) => format == "clap" ? FakeClapPlugin.Blocks.Count : FakeVst3Plugin.Blocks.Count;

    private static void Jump(GlueOnPipes glue) => glue.Send(new JsonObject { ["type"] = "reset" });

    private static JsonArray On(int note) => [new JsonObject { ["at"] = 0, ["type"] = "on", ["note"] = note, ["velocity"] = 100 }];
}
