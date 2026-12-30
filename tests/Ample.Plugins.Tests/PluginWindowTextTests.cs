using Ample.Core.Abstractions;
using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>The window of a plugin next to the text of its block (PLA-6, PLA-8): one change per gesture, lines that follow a preset, and an Undo that stays undone.</summary>
public sealed class PluginWindowTextTests
{
    private static readonly byte[] Old = [1], Preset = [2], Other = [3];

    private readonly Dictionary<string, string> song = new(StringComparer.Ordinal);
    private readonly Clock clock = new();
    private readonly InstalledPlugin plugin = new(
        "clap.test.test", "Test", "1.0", "MIT", "folder", "program",
        [new PluginParam("tone", "Tone", 0, 1, 0.5) { Key = "7" }, new PluginParam("mix", "Mix", 0, 100, 50) { Key = "8" }],
        new Dictionary<string, IReadOnlyDictionary<string, double>>(), null);

    private string Line(string name) => song.GetValueOrDefault(name, string.Empty);

    private PluginWindowText Open() => new(plugin, Line, clock);

    private static PluginAnswer Says(byte[] state, double tone = 0.5, double mix = 50, params string[] waiting) =>
        new(state, new Dictionary<string, double> { ["7"] = tone, ["8"] = mix }, new HashSet<string>(waiting));

    private void Apply(IReadOnlyList<(string Name, string Value)> lines)
    {
        foreach ((string name, string value) in lines) song[name] = value.Trim('"');
    }

    [Fact]
    public void A_preset_and_the_knob_it_moved_go_into_the_song_as_one_change()
    {
        PluginWindowText text = Open();
        text.Moved("7", 0.5, "begin");
        text.Moved("7", 0.8, "change");
        Assert.True(text.StateChanged());
        Assert.True(text.Held);
        text.Moved("7", 0.9, "end");
        Assert.False(text.Held);

        Assert.True(text.StateDue);
        Assert.Equal([("tone", "0.9"), ("state", "\"" + PluginState.IdOf(Preset) + "\"")], text.Write(Line, Says(Preset, tone: 0.9)));
        Assert.False(text.StateDue);
        Assert.False(text.HasMoves);
    }

    [Fact]
    public void A_knob_that_is_let_go_without_a_value_keeps_the_place_of_its_last_move()
    {
        PluginWindowText text = Open();
        text.Moved("7", null, "begin");
        Assert.True(text.Held);
        Assert.False(text.HasMoves);
        text.Moved("7", 0.8, "change");
        text.Moved("7", null, "end");
        Assert.False(text.Held);
        Assert.Contains(("tone", "0.8"), text.Write(Line, null));
    }

    [Fact]
    public void A_gesture_that_never_ends_holds_the_song_for_three_seconds()
    {
        PluginWindowText text = Open();
        text.Moved("7", 0.5, "begin");
        text.Moved("7", 0.8, "change");
        clock.Now += TimeSpan.FromSeconds(2.9);
        Assert.True(text.Held);
        clock.Now += TimeSpan.FromSeconds(0.2);
        Assert.False(text.Held);
    }

    [Fact]
    public void A_line_of_before_a_preset_gets_the_value_of_the_preset_and_no_line_is_added()
    {
        song["tone"] = "0.2";
        PluginWindowText text = Open();
        text.StateChanged();
        Assert.Equal([("tone", "0.7"), ("state", "\"" + PluginState.IdOf(Preset) + "\"")], text.Write(Line, Says(Preset, tone: 0.7, mix: 10)));
    }

    [Fact]
    public void A_line_keeps_its_text_when_the_plugin_says_the_same_or_did_not_get_it_yet()
    {
        song["tone"] = "0.2";
        PluginWindowText text = Open();
        Assert.Equal(["state"], text.Write(Line, Says(Preset, tone: 0.20000001)).Select(l => l.Name));
        Assert.Equal(["state"], text.Write(Line, Says(Other, tone: 0.5, waiting: "7")).Select(l => l.Name));
    }

    [Fact]
    public void What_was_undone_goes_to_the_window_and_does_not_come_back_when_it_closes()
    {
        PluginWindowText text = Open();
        text.Opened(Says(Old), Says(Old));
        text.Moved("7", 0.9, "end");
        Apply(text.Write(Line, null));
        Assert.Equal("0.9", song["tone"]);
        Assert.Null(text.Take(Line, () => null));   // the check of its own change

        song.Remove("tone");   // Undo
        PluginTaken taken = text.Take(Line, () => null)!;
        Assert.Null(taken.State);
        Assert.Equal([KeyValuePair.Create("7", 0.5)], taken.Values);
        Assert.False(text.StateChanged());   // the plugin says it changed because it was given the value
        text.Settled(Says(Other));
        Assert.False(text.KeepsAtEnd(Says(Other)));

        song["tone"] = "0.9";   // Redo
        Assert.Equal([KeyValuePair.Create("7", 0.9)], text.Take(Line, () => null)!.Values);
    }

    [Fact]
    public void The_undo_of_the_first_preset_loads_the_state_the_window_opened_with()
    {
        PluginWindowText text = Open();
        text.Opened(Says(Old), Says(Old));
        text.StateChanged();
        Apply(text.Write(Line, Says(Preset)));
        song.Remove("state");
        Assert.Equal(Old, text.Take(Line, () => null)!.State);
    }

