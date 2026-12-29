using System.IO;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>Which saved songs a playing song may read: every way in which the build finds a song counts, or an old sound goes on.</summary>
public sealed class SongReadsTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "ample-song-reads-" + Guid.NewGuid().ToString("N")[..8]);

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }

    private void Put(string path, string text)
    {
        string full = Path.Combine(root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }

    private static string Import(string file) => "ample 4\n\nimport-amplet inner at 1 for 4 {\n  file " + file + "\n}\n";

    [Theory]
    [InlineData("inner.amplet", "inner.amplet")]
    [InlineData("inner", "inner.amplet")]
    [InlineData("\"songs/inner\"", "songs/inner.amplet")]
    [InlineData("my inner.amplet", "my inner.amplet")]
    [InlineData("\"my inner\"", "my inner.amplet")]
    [InlineData("songs/inner.amplet   # the verse", "songs/inner.amplet")]
    public void A_song_two_imports_deep_is_read(string written, string file)
    {
        Put(file, Import("deep.amplet"));
        Put("deep.amplet", "ample 4\n");
        Put("other.amplet", "ample 4\n");
        Assert.True(SongReads.MayRead(root, Import(written), file));
        Assert.True(SongReads.MayRead(root, Import(written), "deep.amplet"));
        Assert.False(SongReads.MayRead(root, Import(written), "other.amplet"));
    }

    [Theory]
    [InlineData("song inner")]
    [InlineData("song \"inner\"")]
    public void A_name_that_goes_through_a_value_of_a_module_is_followed(string value)
    {
        Put("modules/player.module", "module player version 1.0\nparam song none\noutput audio p.audio\n\nimport-amplet p {\n  file $song\n}\n");
        Put("inner.amplet", Import("deep"));
        Put("deep.amplet", "ample 4\n");
        Assert.True(SongReads.MayRead(root, "ample 4\n\nuse player as one {\n  " + value + "\n}\n", "deep.amplet"));
    }

    [Fact]
    public void A_name_that_a_module_puts_together_is_maybe()
    {
        Put("modules/player.module", "module player version 1.0\nparam song none\noutput audio p.audio\n\nimport-amplet p {\n  file songs/$song\n}\n");
        Put("other.amplet", "ample 4\n");
        Assert.True(SongReads.MayRead(root, "ample 4\n\nuse player as one {\n  song inner\n}\n", "other.amplet"));
    }

    [Fact]
    public void A_component_file_is_found_where_the_build_finds_it_and_one_that_is_not_there_is_maybe()
    {
        const string Song = "ample 4\n\nimport \"kit\"\n";
        Put("other.amplet", "ample 4\n");
        Assert.True(SongReads.MayRead(root, Song, "other.amplet"));   // from the library: its text is not looked at
        Put("components/kit.amplec", Import("deep"));
        Assert.True(SongReads.MayRead(root, Song, "deep.amplet"));
        Assert.False(SongReads.MayRead(root, Song, "other.amplet"));
        Assert.False(SongReads.MayRead(root, "ample 4\n# use this one later\nimport \"" + Ample.Language.BuiltInComponents.Prefix + "voice-clean.amplec\"\n", "other.amplet"));
    }

    [Fact]
    public void Songs_that_import_each_other_end_and_a_song_without_imports_reads_none()
    {
        Put("first.amplet", Import("second"));
        Put("second.amplet", Import("first"));
        Put("third.amplet", "ample 4\n");
        Assert.False(SongReads.MayRead(root, Import("first"), "third.amplet"));
        Assert.False(SongReads.MayRead(root, "ample 4\n\nsynth lead at 1 for 4 {\n}\n", "first.amplet"));
    }
}
