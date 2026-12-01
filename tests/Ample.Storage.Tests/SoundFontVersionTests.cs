using Ample.Storage.Projects;

namespace Ample.Storage.Tests;

/// <summary>The version of the installed MuseScore General sound font comes from the licence file that is shipped with it.</summary>
public sealed class SoundFontVersionTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("ample-sf-version-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(root, recursive: true);
        }
        catch (IOException)
        {
            // A locked file on Windows must not fail the run.
        }
    }

    private void Licence(string tier, string text)
    {
        string folder = Path.Combine(root, tier, "musescore-general");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "MuseScore_General_License.md"), text);
    }

    [Theory]
    [InlineData("# MuseScore_General.sf2\n---\n\nCurrent version: 0.2  13th May 2020\n", "0.2")]
    [InlineData("Current version:0.2.1\r\nmore", "0.2.1")]
    [InlineData("current version: 1.0.", "1.0")]
    public void The_version_is_read_from_the_licence_line(string text, string expected)
    {
        Licence("licensed", text);
        Assert.Equal(expected, EnvironmentCheck.SoundFontVersion([root]));
    }

    [Theory]
    [InlineData("no such line here")]
    [InlineData("Current version: unknown")]
    [InlineData("Current version: ../../x")]
    public void A_licence_without_a_readable_version_gives_none(string text)
    {
        Licence("free", text);
        Assert.Null(EnvironmentCheck.SoundFontVersion([root]));
    }

    [Fact]
    public void No_pack_and_no_roots_give_none_and_a_later_root_is_tried()
    {
        Assert.Null(EnvironmentCheck.SoundFontVersion([]));
        Assert.Null(EnvironmentCheck.SoundFontVersion([Path.Combine(root, "missing")]));
        Licence("licensed", "Current version: 0.2");
        Assert.Equal("0.2", EnvironmentCheck.SoundFontVersion([Path.Combine(root, "missing"), root]));
    }

    [Fact]
    public void A_version_far_into_a_large_file_is_not_looked_for()
    {
        Licence("licensed", new string('x', 9000) + "\nCurrent version: 0.2\n");
        Assert.Null(EnvironmentCheck.SoundFontVersion([root]));
    }
}

/// <summary>The version of Audiveris is the one that ample wrote into installed.json.</summary>
public sealed class AudiverisVersionTests : IDisposable
{
    private readonly string home = Directory.CreateTempSubdirectory("ample-av-version-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(home, recursive: true);
        }
        catch (IOException)
        {
            // A locked file on Windows must not fail the run.
        }
    }

    private void Marker(string json)
    {
        Directory.CreateDirectory(Path.Combine(home, "audiveris"));
        File.WriteAllText(Path.Combine(home, "audiveris", "installed.json"), json);
    }

    [Theory]
    [InlineData("{\"version\":\"5.3.1\",\"exe\":\"x\"}", "5.3.1")]
    [InlineData("{\"version\":\"5.10.0-rc1\"}", "5.10.0-rc1")]
    [InlineData("{\"version\":\"\"}", null)]
    [InlineData("{\"version\":5}", null)]
    [InlineData("{\"version\":\"v5; rm -rf\"}", null)]
    [InlineData("{\"version\":\"../5\"}", null)]
    [InlineData("{\"exe\":\"x\"}", null)]
    [InlineData("not json", null)]
    public void The_version_comes_from_the_marker_and_only_a_short_plain_one_is_taken(string json, string? expected)
    {
        Marker(json);
        Assert.Equal(expected, AudiverisLocator.InstalledVersion(home));
    }

    [Fact]
    public void No_marker_gives_none()
    {
        Assert.Null(AudiverisLocator.InstalledVersion(home));
    }
}
