using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>The files a "file" parameter offers (plan/native-studio-gaps.md F1).</summary>
public sealed class ProjectFileListTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "ample-files-" + Guid.NewGuid().ToString("N")[..8]);

    public ProjectFileListTests()
    {
        foreach (string file in new[] { "samples/kick.wav", "samples/Snare.WAV", "samples/loops/pad one.wav", "song.amplet", "notes.txt", ".ample/private.wav", "bin/x.wav", "node_modules/y.wav" })
        {
            string full = Path.Combine(root, file.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, "x");
        }
    }

    public void Dispose()
    {
        try { Directory.Delete(root, recursive: true); }
        catch (IOException) { /* left for the next clean-up */ }
    }

    [Fact]
    public void Only_the_files_with_an_accepted_extension_are_offered_in_any_case_with_or_without_the_dot_and_never_the_private_folder()
    {
        Assert.Equal(["samples/kick.wav", "samples/loops/pad one.wav", "samples/Snare.WAV"], ProjectFileList.For(root, [".wav"]));
        Assert.Equal(["samples/kick.wav", "samples/loops/pad one.wav", "samples/Snare.WAV"], ProjectFileList.For(root, ["WAV"]));
        Assert.Equal(["samples/kick.wav", "samples/loops/pad one.wav", "samples/Snare.WAV", "song.amplet"], ProjectFileList.For(root, ["amplet", ".wav"]));
        Assert.DoesNotContain(ProjectFileList.For(root, null), f => f.StartsWith(".ample", StringComparison.OrdinalIgnoreCase) || f.StartsWith("bin/", StringComparison.Ordinal));
        Assert.Contains("notes.txt", ProjectFileList.For(root, []));   // no extensions: every file
        Assert.Empty(ProjectFileList.For(Path.Combine(root, "missing"), [".wav"]));
    }

    [Fact]
    public void The_list_is_capped_and_a_path_with_a_space_is_written_in_quotes()
    {
        Directory.CreateDirectory(Path.Combine(root, "many"));
        for (int i = 0; i < ProjectFileList.Cap + 50; i++) File.WriteAllText(Path.Combine(root, "many", $"s{i:000}.ogg"), "x");
        Assert.Equal(ProjectFileList.Cap, ProjectFileList.For(root, [".ogg"]).Count);
        Assert.Equal("samples/kick.wav", ProjectFileList.Written("samples/kick.wav"));
        Assert.Equal("\"samples/loops/pad one.wav\"", ProjectFileList.Written("samples/loops/pad one.wav"));
    }

    [Fact]
    public void A_link_that_leads_out_of_the_project_is_not_followed()
    {
        string outside = Path.Combine(Path.GetTempPath(), "ample-files-outside-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "secret.wav"), "x");
        try
        {
            try { Directory.CreateSymbolicLink(Path.Combine(root, "linked"), outside); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { return; }   // no right to make a link here: nothing to test
            Assert.DoesNotContain(ProjectFileList.For(root, [".wav"]), f => f.Contains("secret", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(outside, recursive: true);
        }
    }

    [Theory]
    [InlineData("ample-circuit")]
    [InlineData("808")]
    [InlineData("ample-legacy-v0.1.32")]
    [InlineData("pack:big-rusty")]
    public void A_built_in_drum_kit_is_not_a_missing_folder(string kit)
    {
        Assert.False(ProjectFileList.IsMissing(Path.GetTempPath(), kit, folder: true));
        Assert.True(ProjectFileList.IsMissing(Path.GetTempPath(), "no-such-kit-folder", folder: true));
    }
}
