using System.Text.Json.Nodes;
using Ample.Language;
using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>The song, the keys and the window of a block ask for its running plugin under one name, also for a VST3 plugin, which has two hosts.</summary>
public sealed class PluginSessionNameTests : IDisposable
{
    private readonly string project = Path.Combine(Path.GetTempPath(), "ample-name-" + Guid.NewGuid().ToString("N"));

    public void Dispose() => PluginLiveSessions.Forget(project);

    [Theory]
    [InlineData("vst3", false)]
    [InlineData("vst3", true)]
    [InlineData("clap", false)]
    public async Task The_keys_and_the_window_get_the_plugin_the_song_runs(string format, bool oldHost)
    {
        // no such program: a second start would throw
        string id = format + ".maker.synth";
        InstalledPlugin plugin = new(id, "Synth", "1.0.0", string.Empty, project, Path.Combine(project, "none.exe"), [], new Dictionary<string, IReadOnlyDictionary<string, double>>(), null)
        {
            OldHost = oldHost,
            Foreign = new ForeignPlugin(format, Path.Combine(project, "synth." + format), "ab", 0, "uid", "1.0.0", "Maker", 64, false, false, []),
        };
        FakePluginEffectBlocks running = new(0);
        PluginLiveSession song = PluginLiveSessions.For(project).Acquire(PluginSessionKey.OfInstrument(project, "lead", plugin), () => running);
        BlockNode block = new() { Type = "plugin-instrument", Name = "lead" };

        PluginLiveSession keys = PluginLiveInstrument.SessionOf(plugin, block, project, 44100, 120, 1, CancellationToken.None);

        Assert.Same(song, keys);
        Assert.False(running.Disposed);
        Assert.Equal(960 * 2, (await song.ProcessAsync(960, new JsonArray(), null, null, CancellationToken.None)).Length);
    }
}
