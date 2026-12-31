using System.Globalization;
using System.Text.Json.Nodes;
using Ample.Core.Abstractions;
using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>
/// The one running plugin of a block (B1): shared by key, one block at a time, one queue of parameter changes, window edits told once.
/// Each test fails on main: <c>PluginLiveSession</c> and <c>PluginLiveSessions</c> do not exist there.
/// </summary>
public sealed class PluginLiveSessionTests
{
    private static PluginSessionKey KeyOf(string block = "verb", string version = "1.0") => new("song", block, "vendor.reverb", version, "in:2,out:2");

    [Fact]
    public void Two_askers_for_the_same_key_share_one_plugin_and_only_one_is_started()
    {
        using PluginLiveSessions sessions = new();
        int started = 0;
        FakePluginEffectBlocks Make()
        {
            started++;
            return new FakePluginEffectBlocks(0);
        }

        PluginLiveSession a = sessions.Acquire(KeyOf(), Make);
        PluginLiveSession b = sessions.Acquire(KeyOf(), Make);

        Assert.Same(a, b);
        Assert.Equal(1, started);
        Assert.Equal(1, sessions.Count);
    }

    [Fact]
    public void Another_version_of_the_plugin_replaces_the_session_and_ends_the_old_plugin()
    {
        using PluginLiveSessions sessions = new();
        FakePluginEffectBlocks first = new(0), second = new(0);

        PluginLiveSession a = sessions.Acquire(KeyOf(version: "1.0"), () => first);
        PluginLiveSession b = sessions.Acquire(KeyOf(version: "2.0"), () => second);

        Assert.NotSame(a, b);
        Assert.True(first.Disposed);
        Assert.False(second.Disposed);
        Assert.Equal(PluginSessionState.Disposed, a.State);
        Assert.Equal(1, sessions.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_the_song_says_after_an_undo_reaches_the_plugin_once_also_while_no_block_is_asked_for(bool takes)
    {
        FakePluginEffectBlocks plugin = new(0) { TakesParams = takes };
        using PluginLiveSession session = new(KeyOf(), plugin);
        await session.TakeAsync(new PluginTaken([1, 2, 3], new Dictionary<string, double> { ["7"] = 0.25 }), CancellationToken.None);
        Assert.Equal([1, 2, 3], plugin.LoadedState);
        (string, double)[] now = takes ? [("7", 0.25)] : [];
        Assert.Equal(now, plugin.Taken);
        await session.ProcessAsync(16, [], null, null, CancellationToken.None);
        // a glue that takes no value without a block gets it with the next block
        Assert.Equal(takes ? 0 : 1, Assert.Single(plugin.Events).Count);
    }

    [Fact]
    public async Task A_failed_session_is_replaced_by_the_next_ask()
    {
        using PluginLiveSessions sessions = new();
        FakePluginEffectBlocks broken = new(0) { BreakNext = true };
        PluginLiveSession a = sessions.Acquire(KeyOf(), () => broken);
        await Assert.ThrowsAsync<AmpleException>(() => a.ProcessAsync(4, [], new float[8], null, CancellationToken.None));
        Assert.Equal(PluginSessionState.Failed, a.State);

        PluginLiveSession b = sessions.Acquire(KeyOf(), () => new FakePluginEffectBlocks(0));

        Assert.NotSame(a, b);
        Assert.Equal(PluginSessionState.Ready, b.State);
    }

    [Fact]
    public void Closing_a_block_or_a_song_ends_its_plugins_and_leaves_the_others()
    {
        using PluginLiveSessions sessions = new();
        FakePluginEffectBlocks a = new(0), b = new(0), other = new(0);
        sessions.Acquire(KeyOf("a"), () => a);
        sessions.Acquire(KeyOf("b"), () => b);
        sessions.Acquire(new PluginSessionKey("other song", "a", "vendor.reverb", "1.0", "in:2,out:2"), () => other);

        sessions.Close("song", "a");
        Assert.True(a.Disposed);
        Assert.False(b.Disposed);

        sessions.CloseDocument("song");
        Assert.True(b.Disposed);
        Assert.False(other.Disposed);
        Assert.Equal(1, sessions.Count);
    }

    [Fact]
    public async Task Waiting_parameter_changes_go_into_the_next_block_as_param_events_in_front_in_the_order_they_came()
    {
        FakePluginEffectBlocks fake = new(0);
        using PluginLiveSession session = new(KeyOf(), fake);
        session.SetParam("mix", 0.25);
        session.SetParam("size", 0.75);
        JsonArray events = [new JsonObject { ["at"] = 10, ["type"] = "note.on", ["pitch"] = 60 }];

        await session.ProcessAsync(8, events, new float[16], null, CancellationToken.None);
        await session.ProcessAsync(8, [], new float[16], null, CancellationToken.None);

        JsonArray seen = fake.Events[0];
        Assert.Equal(3, seen.Count);
        Assert.Equal("param", (string?)seen[0]!["type"]);
        Assert.Equal("mix", (string?)seen[0]!["id"]);
        Assert.Equal(0.25, (double)seen[0]!["value"]!);
        Assert.Equal("size", (string?)seen[1]!["id"]);
        Assert.Equal("note.on", (string?)seen[2]!["type"]);
        Assert.Empty(fake.Events[1]);   // taken once: a change is never sent twice
    }

    // Pins: a plugin that started again after a crash got the preset of its window and then the older values of the song over it.
    // A knob that says nothing, one that still says its value and one that still waits keep theirs
    [Fact]
    public async Task A_plugin_that_starts_again_gets_no_value_that_is_older_than_its_preset()
    {
        FakePluginEffectBlocks first = new(0) { State = [1, 2, 3], Says = new() { ["mix"] = 0.9, ["size"] = 0.5, ["late"] = 0.1 } }, second = new(0);
        using PluginLiveSession session = new(KeyOf(), first, () => second);
        foreach ((string key, double value) in new[] { ("mix", 0.2), ("size", 0.5), ("quiet", 0.3) }) session.SetParam(key, value);
        await session.ProcessAsync(8, [], new float[16], null, CancellationToken.None);
        session.SetParam("late", 0.7);
        await session.GetStateAsync(CancellationToken.None);
        first.ThrowNext = new IOException("gone");
        await Assert.ThrowsAnyAsync<Exception>(() => session.ProcessAsync(8, [], new float[16], null, CancellationToken.None));
        Assert.True(await session.TryRestartAsync(CancellationToken.None));
        await session.ProcessAsync(8, [], new float[16], null, CancellationToken.None);
        Assert.Equal([1, 2, 3], second.LoadedState);
        Assert.Equal(["late 0.7", "quiet 0.3", "size 0.5"], second.Events[0].Select(e => string.Create(CultureInfo.InvariantCulture, $"{(string?)e!["id"]} {(double)e["value"]!}")).Order());
    }

    // Pins: as above, with a state that came from the song (an Undo of a preset)
    [Fact]
    public async Task A_plugin_that_starts_again_gets_no_value_that_is_older_than_the_state_of_the_song()
    {
        FakePluginEffectBlocks first = new(0), second = new(0);
        using PluginLiveSession session = new(KeyOf(), first, () => second);
        session.SetParam("mix", 0.2);
        await session.ProcessAsync(8, [], new float[16], null, CancellationToken.None);
        await session.TakeAsync(new PluginTaken([4, 5], new Dictionary<string, double> { ["size"] = 0.8 }), CancellationToken.None);
        first.ThrowNext = new IOException("gone");
        await Assert.ThrowsAnyAsync<Exception>(() => session.ProcessAsync(8, [], new float[16], null, CancellationToken.None));
        Assert.True(await session.TryRestartAsync(CancellationToken.None));
        await session.ProcessAsync(8, [], new float[16], null, CancellationToken.None);
        Assert.Equal([4, 5], second.LoadedState);
        Assert.Equal(["size"], second.Events[0].Select(e => (string?)e!["id"]));
    }

    // Pins: a knob that the state of the plugin does not carry was forgotten when a state came from the song, and was at its default after a restart
    [Fact]
    public async Task A_plugin_that_starts_again_keeps_a_knob_its_state_does_not_carry()
    {
        FakePluginEffectBlocks first = new(0) { State = [4, 5], Says = new() { ["mix"] = 0.9, ["azimuth"] = 0.8 } }, second = new(0);
        using PluginLiveSession session = new(KeyOf(), first, () => second);
        session.SetParam("mix", 0.2);
        session.SetParam("azimuth", 0.8);
        await session.ProcessAsync(8, [], new float[16], null, CancellationToken.None);
        await session.LoadStateAsync([4, 5], CancellationToken.None);
        Assert.Equal(["azimuth 0.8"], await RestartedAsync(session, first, second));
    }

    // Pins: a value that went to the plugin without a block was taken for one it had already, and was lost when a state was read before the next block
    [Fact]
    public async Task A_plugin_that_starts_again_keeps_a_value_that_no_block_had_taken()
    {
        FakePluginEffectBlocks first = new(0) { State = [1, 2, 3], Says = new() { ["mix"] = 0.2 }, TakesParams = true }, second = new(0);
        using PluginLiveSession session = new(KeyOf(), first, () => second);
        await session.TakeAsync(new PluginTaken(null, new Dictionary<string, double> { ["mix"] = 0.7 }), CancellationToken.None);
        Assert.Equal([("mix", 0.7)], first.Taken);
        await session.GetStateAsync(CancellationToken.None);
        Assert.Equal(["mix 0.7"], await RestartedAsync(session, first, second));
    }

    // the plugin stops and starts again: what it gets before its first block
    private static async Task<string[]> RestartedAsync(PluginLiveSession session, FakePluginEffectBlocks first, FakePluginEffectBlocks second)
    {
        first.ThrowNext = new IOException("gone");
        await Assert.ThrowsAnyAsync<Exception>(() => session.ProcessAsync(8, [], new float[16], null, CancellationToken.None));
        Assert.True(await session.TryRestartAsync(CancellationToken.None));
        await session.ProcessAsync(8, [], new float[16], null, CancellationToken.None);
        return [.. second.Events[0].Select(e => string.Create(CultureInfo.InvariantCulture, $"{(string?)e!["id"]} {(double)e["value"]!}")).Order()];
    }

    [Fact]
    public void An_edit_of_a_window_in_another_process_is_queued_for_the_processor_and_told_to_the_studio()
    {
        FakePluginEffectBlocks fake = new(0, sharedEditor: false);
        using PluginLiveSession session = new(KeyOf(), fake);
        List<(string Key, double? Value, string Gesture)> told = [];
        session.Edited += (k, v, g) => told.Add((k, v, g));

        session.WindowEdited("mix", 0.4, "change");

        Assert.Single(told);
        Assert.Equal(("mix", 0.4, "change"), told[0]);
        Assert.True(session.Changes.TryRead(out string id, out double value));
        Assert.Equal("mix", id);
        Assert.Equal(0.4, value);
    }

    [Fact]
    public async Task An_edit_of_a_window_in_the_rendering_process_is_told_but_not_applied_twice()
    {
        FakePluginEffectBlocks fake = new(0, sharedEditor: true);
        using PluginLiveSession session = new(KeyOf(), fake);
        int told = 0;
        session.Edited += (_, _, _) => told++;
        Assert.True(await session.OpenEditorAsync("verb", 0, false, CancellationToken.None));

        session.WindowEdited("mix", 0.4, "change");
        session.WindowEdited("mix", null, "end");   // let go: no other value

        Assert.Equal(2, told);
        Assert.False(session.Changes.TryRead(out _, out _));
    }

    // Fails on main: no editor can be opened in the rendering process there. A plugin that says sharedEditor but whose window is still in the window process
    // (the editor was not opened here) must not lose the knob turns: the edit is queued.
    [Fact]
    public void A_plugin_that_can_share_its_editor_but_whose_window_is_in_another_process_still_gets_the_edit()
    {
        FakePluginEffectBlocks fake = new(0, sharedEditor: true);
        using PluginLiveSession session = new(KeyOf(), fake);

        session.WindowEdited("mix", 0.4, "change");

        Assert.True(session.Changes.TryRead(out string id, out double value));
        Assert.Equal(("mix", 0.4), (id, value));
    }

    // Fails on main: no choice between the two places for a window. The window goes where the playing process can hold it, else the window process is used.
    [Fact]
    public async Task The_window_opens_in_the_playing_process_only_when_that_plugin_can_hold_it()
    {
        using PluginLiveSession shares = new(KeyOf(), new FakePluginEffectBlocks(0, sharedEditor: true));
        using PluginLiveSession refuses = new(KeyOf(), new FakePluginEffectBlocks(0, sharedEditor: true) { RefuseEditor = true });
        using PluginLiveSession plain = new(KeyOf(), new FakePluginEffectBlocks(0));

        Assert.Same(shares, await PluginEditorChoice.TryShareAsync(shares, "verb", 0, false, CancellationToken.None));
        Assert.Null(await PluginEditorChoice.TryShareAsync(refuses, "verb", 0, false, CancellationToken.None));
        Assert.Null(await PluginEditorChoice.TryShareAsync(plain, "verb", 0, false, CancellationToken.None));
        Assert.Null(await PluginEditorChoice.TryShareAsync(null, "verb", 0, false, CancellationToken.None));
        Assert.NotEqual(PluginEditorChoice.Words(true), PluginEditorChoice.Words(false));
        Assert.True(shares.EditorInProcess);
        Assert.False(refuses.EditorInProcess);
    }

    // Pins: the Studio waits for the word of the plugin about its window. It said that the window was open before the plugin had answered
    [Theory]
    [InlineData("gui.opened", "Opened")]
    [InlineData("gui.size", "Opened")]
    [InlineData("gui.closed", "Refused")]
    [InlineData("edited", "NoAnswer")]
    public async Task A_window_is_open_when_the_plugin_says_so(string says, string outcome)
    {
        FakePluginEffectBlocks fake = new(0, sharedEditor: true);
        using PluginLiveSession session = new(KeyOf(), fake);
        await session.OpenEditorAsync("verb", 0, true, CancellationToken.None);
        using PluginEditorHandle handle = PluginEditorHandle.OfShared(session);
        Assert.Equal(PluginWindowOutcome.NoAnswer, await handle.OpenedAsync(TimeSpan.Zero));

        fake.Say(new JsonObject { ["type"] = says, ["id"] = "mix" });

        Assert.Equal(outcome, (await handle.OpenedAsync(TimeSpan.Zero)).ToString());
        Assert.Equal(says == "gui.closed", handle.HasClosed);
        // a window that is asked for again is waited for again
        await session.OpenEditorAsync("verb", 0, true, CancellationToken.None);
        Assert.Equal(PluginWindowOutcome.NoAnswer, await session.Window.WaitAsync(TimeSpan.Zero));
    }

    [Fact]
    public async Task A_plugin_that_stops_while_its_window_opens_gave_no_window()
    {
        FakePluginEffectBlocks fake = new(0, sharedEditor: true) { ThrowNext = new IOException("gone") };
        using PluginLiveSession session = new(KeyOf(), fake);
        await session.OpenEditorAsync("verb", 0, true, CancellationToken.None);
        await Assert.ThrowsAsync<IOException>(() => session.ProcessAsync(16, [], new float[32], null, CancellationToken.None));
        Assert.Equal(PluginWindowOutcome.Refused, await session.Window.WaitAsync(TimeSpan.Zero));
    }

    // The fallback path: the plugin refuses to open a window in the rendering process, so nothing is shared and the edit is queued once.
    [Fact]
    public async Task A_refused_editor_leaves_the_window_process_in_charge_and_the_edit_is_queued_once()
    {
        FakePluginEffectBlocks fake = new(0, sharedEditor: true) { RefuseEditor = true };
        using PluginLiveSession session = new(KeyOf(), fake);

        bool opened = await session.OpenEditorAsync("verb", 0, false, CancellationToken.None);
        session.WindowEdited("mix", 0.4, "change");

        Assert.False(opened);
        Assert.False(session.EditorInProcess);
        Assert.True(session.Changes.TryRead(out _, out _));
        Assert.False(session.Changes.TryRead(out _, out _));
    }

    // The shared path: the edit that the process reports between two answers is told once and not queued; closing ends it.
    [Fact]
    public async Task An_edit_that_the_rendering_process_reports_is_told_once_and_the_close_gives_the_window_back()
    {
        FakePluginEffectBlocks fake = new(0, sharedEditor: true);
        using PluginLiveSession session = new(KeyOf(), fake);
        List<(string, double?, string)> told = [];
        int closed = 0;
        session.Edited += (k, v, g) => told.Add((k, v, g));
        session.EditorClosed += () => closed++;
        await session.OpenEditorAsync("verb", 0, false, CancellationToken.None);

        fake.Say(new JsonObject { ["type"] = "edited", ["id"] = "mix", ["value"] = 0.7, ["gesture"] = "change" });

        Assert.Equal([("mix", 0.7, "change")], told);
        Assert.False(session.Changes.TryRead(out _, out _));
        fake.Say(new JsonObject { ["type"] = "gui.closed" });
        Assert.Equal(1, closed);
        Assert.False(session.EditorInProcess);
    }

    [Fact]
    public async Task A_frame_that_listens_after_the_window_told_its_size_has_it_and_the_next_window_does_not_get_that_one()
    {
        FakePluginEffectBlocks fake = new(0, sharedEditor: true);
        using PluginLiveSession session = new(KeyOf(), fake);
        await session.OpenEditorAsync("verb", 0, true, CancellationToken.None);
        fake.Say(new JsonObject { ["type"] = "gui.size", ["width"] = 880.0, ["height"] = 600.0 });
        Assert.Equal((880, 600), PluginEditorHandle.OfShared(session).Size);

        fake.Say(new JsonObject { ["type"] = "gui.closed" });
        await session.OpenEditorAsync("verb", 0, true, CancellationToken.None);
        Assert.Null(PluginEditorHandle.OfShared(session).Size);
    }

    [Fact]
    public async Task A_window_that_opens_again_waits_for_the_end_of_the_one_before()
    {
        FakePluginEffectBlocks fake = new(0, sharedEditor: true);
        using PluginLiveSession session = new(KeyOf(), fake);
        await session.OpenEditorAsync("verb", 0, true, CancellationToken.None);
        await session.CloseEditorAsync(CancellationToken.None);

        Task<bool> again = session.OpenEditorAsync("verb", 0, true, CancellationToken.None);
        Assert.False(again.IsCompleted);
        fake.Say(new JsonObject { ["type"] = "gui.closed" });
        Assert.True(await again);
        Assert.True(session.EditorInProcess);   // the last word of the first window did not end the second
    }

    [Fact]
    public async Task Blocks_are_asked_for_one_at_a_time_however_many_callers_there_are()
    {
        FakePluginEffectBlocks fake = new(0);
        using PluginLiveSession session = new(KeyOf(), fake);

        await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(() => session.ProcessAsync(16, [], new float[32], null, CancellationToken.None))));

        Assert.Equal(1, fake.MostAtOnce);
        Assert.Equal(6, fake.Events.Count);
    }

