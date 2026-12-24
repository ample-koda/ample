namespace Ample.Core.Abstractions.Tests;

/// <summary>A helper program is found in the folders of PATH only, never in the working folder (Fable review of the VLC plugin, finding 1).</summary>
public sealed class ProgramSearchTests : IDisposable
{
    private readonly string bin = Path.Combine(Path.GetTempPath(), "ample-search-" + Guid.NewGuid().ToString("N"));

    public ProgramSearchTests()
    {
        Directory.CreateDirectory(bin);
        File.WriteAllText(Path.Combine(bin, OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg"), "x");
    }

    public void Dispose() => Directory.Delete(bin, true);

    [Fact]
    public void A_folder_of_PATH_gives_the_full_path()
    {
        string? found = ProgramSearch.OnPath("ffmpeg", "C:/nowhere-" + Guid.NewGuid().ToString("N") + Path.PathSeparator + bin);
        Assert.NotNull(found);
        Assert.True(Path.IsPathFullyQualified(found));
        Assert.Equal(Path.GetFullPath(bin), Path.GetDirectoryName(found));
    }

    [Theory]
    [InlineData(".")]
    [InlineData("")]
    [InlineData("relative/bin")]
    [InlineData(";;")]
    public void A_relative_or_empty_entry_of_PATH_is_never_searched(string entry)
    {
        string previous = Environment.CurrentDirectory;
        Assert.Null(ProgramSearch.OnPath("ffmpeg", entry));
        // the same entry with the program in the working folder: still nothing (the folder is not changed here, it is process-wide; the relative name is)
        Assert.Null(ProgramSearch.OnPath("ffmpeg", Path.GetRelativePath(previous, bin)));
    }

    [Theory]
    [InlineData("../ffmpeg")]
    [InlineData("bin/ffmpeg")]
    [InlineData("C:ffmpeg")]
    [InlineData("-version")]
    public void A_name_with_a_folder_or_an_option_is_not_a_program_name(string name)
    {
        Assert.Null(ProgramSearch.OnPath(name, bin));
    }

    [Fact]
    public void A_start_gets_the_full_path_or_the_exception_of_a_program_that_is_not_there()
    {
        string file = Path.Combine(bin, OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg");
        Assert.Equal(file, ProgramSearch.Full("ffmpeg", bin));
        Assert.Equal(file, ProgramSearch.Full(file, string.Empty));
        Assert.Throws<System.ComponentModel.Win32Exception>(() => ProgramSearch.Full("ffmpeg", string.Empty));
        Assert.Throws<System.ComponentModel.Win32Exception>(() => ProgramSearch.Full(Path.Combine(bin, "missing.exe"), bin));
    }

    [Theory]
    [InlineData("")]
    [InlineData("./")]
    public void A_program_in_the_working_folder_is_never_the_one_that_starts(string prefix)
    {
        string name = "ample-planted-" + Guid.NewGuid().ToString("N") + ".exe";
        string planted = Path.Combine(Environment.CurrentDirectory, name);
        File.WriteAllText(planted, "x");
        try
        {
            Assert.Throws<System.ComponentModel.Win32Exception>(() => ProgramSearch.Full(prefix + name));
        }
        finally
        {
            File.Delete(planted);
        }
    }

    [Fact]
    public void The_setting_counts_only_when_it_is_the_full_path_of_a_file()
    {
        string file = Path.Combine(bin, OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg");
        Assert.Equal(file, ProgramSearch.Ffmpeg(file));
        Assert.Equal(ProgramSearch.OnPath("ffmpeg"), ProgramSearch.Ffmpeg("ffmpeg"));
        Assert.Equal(ProgramSearch.OnPath("ffmpeg"), ProgramSearch.Ffmpeg(Path.Combine(bin, "missing.exe")));
    }
}
