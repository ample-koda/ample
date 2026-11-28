using System.Text.RegularExpressions;
using Ample.Core.Abstractions;

namespace Ample.Language.Tests;

/// <summary>Paths compare by one rule (<see cref="PathNames"/>): a second copy of "without case on Windows" in the source fails here.</summary>
public sealed class PathNamesRuleTests
{
    [Fact]
    public void Paths_compare_as_the_file_system_does()
    {
        Assert.Equal(OperatingSystem.IsWindows(), PathNames.Comparer.Equals("C:/p/Song.amplet", "C:/p/song.amplet"));
        Assert.Equal(OperatingSystem.IsWindows(), "C:/p/Song.amplet".Equals("C:/p/song.amplet", PathNames.Comparison));
    }

    [Fact]
    public void No_other_source_file_makes_its_own_rule_for_the_case_of_paths()
    {
        string src = Path.Combine(Corpus.Root, "src");
        Regex copy = new(@"IsWindows\(\)\s*\?\s*String(Comparer|Comparison)\.", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(5));
        string[] found = [.. Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                && !f.EndsWith(Path.DirectorySeparatorChar + "PathNames.cs", StringComparison.Ordinal)
                && copy.IsMatch(File.ReadAllText(f)))
            .Select(f => Path.GetRelativePath(src, f))];
        Assert.True(found.Length == 0, "use PathNames.Comparer or PathNames.Comparison instead of a copy of the rule: " + string.Join(", ", found));
    }
}
