using System.Text.Json.Nodes;
using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>
/// The knob of a plugin window reaches the sound (B1, the route when the window lives in another process). Each test fails on main: nothing there found the session
/// of a block for a window, so <c>PluginLiveSessions.FindFor</c> does not exist and <c>WindowEdited</c> had no caller.
/// </summary>
[Collection("Plugin sessions (process-wide registry)")]
public sealed class PluginWindowRouteTests
{
    private static PluginSessionKey KeyOf(string root, string block) => new(root, block, "vendor.reverb", "1.0", "in:2,out:2");

    [Fact]
    public async Task A_window_edit_found_through_the_project_and_block_is_one_param_in_front_of_the_next_events()
    {
        string root = "route-" + Guid.NewGuid().ToString("N");
        try
        {
            FakePluginEffectBlocks fake = new(0);
            PluginLiveSession session = PluginLiveSessions.For(root).Acquire(KeyOf(root, "verb"), () => fake);

            PluginLiveSession? found = PluginLiveSessions.FindFor(root, "verb");
            Assert.Same(session, found);
            found!.WindowEdited("mix", 0.25, "change");
            await session.ProcessAsync(16, [new JsonObject { ["at"] = 4, ["type"] = "noteOn", ["note"] = 60 }], new float[32], null, CancellationToken.None);
            await session.ProcessAsync(16, [], new float[32], null, CancellationToken.None);

            JsonArray first = fake.Events[0];
            Assert.Equal(2, first.Count);
            Assert.Equal("param", (string?)first[0]!["type"]);
            Assert.Equal("mix", (string?)first[0]!["id"]);
            Assert.Equal(0.25, (double?)first[0]!["value"]);
            Assert.Equal("noteOn", (string?)first[1]!["type"]);
            Assert.Empty(fake.Events[1]);
        }
        finally
        {
            PluginLiveSessions.Forget(root);
        }
    }

    [Fact]
    public async Task With_the_editor_in_the_rendering_process_the_edit_is_only_reported()
    {
        string root = "route-" + Guid.NewGuid().ToString("N");
        try
        {
            FakePluginEffectBlocks fake = new(0, sharedEditor: true);
            PluginLiveSession session = PluginLiveSessions.For(root).Acquire(KeyOf(root, "verb"), () => fake);
            int told = 0;
            session.Edited += (_, _, _) => told++;
            Assert.True(await session.OpenEditorAsync("verb", 0, false, CancellationToken.None));

            PluginLiveSessions.FindFor(root, "verb")!.WindowEdited("mix", 0.25, "end");

            Assert.Equal(1, told);
            Assert.False(session.Changes.TryRead(out _, out _));
        }
        finally
        {
            PluginLiveSessions.Forget(root);
        }
    }

    [Fact]
    public void A_window_of_a_block_nobody_plays_or_of_a_closed_project_finds_nothing_and_an_edit_of_a_closed_session_is_dropped()
    {
        string root = "route-" + Guid.NewGuid().ToString("N");
        Assert.Null(PluginLiveSessions.FindFor(root, "verb"));
        FakePluginEffectBlocks fake = new(0);
        PluginLiveSession session = PluginLiveSessions.For(root).Acquire(KeyOf(root, "verb"), () => fake);
        int told = 0;
        session.Edited += (_, _, _) => told++;

        PluginLiveSessions.Forget(root);
        Assert.Null(PluginLiveSessions.FindFor(root, "verb"));
        Exception? thrown = Record.Exception(() => session.WindowEdited("mix", 0.9, "change"));

        Assert.Null(thrown);
        Assert.Equal(0, told);
        Assert.False(session.Changes.TryRead(out _, out _));
        Assert.True(fake.Disposed);
    }
}
