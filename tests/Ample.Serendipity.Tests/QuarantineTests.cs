using System.IO;
using System.Text.RegularExpressions;

namespace Ample.Serendipity.Tests;

/// <summary>The quarantine of #2570 ends on its date, and only the four classes named there are in it.</summary>
public sealed class QuarantineTests
{
    [Fact]
    public void The_quarantine_of_the_tests_that_failed_under_load_has_not_expired()
    {
        DateOnly today = DateOnly.FromDateTime(DateTime.UtcNow);
        Assert.True(today < FlakyUnderLoad.Until,
            $"the quarantine of #2570 ended on {FlakyUnderLoad.Until:yyyy-MM-dd}: fix the cause and remove the collection, or move the date with a reason in #2570");
    }

    [Fact]
    public void The_quarantine_holds_exactly_the_classes_named_in_its_issue()
    {
        string folder = global::Ample.Testing.RepoRoot.Folder;
        string tests = Path.Combine(folder, "tests", "Ample.Serendipity.Tests");
        string[] inQuarantine = Directory.GetFiles(tests, "*.cs")
            .Where(f => Regex.IsMatch(File.ReadAllText(f), @"\[Collection\(FlakyUnderLoad\.Name\)\]"))
            .Select(Path.GetFileNameWithoutExtension).OfType<string>().Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(["FuseAheadTests", "MixerFaderKnobTests", "UndoKeepsEditorStateTests"], inQuarantine);
    }
}
