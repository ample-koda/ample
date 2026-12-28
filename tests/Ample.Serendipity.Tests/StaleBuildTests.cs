using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>
/// A run on old code is refused (<see cref="StaleBuild"/>): <c>dotnet build Ample.sln</c> followed by <c>dotnet test --no-build</c> tested old code here on 2026-11-28 and
/// 2026-12-28, and the second time the filter had left the check out. The refusal itself comes before any test; these are the rules it goes by.
/// </summary>
public sealed class StaleBuildTests : IDisposable
{
    private static readonly DateTime Built = new(2026, 12, 28, 3, 44, 0, DateTimeKind.Utc);
    private readonly string root = Path.Combine(Path.GetTempPath(), "ample-stale-" + Guid.NewGuid().ToString("N"));

    private string Binaries => Path.Combine(root, "run");

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }

    private void Write(string path, int minutes)
    {
        string full = Path.Combine(root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, string.Empty);
        File.SetLastWriteTimeUtc(full, Built.AddMinutes(minutes));
    }

    [Fact]
    public void The_assemblies_of_this_run_are_newer_than_their_sources() =>
        Assert.Empty(StaleBuild.Older(global::Ample.Testing.RepoRoot.Folder, AppContext.BaseDirectory));

    [Theory]
    [InlineData("src/Ample.Plugins/Standard/PluginRendering.cs", "Ample.Plugins")]
    [InlineData("src/Ample.Plugins/Ample.Plugins.csproj", "Ample.Plugins")]
    [InlineData("src/Ample.Serendipity/MainWindow.xaml", "Ample.Serendipity")]
    [InlineData("src/Ample.Serendipity/Menus/ThingMenus.txt", "Ample.Serendipity")]
    [InlineData("tests/Ample.Serendipity.UiTests/StudioSmokeTests.cs", "Ample.Serendipity.UiTests")]
    public void An_assembly_older_than_a_source_of_its_project_is_named(string source, string project)
    {
        Write($"run/{project}.dll", 0);
        Write(source, -1);
        Assert.Empty(StaleBuild.Older(root, Binaries));
        Write(source, 1);
        Assert.Equal($"{project}.dll is older than {Path.GetFileName(source)}", Assert.Single(StaleBuild.Older(root, Binaries)));
    }

    [Theory]
    [InlineData("src/Ample.Audio/obj/Debug/Made.cs", "Ample.Audio")]
    [InlineData("src/Ample.Audio/bin/Debug/Copy.cs", "Ample.Audio")]
    [InlineData("src/Ample.Audio/README.md", "Ample.Audio")]
    [InlineData("tests/Ample.Testing/Linked/Requires.cs", "Ample.Testing")]
    public void What_is_not_compiled_into_an_assembly_does_not_count(string file, string project)
    {
        Write($"run/{project}.dll", 0);
        Write(file, 1);
        Assert.Empty(StaleBuild.Older(root, Binaries));
    }
}
