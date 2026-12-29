#nullable enable
#pragma warning disable IDE0005 // the Studio tests have no implicit System.IO
using System.IO;
#pragma warning restore IDE0005
using System.Runtime.CompilerServices;

namespace Ample.Tests.Common;

/// <summary>
/// Refuses to test old code. <c>Ample.sln</c> does not build the Studio tests in Debug, so a run after it, or after a build that failed, can have the assemblies of hours ago.
/// The check runs when the test assembly starts, before the first test and whatever the filter is: every test then fails with the names. Linked into the two Studio test projects.
/// </summary>
internal static class StaleBuild
{
#pragma warning disable CA2255 // a test assembly: it has to run before any test, also with a filter
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Refuse()
    {
        if (global::Ample.Testing.RepoRoot.FolderOrNull is not { } root) return;
        IReadOnlyList<string> old = Older(root, AppContext.BaseDirectory);
        if (old.Count > 0) throw new InvalidOperationException("This run tests old code. Build the test project itself, without --no-build. " + string.Join("; ", old));
    }

    /// <summary>The assemblies of a test run that are older than a source of their project.</summary>
    /// <param name="root">The repository.</param>
    /// <param name="binaries">The folder with the assemblies the run loads.</param>
    /// <returns>One text per assembly, with the newest source.</returns>
    internal static IReadOnlyList<string> Older(string root, string binaries)
    {
        List<string> old = [];
        foreach (string file in Directory.EnumerateFiles(binaries, "Ample*.dll").Order(StringComparer.Ordinal))
        {
            string name = Path.GetFileNameWithoutExtension(file);
            string folder = Path.Combine(root, "src", name);
            if (!Directory.Exists(folder)) folder = Path.Combine(root, "tests", name);
            if (!Directory.Exists(folder) || Sources(folder, name).MaxBy(f => f.LastWriteTimeUtc) is not { } newest) continue;
            if (newest.LastWriteTimeUtc > File.GetLastWriteTimeUtc(file)) old.Add($"{name}.dll is older than {newest.Name}");
        }

        return old;
    }

    // what is compiled into an assembly; bin and obj are made by the build, and Linked is compiled into other projects
    private static IEnumerable<FileInfo> Sources(string folder, string name)
    {
        foreach (FileInfo f in new DirectoryInfo(folder).EnumerateFiles())
        {
            if (f.Extension is ".cs" or ".xaml" or ".csproj" || (f.Extension == ".txt" && f.Directory!.Name == "Menus")) yield return f;
        }

        foreach (string below in Directory.EnumerateDirectories(folder))
        {
            if (Path.GetFileName(below) is "bin" or "obj" || (name == "Ample.Testing" && Path.GetFileName(below) == "Linked")) continue;
            foreach (FileInfo f in Sources(below, name)) yield return f;
        }
    }
}
