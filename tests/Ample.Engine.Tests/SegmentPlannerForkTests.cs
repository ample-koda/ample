using System.Reflection;
using System.Text.RegularExpressions;
using Ample.Testing;

namespace Ample.Core.Tests;

/// <summary>
/// Pins: a fork of the planner (another front: the fronts side by side, the tail search, the follows) has every setting of the planner it came from. In ample 3 a fork
/// without <c>FloatPlays</c> and <c>FloatMixes</c> made every float block again from the blocks under it, so the tail search of a song of 127 blocks rendered the whole
/// song before the first sound, into the store the session plays from.
/// </summary>
public sealed partial class SegmentPlannerForkTests
{
    // settings that a fork does not copy on purpose, with the reason
    private static readonly Dictionary<string, string> NotCopied = new(StringComparer.Ordinal)
    {
        ["ForFollows"] = "a planner that measures follows makes its own plain planner, never a fork",
    };

    [Fact]
    public void A_fork_copies_every_setting_of_the_planner()
    {
        string source = File.ReadAllText(Path.Combine(RepoRoot.Folder, "src", "Ample.Engine", "Segments", "SegmentPlanner.cs"));
        Match fork = ForkBody().Match(source);
        Assert.True(fork.Success, "Fork() was not found in SegmentPlanner.cs");
        HashSet<string> copied = [.. CopyLine().Matches(fork.Value).Select(m => m.Groups[1].Value)];

        // every setting the front keeps itself: a writable property with a field of its own (one kept on the shared state is seen by every fork)
        const BindingFlags Own = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        string[] settings = [.. typeof(SegmentPlanner).GetProperties(Own)
            .Where(p => p.SetMethod is not null && typeof(SegmentPlanner).GetField($"<{p.Name}>k__BackingField", Own) is not null)
            .Select(p => p.Name)
            .Distinct(StringComparer.Ordinal)];
        Assert.NotEmpty(settings);
        string[] missing = [.. settings.Where(s => !copied.Contains(s) && !NotCopied.ContainsKey(s)).Order(StringComparer.Ordinal)];
        Assert.True(missing.Length == 0, "Fork() does not copy: " + string.Join(", ", missing));
        Assert.Contains("FloatPlays", copied);
        Assert.Contains("FloatMixes", copied);
    }

    [GeneratedRegex(@"internal SegmentPlanner Fork\(\) => new\(.*?\n    \};", RegexOptions.Singleline)]
    private static partial Regex ForkBody();

    [GeneratedRegex(@"^\s+(\w+) = \1,", RegexOptions.Multiline)]
    private static partial Regex CopyLine();
}
