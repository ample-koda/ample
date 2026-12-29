using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>What the window of a plugin writes into the song is a finished edit: the player takes it at once, and waits for the rest of what a person types.</summary>
public sealed class PluginWindowWriteTests : IAsyncLifetime
{
    private const string Song = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\nsynth lead at 1 for 4 {\n  wave saw\n  cutoff 1200 Hz\n}\n\nmaster out {\n  from lead.audio -> audio\n}\n";

    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-window-write-" + Guid.NewGuid().ToString("N"));
    private StudioSession? session;

    public async Task InitializeAsync() => session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), global::Ample.Testing.RepoRoot.Folder);

    public Task DisposeAsync()
    {
        session?.Dispose();
        try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
        return Task.CompletedTask;
    }

    [Fact]
    public void Only_what_the_window_writes_is_a_whole_edit() => WpfThread.Run(() =>
    {
        SongDocument song = new(session!, session!.FirstSong, Song);
        List<bool> whole = [];
        song.TextChanged += () => whole.Add(song.EditIsWhole);
        InstalledPlugin plugin = new("x.y", "XY", "1.0.0", string.Empty, folder, "xy", [], new Dictionary<string, IReadOnlyDictionary<string, double>>(), null);

        Assert.True(song.WriteWindow("lead", plugin, [("cutoff", "800 Hz")], null));
        Assert.Contains("cutoff 800 Hz", song.Text, StringComparison.Ordinal);
        Assert.Equal([true], whole);
        Assert.False(song.EditIsWhole);

        song.Undo();
        Assert.Equal([true, false], whole);
        Assert.True(FuseChainHost.EditWait(whole: true) < TimeSpan.FromMilliseconds(50));
        Assert.Equal(FuseChainHost.SegmentEditDelay, FuseChainHost.EditWait(whole: false));
    });
}
