using System.IO;
using Ample.Language;
using Ample.Storage.Projects;

namespace Ample.Serendipity.Tests;

/// <summary>What a new song of four bars shows: the master as long as the song, and its blocks right under the file.</summary>
public sealed class FirstScreenTests
{
    private static readonly SpecData Spec = Ample.Docs.SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();

    private static readonly string Beat = SongTemplates.Text(SongTemplates.BeatId, "t", 120, 1);

    [Fact]
    public void The_master_is_as_long_as_the_song() => WpfThread.Run(() =>
    {
        PlaylistView playlist = new();
        playlist.Show(Parser.Parse(Beat, Spec), Spec, []);
        playlist.Derive();
        Assert.Equal(4, playlist.MasterBars);
    });

    [Theory]
    [InlineData("", "song.amplet|beat|bassNotes|bass")]
    [InlineData("view {\n  group g {\n    title \"Low\"\n    member bass\n    member bassNotes\n  }\n}\n", "song.amplet|Low|bassNotes|bass|Other blocks")]
    public void A_song_without_groups_lists_its_blocks_under_the_file(string view, string shown)
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-first-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, "song.amplet");
        File.WriteAllText(file, Beat + "\n" + view);
        try
        {
            WpfThread.Run(() =>
            {
                using InTheme metal = new(StudioTheme.Metal);
                SolutionExplorerPanel panel = new() { OutlineReader = p => SongOutline.Read(File.ReadAllText(p), Spec) };
                panel.Show(folder);
                panel.FollowSong(file, null);
                WpfThread.PumpUntil(() => panel.RowNames.Count > 2, 0, 20_000);
                panel.FollowSong(file, "bass");
                string[] rows = [.. panel.RowNames.Skip(1)];
                Assert.Equal(shown.Split('|'), rows.Take(shown.Split('|').Length));
            });
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
