using System.Text.Json.Nodes;
using Ample.Plugins.Glue;

namespace Ample.Plugins.Tests;

/// <summary>
/// A state that waited for the main thread of the plugin (a menu was open): what was in force goes over it at the start of the next block, and the values that are
/// scheduled in that block keep their own frames.
/// </summary>
[Collection("Glue (one plugin per process)")]
public sealed class GlueLateStateTests
{
    /// <summary>Gets the value that was set after the state, what is scheduled in the next block, and what has to reach the plugin in it: frame=value.</summary>
    public static TheoryData<string, string, string> Cases => new()
    {
        { "", "30=0.7", "30=0.7" },
        { "0.2", "30=0.7", "0=0.2 30=0.7" },
        { "0.2", "10=0.5 40=0.7", "0=0.2 10=0.5 40=0.7" },
        { "", "10=0.5 40=0.7 40=0.3", "10=0.5 40=0.7 40=0.3" },
        { "0.2", "0=0.5 63=0.7", "0=0.2 0=0.5 63=0.7" },
        { "0.2", "", "0=0.2" },
    };

    /// <summary>Gets the same cases for VST3, where a parameter has one queue in a block: of two values at one frame only the later one reaches the plugin.</summary>
    public static TheoryData<string, string, string> CasesOfVst3 => new()
    {
        { "", "30=0.7", "30=0.7" },
        { "0.2", "30=0.7", "0=0.2 30=0.7" },
        { "0.2", "10=0.5 40=0.7", "0=0.2 10=0.5 40=0.7" },
        { "", "10=0.5 40=0.7 40=0.3", "10=0.5 40=0.3" },
        { "0.2", "0=0.5 63=0.7", "0=0.5 63=0.7" },
        { "0.2", "", "0=0.2" },
    };

    // Pins: every value of the block was also set at its start, the last one of each parameter (#3618)
    [Theory]
    [MemberData(nameof(Cases))]
    public void The_values_of_a_block_keep_their_frames_after_a_late_state(string earlier, string scheduled, string reached) => Keep("clap", earlier, scheduled, reached);

    [WindowsTheory("the window of a VST3 plugin is one of Windows")]
    [MemberData(nameof(CasesOfVst3))]
    public void The_values_of_a_block_keep_their_frames_after_a_late_state_of_a_VST3_plugin(string earlier, string scheduled, string reached) =>
        Keep("vst3", earlier, scheduled, reached);

    [Fact]
    public void The_last_value_of_a_block_goes_over_a_state_that_comes_after_it() => KeepLast("clap");

    [WindowsFact("the window of a VST3 plugin is one of Windows")]
    public void The_last_value_of_a_block_goes_over_a_state_of_a_VST3_plugin_that_comes_after_it() => KeepLast("vst3");

    private static void Keep(string format, string earlier, string scheduled, string reached)
    {
        using GlueOnPipes glue = Start(format);
        LoadLate(glue, format, () =>
        {
            if (earlier.Length > 0) Set(glue, Number(earlier));
        });
        Assert.Equal(reached, Reached(glue, format, scheduled));
        Assert.Equal(string.Empty, Reached(glue, format, string.Empty));   // once
        Close(glue);
    }

    private static void KeepLast(string format)
    {
        using GlueOnPipes glue = Start(format);
        LoadLate(glue, format, () => Reached(glue, format, "10=0.5 40=0.7"));
        Assert.Equal("0=0.7 20=0.1", Reached(glue, format, "20=0.1"));
        Close(glue);
    }

