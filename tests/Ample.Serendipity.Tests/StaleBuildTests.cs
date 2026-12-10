using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>
/// <c>Ample.sln</c> does not hold the native Studio (it builds on Windows only), so <c>dotnet build Ample.sln</c> followed by <c>dotnet test --no-build</c> here
/// tests old code (2026-11-28: three tests failed unnoticed). This test fails when a source is newer than the assembly the run loaded for its project.
/// </summary>
public sealed class StaleBuildTests
{
    [Theory]
    [InlineData("Ample.Serendipity")]
    [InlineData("Ample.Audio")]
    [InlineData("Ample.Language")]
    [InlineData("Ample.Engine")]
    [InlineData("Ample.Storage")]
    public void The_tested_assembly_is_newer_than_its_sources(string project)
    {
        string? root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "Ample.sln"))) root = Path.GetDirectoryName(root);
        if (root is null) return;   // a copy of the test folder without its sources has nothing to compare with

        string folder = Path.Combine(root, "src", project);
        string separator = Path.DirectorySeparatorChar.ToString();
        FileInfo newest = new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories)
            .Where(f => f.Extension is ".cs" or ".xaml" or ".csproj")
            .Where(f => !f.FullName.Contains(separator + "obj" + separator, StringComparison.Ordinal))
            .Where(f => !f.FullName.Contains(separator + "bin" + separator, StringComparison.Ordinal))
            .MaxBy(f => f.LastWriteTimeUtc)!;
        DateTime built = File.GetLastWriteTimeUtc(Path.Combine(AppContext.BaseDirectory, project + ".dll"));

        Assert.True(
            newest.LastWriteTimeUtc <= built,
            $"{project}.dll is older than {newest.Name}: this run tests old code. Run dotnet test tests/Ample.Serendipity.Tests without --no-build.");
    }
}
