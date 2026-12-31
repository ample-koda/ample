using System.Text.Json.Nodes;
using Ample.Plugins.Glue;

namespace Ample.Plugins.Tests;

/// <summary>What a VST3 plugin gets of the values of a block: one queue for each parameter that changes, with its points in the order of their frames.</summary>
[Collection("Glue (one plugin per process)")]
public sealed class GlueVst3QueueTests
{
    // Pins: every change came in a queue of its own, several with the same parameter
    [Theory]
    [InlineData("", "")]
    [InlineData("7:30=0.7", "7:30=0.7")]
    [InlineData("7:0=0.1 7:10=0.5 7:40=0.7", "7:0=0.1,10=0.5,40=0.7")]
    [InlineData("7:0=0.1 8:5=0.2 7:10=0.3 8:20=0.4", "7:0=0.1,10=0.3 8:5=0.2,20=0.4")]
    [InlineData("8:5=0.2 7:5=0.1", "8:5=0.2 7:5=0.1")]
    [InlineData("7:40=0.7 7:10=0.5", "7:10=0.5,40=0.7")]
    [InlineData("7:10=0.5 7:40=0.7 7:40=0.3", "7:10=0.5,40=0.3")]
    [InlineData("7:0=0.1 7:0=0.2 7:0=0.3", "7:0=0.3")]
    public void A_parameter_has_one_queue_in_a_block(string scheduled, string queues)
    {
        using GlueOnPipes glue = Start();
        Assert.Equal(queues, Queues(glue, scheduled));
        Assert.Equal(string.Empty, Queues(glue, string.Empty));   // nothing of the block before
        Assert.Equal(queues, Queues(glue, scheduled));
    }

    // a song from before ample 4 keeps its sound
    [Fact]
    public void The_old_host_tells_how_many_changes_there_are_and_gives_no_queue()
    {
        using GlueOnPipes glue = Start(old: true);
        Assert.Equal("none none none none", Queues(glue, "7:0=0.1 8:5=0.2 7:10=0.3 7:10=0.4"));
        Assert.Equal(string.Empty, Queues(glue, string.Empty));
    }

    [Fact]
    public void A_value_that_waited_for_the_block_is_the_first_point_of_its_queue()
    {
        using GlueOnPipes glue = Start();
        Set(glue, 0.2);
        Assert.Equal("7:0=0.2,30=0.7 8:5=0.1", Queues(glue, "8:5=0.1 7:30=0.7"));
        Set(glue, 0.2);
        Assert.Equal("7:0=0.6", Queues(glue, "7:0=0.6"));   // the later of two at one frame
    }

    [WindowsFact("the window of a VST3 plugin is one of Windows")]
    public void A_move_in_the_window_and_the_values_of_the_song_share_a_queue()
    {
        using GlueOnPipes glue = Start();
        glue.OpenWindow();
        glue.Wait("gui.size");
        FakeVst3Plugin.Move(0.4);
        Assert.Equal("7:0=0.4,30=0.7", Queues(glue, "7:30=0.7"));
        glue.Send(new JsonObject { ["type"] = "gui.close" });
        glue.Wait("gui.closed");
    }

    // parameter:frame=value of each change; gives parameter:frame=value,frame=value of each queue
    private static string Queues(GlueOnPipes glue, string scheduled)
    {
        JsonArray events = [];
        foreach (string one in scheduled.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] parts = one.Split(':', '=');
            events.Add(new JsonObject { ["at"] = (int)Number(parts[1]), ["type"] = "param", ["id"] = parts[0], ["value"] = Number(parts[2]) });
        }

        FakeVst3Plugin.Queues.Clear();
        glue.Block(events);
        return string.Join(' ', FakeVst3Plugin.Queues);
    }

    private static double Number(string text) => double.Parse(text, System.Globalization.CultureInfo.InvariantCulture);

    private static void Set(GlueOnPipes glue, double value) => glue.Send(new JsonObject { ["type"] = "param", ["id"] = "7", ["value"] = value });

    private static GlueOnPipes Start(bool old = false)
    {
        nint made = FakeVst3Plugin.Fresh();
        FakeVst3Plugin.Knobs = 2;
        return new GlueOnPipes("vst3", () => Vst3Backend.OpenFactory(made, old));
    }
}
