using System.IO;
using Ample.Engine.Library;
using Ample.Plugins;
using Ample.Storage.Library;

namespace Ample.Serendipity.Tests;

/// <summary>M11: linked folders, bundles and plugin settings in the native Studio.</summary>
public sealed class LibrariesTests : IAsyncLifetime
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-libraries-" + Guid.NewGuid().ToString("N"));
    private StudioSession session = null!;

    public async Task InitializeAsync()
    {
        string? root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "Ample.sln"))) root = Path.GetDirectoryName(root);
        session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), root!);
        session.LibraryHome = Path.Combine(folder, "home");
        Directory.CreateDirectory(Path.Combine(folder, "sounds"));
        File.WriteAllBytes(Path.Combine(folder, "sounds", "hit.wav"), Ample.Audio.Engine.Wav.Encode([100, -100, 50, 0], 44100));
    }

    public Task DisposeAsync()
    {
        session.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (IOException)
        {
            // a database file that is still held must not fail the run
        }

        return Task.CompletedTask;
    }

    [Fact]
    public async Task A_linked_folder_is_scanned_and_a_sound_goes_into_the_project()
    {
        ScanReport report = await session.LinkFolderAsync(Path.Combine(folder, "sounds"), thisProjectOnly: true, readOnly: true);
        Assert.Equal(1, report.Added);
        Mount mount = Assert.Single(await session.MountsAsync());
        Assert.Equal("project", mount.Scope);

        string asset;
        using (Library library = session.OpenLibrary()) asset = Assert.Single(library.Assets(mount.Id)).Uuid;
        Assert.EndsWith("hit.wav", session.AssetFile(asset));
        string imported = await session.ImportAssetAsync(asset);
        Assert.True(File.Exists(Path.Combine(session.ProjectRoot, imported)), imported);
        Assert.False(File.Exists(Path.Combine(folder, "sounds", ".ample-catalog")));   // a read-only link is never written to
    }

    [Fact]
    public async Task A_bundle_of_a_song_is_saved_and_placed_under_new_names()
    {
        const string Song = "composition \"b\" { ample 1  tempo 120  master-seed 7 }\n\nmidi-clip tune at 1 for 1 {\n  notes 1:0:1:60:100\n}\n\n"
            + "synth lead {\n  from tune.notes -> notes\n}\n";

        BundleInfo info = await session.SaveBundleAsync(Song, ["lead"], "A lead", "test", includeInputs: true);
        Assert.Equal(2, info.Blocks.Count);
        (BundlePlacement placement, string placed) = await session.PlaceBundleAsync(Song, info.Id, "b-");
        Assert.Equal("b-lead", placement.Names["lead"]);
        Assert.Contains("synth b-lead", placed);
        await session.AdoptBundleAsync(placed, info.Id, placement);
    }

    [Fact]
    public async Task Plugin_settings_are_checked_and_kept_in_the_project()
    {
        const string Schema = "{\"type\":\"object\",\"properties\":{\"steps\":{\"type\":\"integer\",\"default\":8}}}";
        DiscoveredPlugin plugin = new(
            new PluginManifest("probe", "1.0", "Probe", "generator", 1, false, "probe", [], [], [], "exact", [], new PluginNeeds(false, false, 0, []), Schema), folder);

        await session.SavePluginSettingsAsync(plugin, new Dictionary<string, string> { ["steps"] = "12" });
        Assert.Contains("12", session.PluginSettings(plugin).Filled);
        await Assert.ThrowsAnyAsync<Exception>(() => session.SavePluginSettingsAsync(plugin, new Dictionary<string, string> { ["steps"] = "many" }));
        Assert.Contains("\"probe\"", File.ReadAllText(Path.Combine(session.ProjectRoot, ".ample", "plugin-settings.json")));
    }
}
