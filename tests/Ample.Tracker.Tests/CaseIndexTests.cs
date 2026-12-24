using System.Text.Json;
using Ample.Tracker.Formats;

namespace Ample.Tracker.Tests;

/// <summary>The list of the songs: nothing of OpenMPT's public test cases, of the effects and of the behaviours is left out.</summary>
public class CaseIndexTests
{
    private static readonly JsonElement Inventory = Corpus.Json("effects.json");

    [Theory]
    [Trait("Matrix", "KP-13")]
    [InlineData("it", 125, 0)]
    [InlineData("xm", 80, 1)]
    [InlineData("mod", 23, 0)]
    [InlineData("s3m", 22, 0)]
    public void Every_public_test_case_has_a_song_of_our_own(string format, int songs, int elsewhere)
    {
        HashSet<string> all = [.. CaseFiles.Names];
        string[] names = [.. CaseFiles.Index.GetProperty("upstream").List(format).Select(n => n.GetString()!)];
        Assert.Equal(songs, names.Length);
        Assert.Equal(songs, names.Distinct().Count());
        Assert.All(names, n => Assert.Contains($"{format}/{n}", all));
        int others = CaseFiles.Index.GetProperty("elsewhere").TryGetProperty(format, out JsonElement e) ? e.EnumerateObject().Count() : 0;
        Assert.Equal(elsewhere, others);
    }

    [Fact]
    [Trait("Matrix", "KP-13")]
    public void The_list_and_the_folder_hold_the_same_songs()
    {
        string folder = Path.Combine(Corpus.Folder, "cases");
        string[] files = [.. Directory.EnumerateFiles(folder, "*.json", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(folder, f).Replace('\\', '/')).Where(f => f != "index.json").Select(f => f[..^5])];
        Assert.Equal(CaseFiles.Names.Order(StringComparer.Ordinal), files.Order(StringComparer.Ordinal));
    }

    public static TheoryData<TrackerFormat> Formats => [.. Enum.GetValues<TrackerFormat>()];

    [Theory]
    [MemberData(nameof(Formats))]
    [Trait("Matrix", "KP-12")]
    public void Every_effect_of_a_format_has_a_song_and_one_for_the_0_that_repeats(TrackerFormat format)
    {
        JsonElement effects = Inventory.GetProperty("effects");
        foreach (TrackerEffectInfo info in TrackerEffects.For(format))
        {
            string key = $"{Name(format)} {info.Letter.TrimEnd('x', 'y')}";
            Assert.True(effects.TryGetProperty(key, out JsonElement row), $"no song has {key}");
            Assert.NotEmpty(row.List("songs"));
            // X is written with its two directions, that are songs of their own
            if (!info.Memory.Contains("repeats", StringComparison.Ordinal) || info.Effect == TrackerEffect.ExtraFinePortamento) continue;
            Assert.Contains("zero", row.List("params").Select(p => p.GetString()));
        }
    }

    [Theory]
    [MemberData(nameof(Formats))]
    [Trait("Matrix", "KP-12")]
    public void Every_command_of_the_volume_column_has_a_song(TrackerFormat format)
    {
        JsonElement volumes = Inventory.GetProperty("volumes");
        for (VolumeCommand c = VolumeCommand.None + 1; c < VolumeCommand.Raw; c++)
        {
            if (!EffectLetters.HasVolume(format, c)) continue;
            string key = $"{Name(format)} {EffectLetters.VolumeLetterOf(c)}";
            Assert.True(volumes.TryGetProperty(key, out _), $"no song has {key}");
        }
    }

    [Fact]
    [Trait("Matrix", "KP-13")]
    public void Every_behaviour_has_a_song_or_a_reason_why_not()
    {
        JsonElement quirks = Inventory.GetProperty("quirks"), silent = Inventory.GetProperty("silent");
        foreach (string word in Quirk.Names)
        {
            bool shown = quirks.TryGetProperty(word, out _), none = silent.TryGetProperty(word, out _);
            Assert.True(shown != none, $"{word}: {(shown ? "it has a song and a reason why not" : "no song shows it")}");
        }

        Assert.All(quirks.EnumerateObject(), q => Assert.True(Quirk.Of(q.Name) >= 0, q.Name));
        Assert.All(silent.EnumerateObject(), q => Assert.True(Quirk.Of(q.Name) >= 0, q.Name));
    }

    private static string Name(TrackerFormat format) => format.ToString().ToLowerInvariant();
}
