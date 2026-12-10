using System.Text.Json;

namespace Ample.Language.Tests;

/// <summary>The one swing rule (plan note-tools NT3): the shared table that web/lib/test/swing.test.mjs reads too.</summary>
public sealed class SwingTests
{
    [Fact]
    public void Offset_gives_the_delay_of_every_row_of_the_shared_table()
    {
        string file = Path.Combine(RepoRoot(), "spec-tests", "swing", "offsets.json");
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(file));
        int rows = 0;
        foreach (JsonElement row in doc.RootElement.GetProperty("cases").EnumerateArray())
        {
            long step = row[0].GetInt64(), index = row[1].GetInt64(), expected = row[3].GetInt64();
            int hundredths = row[2].GetInt32();
            Assert.True(expected == Swing.Offset(step, index, hundredths), $"{step} {index} {hundredths}");
            rows++;
        }

        Assert.True(rows >= 10);
    }

    private static string RepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Ample.sln"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new InvalidOperationException("Ample.sln not found above the test folder");
    }
}
