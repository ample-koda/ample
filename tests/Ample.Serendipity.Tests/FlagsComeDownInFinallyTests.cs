using System.IO;
using System.Text.RegularExpressions;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The guard of D5 (issue 2524): a flag the Studio puts up around a call (<c>restoring = true; ...; restoring = false;</c>) comes down in a finally. A call
/// that throws there (a TextChanged or SelectionChanged subscriber; the App goes on after a dispatcher exception) left the flag up for good: undo and Redux
/// stopped recording typing. Named in the CLAUDE.md lesson of 2026-12-14.
/// </summary>
public sealed class FlagsComeDownInFinallyTests
{
    private static readonly Regex Up = new(@"^(\s*)(\w+) = true;\s*(//.*)?$", RegexOptions.None, TimeSpan.FromSeconds(2));

    [Fact]
    public void Every_flag_put_up_around_a_call_comes_down_in_a_finally()
    {
        string root = global::Ample.Testing.RepoRoot.Folder;
        List<string> found = [];
        foreach (string file in Directory.EnumerateFiles(Path.Combine(root, "src", "Ample.Serendipity"), "*.cs", SearchOption.AllDirectories))
        {
            string[] lines = File.ReadAllLines(file);
            found.AddRange(Unguarded(lines).Select(i => $"{Path.GetRelativePath(root, file)}:{i + 1}: {lines[i].Trim()}"));
        }

        Assert.True(found.Count == 0, "a flag comes down without a finally (a throw in between leaves it up):\n" + string.Join("\n", found));
    }

    [Fact]
    public void The_guard_finds_the_shape_of_the_D5_bug_and_not_the_fixed_one()
    {
        string[] bug = ["        restoring = true;", "        editor.ReplaceChanged(next);", "        restoring = false;", "        lastText = text;"];
        string[] fixedShape =
        [
            "        restoring = true;", "        try", "        {", "            editor.ReplaceChanged(text);", "        }",
            "        finally", "        {", "            restoring = false;", "        }",
        ];
        string[] later = ["        queued = true;", "        _ = Dispatcher.BeginInvoke(() =>", "        {", "            queued = false;", "        });"];   // down in a later callback, deeper
        string[] branches = ["        if (on)", "        {", "            active = true;", "        }", "        else", "        {", "            active = false;", "        }"];   // two branches
        Assert.Equal([0], Unguarded(bug));
        Assert.Empty(Unguarded(branches));
        Assert.Empty(Unguarded(fixedShape));
        Assert.Empty(Unguarded(later));
    }

    // the lines where a flag goes up and comes down again a few lines later at the same depth, with no try between: a throw in between leaves it up
    private static List<int> Unguarded(string[] lines)
    {
        List<int> found = [];
        for (int i = 0; i < lines.Length; i++)
        {
            if (Up.Match(lines[i]) is not { Success: true } up) continue;
            string down = up.Groups[1].Value + up.Groups[2].Value + " = false;";
            for (int j = i + 1; j < Math.Min(lines.Length, i + 8); j++)
            {
                string line = lines[j];
                // a try, or the end of the block the flag went up in (a closing brace, a case, another method): not this shape
                if (line.Trim() == "try" || (line.Trim().Length > 0 && line.Length - line.TrimStart().Length < up.Groups[1].Value.Length)) break;
                if (line.StartsWith(down, StringComparison.Ordinal))
                {
                    found.Add(i);
                    break;
                }
            }
        }

        return found;
    }
}
