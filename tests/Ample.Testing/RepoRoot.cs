namespace Ample.Testing;

/// <summary>
/// The repository folder for a test that reads source files (the program itself never searches for it).
/// It is the folder with .git or Ample.sln that holds src/ and spec-tests/; never the test output folder, which only holds a copy of spec/.
/// A test never walks up from the test binaries itself: RepoRootGuardTests fails on a new walk-up.
/// </summary>
public static class RepoRoot
{
    /// <summary>Gets the repository folder, or null in a copy of the sources that has none (a skip attribute asks this).</summary>
    public static string? FolderOrNull { get; } = Find(AppContext.BaseDirectory);

    /// <summary>Gets the repository folder; throws when there is none.</summary>
    public static string Folder => FolderOrNull ?? throw new DirectoryNotFoundException("repository not found (no .git or Ample.sln above the test binaries with src/ and spec-tests/)");

    /// <summary>Finds the repository folder at or above a folder.</summary>
    /// <param name="start">The folder to start from.</param>
    /// <returns>The repository folder, or null.</returns>
    public static string? Find(string start)
    {
        for (DirectoryInfo? dir = new(Path.GetFullPath(start)); dir is not null; dir = dir.Parent)
        {
            string p = dir.FullName;
            bool marked = Directory.Exists(Path.Combine(p, ".git")) || File.Exists(Path.Combine(p, ".git")) || File.Exists(Path.Combine(p, "Ample.sln"));
            if (marked && Directory.Exists(Path.Combine(p, "src")) && Directory.Exists(Path.Combine(p, "spec-tests"))) return p;
        }

        return null;
    }
}
