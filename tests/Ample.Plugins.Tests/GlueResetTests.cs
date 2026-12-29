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

    private static GlueOnPipes Start(string format)
    {
        nint made = format == "clap" ? FakeClapPlugin.Fresh() : FakeVst3Plugin.Fresh();
        return new GlueOnPipes(format, () => format == "clap" ? ClapBackend.OpenEntry(made) : Vst3Backend.OpenFactory(made));
    }

    private static FakeVoice Voice(string format) => format == "clap" ? FakeClapPlugin.Voice : FakeVst3Plugin.Voice;

    private static int Made(string format) => format == "clap" ? FakeClapPlugin.Order.Count(o => o == "create") : FakeVst3Plugin.Made;

    private static int Blocks(string format) => format == "clap" ? FakeClapPlugin.Blocks.Count : FakeVst3Plugin.Blocks.Count;

    private static void Jump(GlueOnPipes glue) => glue.Send(new JsonObject { ["type"] = "reset" });

    private static JsonArray On(int note) => [new JsonObject { ["at"] = 0, ["type"] = "on", ["note"] = note, ["velocity"] = 100 }];
}