    [Fact]
    public void The_undo_of_a_later_preset_loads_the_state_of_the_song_and_then_its_lines()
    {
        song["state"] = PluginState.IdOf(Old);
        song["mix"] = "20";
        PluginWindowText text = Open();
        text.StateChanged();
        Apply(text.Write(Line, Says(Preset, mix: 80)));
        Assert.Equal("80", song["mix"]);
        song["state"] = PluginState.IdOf(Old);
        song["mix"] = "20";
        PluginTaken taken = text.Take(Line, () => Old)!;
        Assert.Equal(Old, taken.State);
        Assert.Equal([KeyValuePair.Create("8", 20.0)], taken.Values);
    }

    [Fact]
    public void A_line_that_is_gone_gives_its_knob_back_to_the_state()
    {
        song["state"] = PluginState.IdOf(Old);
        PluginWindowText text = Open();
        text.Moved("7", 0.9, "end");
        Apply(text.Write(Line, null));
        song.Remove("tone");
        Assert.Equal(Old, text.Take(Line, () => Old)!.State);
    }

    [Fact]
    public void A_line_typed_while_a_knob_was_written_is_still_taken()
    {
        song["mix"] = "20";
        PluginWindowText text = Open();
        text.Moved("7", 0.9, "end");
        song["mix"] = "30";
        Apply(text.Write(Line, null));
        Assert.Equal([KeyValuePair.Create("8", 30.0)], text.Take(Line, () => null)!.Values);
    }

    [Fact]
    public void A_knob_the_song_did_not_take_is_not_turned_back()
    {
        PluginWindowText text = Open();
        text.Moved("7", 0.9, "end");
        text.Write(Line, null);
        text.NotWritten();   // it is being recorded
        Assert.Null(text.Take(Line, () => null));
    }

    // Pins: a write into the song that went wrong took the moves with it, and they were never written
    [Fact]
    public void What_did_not_get_into_the_song_is_written_the_next_time()
    {
        PluginWindowText text = Open();
        text.Opened(Says(Old), Says(Old));
        text.Moved("7", 0.9, "end");
        text.Moved("8", 40, "end");
        Assert.True(text.StateChanged() || text.HasMoves);
        IReadOnlyList<(string Name, string Value)> lines = text.Write(Line, Says(Preset));
        text.Failed();
        Assert.True(text.HasMoves);
        Assert.True(text.KeepsAtEnd(Says(Preset)));
        text.Moved("8", 50, "end");   // newer than what went wrong
        IReadOnlyList<(string Name, string Value)> again = text.Write(Line, Says(Preset));
        Assert.Equal(lines.Select(l => l.Name).Order(), again.Select(l => l.Name).Order());
        Assert.Equal(lines.Where(l => l.Name != "mix").Order(), again.Where(l => l.Name != "mix").Order());
        Assert.NotEqual(lines.Single(l => l.Name == "mix"), again.Single(l => l.Name == "mix"));
        Apply(again);
        Assert.False(text.HasMoves);
        text.Failed();
        text.Failed();   // nothing comes back twice
    }

    // Pins: a write that failed on a line that is no value brought back the knobs of an earlier write that had gone well, over what was typed since
    [Fact]
    public void A_write_that_goes_wrong_brings_back_nothing_of_an_earlier_one()
    {
        PluginWindowText text = Open();
        text.Opened(Says(Old), Says(Old));
        text.Moved("8", 40, "end");
        Apply(text.Write(Line, null));
        song["mix"] = "30";   // typed
        string? tone = song.GetValueOrDefault("tone");
        song["tone"] = "no value";
        Assert.ThrowsAny<AmpleException>(() => text.Write(Line, Says(Preset)));
        text.Failed();
        Assert.False(text.HasMoves);
        if (tone is null) song.Remove("tone");
        else song["tone"] = tone;
        Assert.Equal([KeyValuePair.Create("8", 30.0)], text.Take(Line, () => null)!.Values);
    }

    [Fact]
    public void A_window_nobody_touched_leaves_the_song_as_it_is()
    {
        PluginWindowText text = Open();
        text.Opened(Says(Old), Says(Old));
        Assert.False(text.KeepsAtEnd(Says(Old)));
        Assert.True(text.KeepsAtEnd(Says(Preset)));   // a plugin that never says that it changed

        PluginWindowText restless = Open();   // it writes another state each time it is asked
        restless.Opened(Says(Old), Says(Other));
        Assert.False(restless.KeepsAtEnd(Says(Preset)));
        restless.Moved("7", 0.9, "end");
        Assert.True(restless.KeepsAtEnd(Says(Preset)));
    }

    // Pins: Odin 2 as VST3 says that its state changed when its window opens; the state then went into the song
    [Fact]
    public void A_state_that_changed_by_the_opening_is_not_for_the_song_and_a_preset_after_it_is()
    {
        PluginWindowText text = Open();
        Assert.False(text.StateChanged());
        text.Opened(Says(Old), Says(Old));
        Assert.False(text.KeepsAtEnd(Says(Old)));
        Assert.True(text.StateChanged());

        PluginWindowText busy = Open();   // a menu of the plugin is open, so it has not answered yet
        clock.Now += PluginWindowText.Echo;
        Assert.True(busy.StateChanged());
    }

    private sealed class Clock : TimeProvider
    {
        public TimeSpan Now { get; set; } = TimeSpan.FromHours(1);

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Now.Ticks;
    }
}
