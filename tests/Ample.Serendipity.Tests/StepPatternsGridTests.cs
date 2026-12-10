using System.IO;
using System.Text.Json;

namespace Ample.Serendipity.Tests;

/// <summary>The drum step editor of Serendipity with the full steps of NT11: the shared vectors that web/lib/test/drum-grid.test.mjs reads too.</summary>
public sealed class StepPatternsGridTests
{
    private static JsonDocument Read(string name)
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Ample.sln"))) dir = Path.GetDirectoryName(dir);
        return JsonDocument.Parse(File.ReadAllText(Path.Combine(dir ?? throw new InvalidOperationException("no Ample.sln"), "spec-tests", "drum-grid", name)));
    }

    [Fact]
    public void A_click_writes_the_same_text_as_the_web_and_keeps_every_other_step()
    {
        using JsonDocument doc = Read("editor.json");
        int width = doc.RootElement.GetProperty("width").GetInt32();
        foreach (JsonElement row in doc.RootElement.GetProperty("cases").EnumerateArray())
        {
            string pattern = row[0].GetString()!, expected = row[4].GetString()!;
            int voice = row[1].GetInt32(), step = row[2].GetInt32();
            IReadOnlyList<char> cycle = row[3].GetString() == "drum" ? StepPatterns.DrumCycle : StepPatterns.VelocityCycle;
            (IReadOnlyList<DrumVoice> voices, _, string? error) = StepPatterns.ParseDrums(pattern, width);
            Assert.Null(error);
            DrumVoice[] next = [.. voices.Select((v, i) => i == voice ? v with { Steps = StepPatterns.CycleCell(v.Steps, step, cycle, width) } : v)];
            Assert.Equal(expected, StepPatterns.FormatDrums(next));
        }
    }

    [Fact]
    public void A_click_in_an_ample_1_song_writes_digits_as_steps_of_their_own()
    {
        using JsonDocument doc = Read("editor.json");
        int width = doc.RootElement.GetProperty("width").GetInt32();
        foreach (JsonElement row in doc.RootElement.GetProperty("ample1").EnumerateArray())
        {
            string pattern = row[0].GetString()!, expected = row[4].GetString()!;
            int voice = row[1].GetInt32(), step = row[2].GetInt32();
            IReadOnlyList<char> cycle = row[3].GetString() == "drum" ? StepPatterns.DrumCycle : StepPatterns.VelocityCycle;
            (IReadOnlyList<DrumVoice> voices, _, string? error) = StepPatterns.ParseDrums(pattern, width, 1);
            Assert.Null(error);
            DrumVoice[] next = [.. voices.Select((v, i) => i == voice ? v with { Steps = StepPatterns.CycleCell(v.Steps, step, cycle, width) } : v)];
            Assert.Equal(expected, StepPatterns.FormatDrums(next, 1));
        }
    }

    [Fact]
    public void A_grid_that_is_not_a_grid_says_why()
    {
        (IReadOnlyList<DrumVoice> voices, _, string? error) = StepPatterns.ParseDrums("kick:r40", 16);
        Assert.Empty(voices);
        Assert.Contains("may only hold", error, StringComparison.Ordinal);
    }
}
