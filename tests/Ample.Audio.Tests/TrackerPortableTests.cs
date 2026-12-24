using System.Reflection;
using System.Text.RegularExpressions;
using Ample.Audio.Tracker;
using Ample.Testing;
using Ample.Tracker;

namespace Ample.Core.Tests;

/// <summary>
/// The tracker runs wherever the shared libraries run, a phone too (plan/android/TODO.md, "The tracker block"): no window library, no program that is started, no path of one system.
/// What a plugin needs is outside: the build and the live player are handed a host for it.
/// </summary>
public sealed partial class TrackerPortableTests
{
    // window libraries, other programs, the registry, functions of one system, and paths that only one system has
    [GeneratedRegex(
        @"System\.Windows|Microsoft\.Win32|System\.Drawing|\bProcess\.(?:Start|Get)|ProcessStartInfo|DllImport|LibraryImport|OperatingSystem\.Is|"
        + @"RuntimeInformation|[""'][A-Za-z]:\\|%APPDATA%|SpecialFolder",
        RegexOptions.None, 1000)]
    private static partial Regex NotPortable();

    [GeneratedRegex(@"^\s*(?://|\*)", RegexOptions.None, 1000)]
    private static partial Regex CommentLine();

    [Fact]
    [Trait("Tracker", "H-06")]
    public void The_code_of_the_tracker_and_of_its_block_names_no_system()
    {
        string src = Path.Combine(RepoRoot.Folder, "src");
        string[] files =
        [
            .. new[] { Path.Combine(src, "Ample.Tracker"), Path.Combine(src, "Ample.Audio", "Tracker") }
                .SelectMany(folder => Directory.GetFiles(folder, "*.cs", SearchOption.AllDirectories))
                .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)),
        ];
        Assert.True(files.Length > 50, $"only {files.Length} files were found");
        List<string> found = [];
        foreach (string file in files)
        {
            string[] lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++)
            {
                if (!CommentLine().IsMatch(lines[i]) && NotPortable().IsMatch(lines[i])) found.Add($"{Path.GetRelativePath(src, file)}:{i + 1} {lines[i].Trim()}");
            }
        }

        Assert.Empty(found);
    }

    [Fact]
    [Trait("Tracker", "H-06")]
    public void The_libraries_of_the_tracker_need_no_window_library()
    {
        foreach (Assembly library in new[] { typeof(TrackerModule).Assembly, typeof(TrackerFiles).Assembly })
        {
            Assert.DoesNotContain(library.GetReferencedAssemblies(), r => r.Name is "PresentationCore" or "PresentationFramework" or "WindowsBase" or "System.Windows.Forms");
        }
    }

    [Fact]
    [Trait("Tracker", "H-06")]
    public void The_limits_of_a_phone_play_a_song_of_a_usual_size()
    {
        TrackerLoadResult load = TrackerFiles.TryLoadFile(BuildFilesOf(), "two.ampletracker", null, TrackerLimits.Server, CancellationToken.None);
        Assert.NotNull(load.Loaded);
        Assert.True(TrackerLimits.Server.MaxSampleBytes < TrackerLimits.Default.MaxSampleBytes);
    }

    private static Ample.Audio.Engine.BuildFiles BuildFilesOf() => Ample.Audio.Engine.BuildFiles.Of(TrackerSongs.Folder, null);
}
