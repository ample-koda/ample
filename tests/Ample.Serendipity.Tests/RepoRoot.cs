using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>The repository folder for a test that reads source files (the program itself never searches for it).</summary>
internal static class RepoRoot
{
    public static string Folder { get; } = Find();

    private static string Find()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "src", "Ample.Serendipity"))) return dir.FullName;
        }

        throw new DirectoryNotFoundException("repository not found");
    }
}