    [Fact]
    public async Task A_value_that_is_not_a_number_fails_the_session_with_a_reason()
    {
        FakePluginEffectBlocks fake = new(0) { BreakNext = true };
        using PluginLiveSession session = new(KeyOf(), fake);

        AmpleException error = await Assert.ThrowsAsync<AmpleException>(() => session.ProcessAsync(4, [], new float[8], null, CancellationToken.None));

        Assert.Equal("AMP5270", error.DiagnosticCode);
        Assert.Equal(PluginSessionState.Failed, session.State);
        Assert.Contains("not a number", session.Failure);
        await Assert.ThrowsAsync<AmpleException>(() => session.ProcessAsync(4, [], new float[8], null, CancellationToken.None));
    }

    [Fact]
    public async Task A_suspended_session_gives_no_blocks_until_it_is_resumed()
    {
        using PluginLiveSession session = new(KeyOf(), new FakePluginEffectBlocks(0));
        await session.ProcessAsync(4, [], new float[8], null, CancellationToken.None);
        Assert.Equal(PluginSessionState.Running, session.State);

        session.Suspend();
        Assert.Equal(PluginSessionState.Suspended, session.State);
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.ProcessAsync(4, [], new float[8], null, CancellationToken.None));

        session.Resume();
        await session.ProcessAsync(4, [], new float[8], null, CancellationToken.None);
        Assert.Equal(PluginSessionState.Running, session.State);
    }

    [Fact]
    public async Task A_reset_reaches_the_plugin_and_a_disposed_session_refuses_blocks()
    {
        FakePluginEffectBlocks fake = new(0);
        PluginLiveSession session = new(KeyOf(), fake);
        await session.ResetAsync(CancellationToken.None);
        Assert.Equal(1, fake.Resets);

        session.Dispose();
        session.Dispose();

        Assert.True(fake.Disposed);
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.ProcessAsync(4, [], new float[8], null, CancellationToken.None));
    }

    [Fact]
    public void The_session_reports_what_the_plugin_reports()
    {
        using PluginLiveSession session = new(KeyOf(), new FakePluginEffectBlocks(480, tail: 4410, sharedEditor: true));

        Assert.Equal(480, session.Latency);
        Assert.Equal(4410, session.Tail);
        Assert.True(session.SharedEditor);
    }
}