    // a move in the window goes in at the start of the block: what is scheduled later in it is the newer value
    [WindowsFact("the window of a VST3 plugin is one of Windows")]
    public void A_move_in_the_window_is_older_than_a_value_later_in_the_block()
    {
        using GlueOnPipes glue = Start("vst3");
        glue.OpenWindow();
        glue.Wait("gui.size");
        FakeVst3Plugin.Move(0.4);
        Assert.Equal("0=0.4 30=0.7", Reached(glue, "vst3", "30=0.7"));
        Close(glue);
        FakeVst3Plugin.Voice.Drones = true;   // it does not get silent, so it is made again with the values it had
        glue.Send(new JsonObject { ["type"] = "reset" });
        Assert.Equal("0=0.7", Reached(glue, "vst3", string.Empty));
        Assert.Equal(2, FakeVst3Plugin.Made);
    }

    // gives a state while the main thread of the plugin is held, does something, and waits until the state is loaded
    private static void LoadLate(GlueOnPipes glue, string format, Action meanwhile)
    {
        using ManualResetEventSlim closes = new();
        try
        {
            if (format == "clap")
            {
                glue.Send(new JsonObject { ["type"] = "gui.open", ["title"] = "Test" });   // no window is made
                Assert.True(SpinWait.SpinUntil(() => FakeClapPlugin.Turns > 0, TimeSpan.FromSeconds(20)), "the window did not open");
                FakeClapPlugin.Menu = closes;
            }
            else
            {
                glue.OpenWindow();
                glue.Wait("gui.size");
                FakeVst3Plugin.Menu = closes;
                FakeVst3Plugin.Carried = 0.1;
                Set(glue, 0.9);   // the window shows it
            }

            Assert.True(SpinWait.SpinUntil(() => (format == "clap" ? FakeClapPlugin.Mains : FakeVst3Plugin.Mains).ContainsKey("menu"), TimeSpan.FromSeconds(20)), "the menu did not open");
            glue.Block([]);
            glue.Send(new JsonObject { ["type"] = "state.get" });
            Assert.True((bool?)glue.Wait("state")["busy"]);
            glue.Send(new JsonObject { ["type"] = "state.set", ["data"] = "BAUG" });
            meanwhile();
            glue.Block([]);
        }
        finally
        {
            FakeClapPlugin.Menu = FakeVst3Plugin.Menu = null;
            closes.Set();
        }

        // answered after the state was loaded whole: the main thread does its work in order
        Assert.True(SpinWait.SpinUntil(() => HasData(glue), TimeSpan.FromSeconds(20)), "the main thread did not come back");
    }

    private static void Close(GlueOnPipes glue)
    {
        glue.Send(new JsonObject { ["type"] = "gui.close" });
        glue.Wait("gui.closed");
    }

    private static void Set(GlueOnPipes glue, double value) => glue.Send(new JsonObject { ["type"] = "param", ["id"] = "7", ["value"] = value });

    private static bool HasData(GlueOnPipes glue)
    {
        glue.Send(new JsonObject { ["type"] = "state.get" });
        return glue.Wait("state")["data"] is not null;
    }

    // plays one block and gives what reached the plugin in it: the frame and the value, in order
    private static string Reached(GlueOnPipes glue, string format, string scheduled)
    {
        JsonArray events = [];
        foreach (string one in scheduled.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] parts = one.Split('=');
            events.Add(new JsonObject { ["at"] = (int)Number(parts[0]), ["type"] = "param", ["id"] = "7", ["value"] = Number(parts[1]) });
        }

        (format == "clap" ? FakeClapPlugin.Points : FakeVst3Plugin.Points).Clear();
        glue.Block(events);
        return string.Join(' ', (format == "clap" ? FakeClapPlugin.Points : FakeVst3Plugin.Points).Select(p => FormattableString.Invariant($"{p.Frame}={p.Value}")));
    }

    private static double Number(string text) => double.Parse(text, System.Globalization.CultureInfo.InvariantCulture);

    private static GlueOnPipes Start(string format)
    {
        nint made = format == "clap" ? FakeClapPlugin.Fresh() : FakeVst3Plugin.Fresh();
        return new GlueOnPipes(format, () => format == "clap" ? ClapBackend.OpenEntry(made) : Vst3Backend.OpenFactory(made));
    }
}
