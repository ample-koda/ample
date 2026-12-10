using System.Text.Json;

namespace Ample.Language.Tests;

/// <summary>The one reading of a drum grid (plan note-tools NT11): the shared tables that web/lib/test/drum-grid.test.mjs reads too.</summary>
public sealed class DrumStepGridTests
{
    private static JsonDocument Read(string name)
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Ample.sln"))) dir = Path.GetDirectoryName(dir);
        return JsonDocument.Parse(File.ReadAllText(Path.Combine(dir ?? throw new InvalidOperationException("no Ample.sln"), "spec-tests", "drum-grid", name)));
    }

    private static string Shape(DrumStep s) =>
        $"{s.Text}|{s.Base}|{s.Strength}|{s.Nudge}|{s.Roll}|{s.Chance}|{s.Extra}|{s.Level}|{s.RollStep}";

    private static string Shape(JsonElement row) =>
        string.Join('|', row.EnumerateArray().Select(e => e.ValueKind == JsonValueKind.Number ? e.GetInt32().ToString(System.Globalization.CultureInfo.InvariantCulture) : e.GetString()));

    [Fact]
    public void Every_strict_row_of_the_shared_table_reads_the_same()
    {
        using JsonDocument doc = Read("steps.json");
        foreach (JsonElement row in doc.RootElement.GetProperty("strict").EnumerateArray())
        {
            string grid = row.GetProperty("grid").GetString()!;
            IReadOnlyList<DrumStep>? steps = DrumGrid.Parse(grid, out string? error);
            if (row.TryGetProperty("error", out _))
            {
                Assert.True(steps is null && error is not null, grid);
                continue;
            }

            Assert.True(steps is not null, grid + ": " + error);
            Assert.Equal(row.GetProperty("steps").EnumerateArray().Select(Shape), steps!.Select(Shape));
        }
    }

    [Fact]
    public void The_lenient_reading_keeps_what_the_older_grids_meant()
    {
        using JsonDocument doc = Read("steps.json");
        foreach (JsonElement row in doc.RootElement.GetProperty("lenient").EnumerateArray())
        {
            Assert.Equal(row.GetProperty("levels").GetString(), string.Concat(DrumGrid.ParseLenient(row.GetProperty("grid").GetString()!).Select(s => s.Level)));
        }
    }

    [Fact]
    public void An_editor_that_changes_one_step_writes_only_that_step_back()
    {
        using JsonDocument doc = Read("edits.json");
        foreach (JsonElement row in doc.RootElement.GetProperty("cases").EnumerateArray())
        {
            string grid = row[0].GetString()!, cells = row[1].GetString()!, expected = row[2].GetString()!;
            string text = DrumGrid.Merge(cells, [.. DrumGrid.Parse(grid, out _)!.Select(s => s.Text)]);
            Assert.Equal(expected, text);
            Assert.Equal(cells, string.Concat(DrumGrid.Parse(text, out _)!.Select(s => s.Level)));
        }
    }

    [Fact]
    public void In_an_ample_1_song_a_digit_after_a_hit_is_a_step_of_its_own()
    {
        using JsonDocument doc = Read("steps.json");
        foreach (JsonElement row in doc.RootElement.GetProperty("ample1").EnumerateArray())
        {
            string grid = row.GetProperty("grid").GetString()!;
            Assert.Equal(row.GetProperty("levels").GetString(), string.Concat(DrumGrid.ParseLenient(grid, 1).Select(s => s.Level)));
            Assert.Equal(row.GetProperty("strict").GetBoolean(), DrumGrid.Parse(grid, out _, 1) is not null);
        }

        Assert.Single(DrumGrid.Parse("x7", out _)!);   // ample 2: one step at strength 7
    }

    [Fact]
    public void The_upgrade_writes_the_same_steps_and_levels_for_ample_2()
    {
        using JsonDocument doc = Read("steps.json");
        foreach (JsonElement row in doc.RootElement.GetProperty("upgrade").EnumerateArray())
        {
            string old = row[0].GetString()!, expected = row[1].GetString()!;
            string upgraded = DrumGrid.UpgradeGrids(old);
            Assert.Equal(expected, upgraded);
            foreach (string lane in old.Split([' ', ';'], StringSplitOptions.RemoveEmptyEntries).Where(l => l.Contains(':', StringComparison.Ordinal)))
            {
                string grid = lane[(lane.IndexOf(':', StringComparison.Ordinal) + 1)..].Split('@')[0];
                string now = DrumGrid.UpgradeGrids("v:" + grid)[2..];
                static IEnumerable<object> Feel(IEnumerable<DrumStep> steps) => steps.Select(s => (object)(s.Level, s.Nudge, s.Chance, s.Extra, s.Roll));
                Assert.Equal(Feel(DrumGrid.ParseLenient(grid, 1)), Feel(DrumGrid.ParseLenient(now)));
            }
        }
    }

    [Fact]
    public void Every_grid_of_the_old_characters_keeps_its_levels_through_the_upgrade()
    {
        // every grid of up to five characters of x X o f . and two digits: the ample 2 steps have the levels the ample 1 steps had, one per step
        char[] alphabet = ['x', 'X', 'o', 'f', '.', '1', '7'];
        int checkedGrids = 0;
        for (int length = 1; length <= 5; length++)
        {
            int total = (int)Math.Pow(alphabet.Length, length);
            for (int n = 0; n < total; n++)
            {
                char[] cells = new char[length];
                for (int i = 0, k = n; i < length; i++, k /= alphabet.Length) cells[i] = alphabet[k % alphabet.Length];
                string grid = new(cells);
                string now = DrumGrid.UpgradeGrids("v:" + grid)[2..];
                Assert.Equal(string.Concat(DrumGrid.ParseLenient(grid, 1).Select(s => s.Level)), string.Concat(DrumGrid.Parse(now, out _)!.Select(s => s.Level)));
                checkedGrids++;
            }
        }

        Assert.Equal(19607, checkedGrids);
    }

    [Fact]
    public void An_editor_writes_an_ample_1_grid_with_plain_digits()
    {
        using JsonDocument doc = Read("edits.json");
        foreach (JsonElement row in doc.RootElement.GetProperty("ample1").EnumerateArray())
        {
            string grid = row[0].GetString()!, cells = row[1].GetString()!, expected = row[2].GetString()!;
            string text = DrumGrid.Merge(cells, [.. DrumGrid.Parse(grid, out _, 1)!.Select(s => s.Text)], 1);
            Assert.Equal(expected, text);
            Assert.Equal(cells, string.Concat(DrumGrid.Parse(text, out _, 1)!.Select(s => s.Level)));
        }
    }

    [Fact]
    public void A_chance_is_the_same_for_the_same_seed_and_voice_and_differs_between_voices()
    {
        ulong hat = DrumGrid.VoiceKey(7, 1, "hat"), snare = DrumGrid.VoiceKey(7, 1, "snare");
        Assert.Equal(DrumGrid.VoiceKey(7, 99, "hat"), hat);   // a written seed does not depend on the block's own seed
        bool[] a = [.. Enumerable.Range(0, 64).Select(i => DrumGrid.Plays(hat, i, 50))], b = [.. Enumerable.Range(0, 64).Select(i => DrumGrid.Plays(snare, i, 50))];
        Assert.Equal(a, Enumerable.Range(0, 64).Select(i => DrumGrid.Plays(hat, i, 50)).ToArray());
        Assert.NotEqual(a, b);
        Assert.InRange(a.Count(x => x), 20, 44);
        Assert.All(Enumerable.Range(0, 64), i => Assert.True(DrumGrid.Plays(hat, i, 100)));
        Assert.NotEqual(DrumGrid.VoiceKey(null, 1, "hat"), DrumGrid.VoiceKey(null, 2, "hat"));
    }

    [Fact]
    public void Nudge_moves_by_whole_units_of_the_blocks_nudge()
    {
        Assert.Equal(1000, DrumGrid.Nudge(string.Empty));
        Assert.Equal(2500, DrumGrid.Nudge("25 %"));
        Assert.Equal(5000, DrumGrid.Nudge("90"));
        Assert.Equal(-551, DrumGrid.NudgeOffset(5512, -1, 1000));
        Assert.Equal(1102, DrumGrid.NudgeOffset(5512, 2, 1000));
        Assert.Equal(0, DrumGrid.NudgeOffset(5512, 0, 1000));
        Assert.Equal(7, DrumGrid.Seed("7"));
        Assert.Null(DrumGrid.Seed(string.Empty));
    }
}
