using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>The quick file switcher: the same ranking as the web, and the files it offers.</summary>
public sealed class FileSwitcherTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "ample-switch-" + Guid.NewGuid().ToString("N"));

    public FileSwitcherTests() => Directory.CreateDirectory(root);

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }

    [Theory]
    [InlineData("song", "song.amplet", true)]
    [InlineData("chor", "lyrics/chorus.lrc", true)]
    [InlineData("lc", "lyrics/chorus.lrc", true)]
    [InlineData("xyz", "lyrics/chorus.lrc", false)]
    [InlineData("SONG", "song.amplet", true)]
    public void Letters_in_order_match_and_others_do_not(string query, string path, bool matches) =>
        Assert.Equal(matches, FileSwitcher.Score(query, path) >= 0);

    [Fact]
    public void The_start_of_a_file_name_and_a_short_path_rank_higher()
    {
        IReadOnlyList<string> ranked = FileSwitcher.Rank(["deep/folder/a-song.amplet", "song.amplet", "notes/longsong.txt"], "song");
        Assert.Equal("song.amplet", ranked[0]);
        Assert.Equal(3, ranked.Count);
    }

    [Fact]
    public void Recent_files_come_first_with_no_query_and_move_up_but_never_in_without_a_match()
    {
        string[] paths = ["b.amplet", "a.amplet", "c.txt"];
        Assert.Equal(["c.txt", "a.amplet", "b.amplet"], FileSwitcher.Rank(paths, string.Empty, ["c.txt", "gone.amplet"]));
        Assert.DoesNotContain("c.txt", FileSwitcher.Rank(paths, "amplet", ["c.txt"]));
    }

    [Fact]
    public void Only_files_the_studio_opens_are_collected_and_hidden_or_build_folders_are_skipped()
    {
        Directory.CreateDirectory(Path.Combine(root, "lyrics"));
        Directory.CreateDirectory(Path.Combine(root, ".ample"));
        Directory.CreateDirectory(Path.Combine(root, "bin"));
        File.WriteAllText(Path.Combine(root, "song.amplet"), "x");
        File.WriteAllText(Path.Combine(root, "ample.lock"), "x");
        File.WriteAllText(Path.Combine(root, "lyrics", "chorus.lrc"), "x");
        File.WriteAllText(Path.Combine(root, "kick.wav"), "x");
        File.WriteAllText(Path.Combine(root, ".ample", "secret.json"), "x");
        File.WriteAllText(Path.Combine(root, "bin", "out.json"), "x");
        Assert.Equal(["ample.lock", "lyrics/chorus.lrc", "song.amplet"], FileSwitcher.Collect(root));
    }

    [Theory]
    [InlineData("ample.lock", true)]
    [InlineData("AMPLE.LOCK", true)]
    [InlineData("sub/ample.lock", false)]
    [InlineData("ample.lock.bak", false)]
    public void Only_the_lock_at_the_root_is_the_generated_lock(string path, bool generated) => Assert.Equal(generated, FileSwitcher.IsGeneratedLock(path));
}
