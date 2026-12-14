using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>The Studio settings file: recent projects, a missing or damaged file, and safe saving.</summary>
public sealed class StudioSettingsTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-studio-settings-" + Guid.NewGuid().ToString("N"));

    public StudioSettingsTests() => Directory.CreateDirectory(folder);

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private string File_ => Path.Combine(folder, "settings.json");

    [Fact]
    public void A_missing_file_gives_the_defaults()
    {
        Assert.Empty(StudioSettings.Load(File_).RecentProjects);
    }

    [Fact]
    public void A_project_moves_to_the_front_without_a_duplicate_in_any_letter_case()
    {
        StudioSettings s = new();
        string a = Path.Combine(folder, "A"), b = Path.Combine(folder, "b");
        s.AddRecent(a);
        s.AddRecent(b);
        s.AddRecent(a.ToUpperInvariant() + Path.DirectorySeparatorChar);
        Assert.Equal(2, s.RecentProjects.Count);
        Assert.Equal(a.ToUpperInvariant(), s.RecentProjects[0]);
    }

    [Fact]
    public void Only_the_newest_ten_are_kept()
    {
        StudioSettings s = new();
        for (int i = 0; i < 25; i++) s.AddRecent(Path.Combine(folder, "p" + i));
        Assert.Equal(StudioSettings.MaxRecent, s.RecentProjects.Count);
        Assert.EndsWith("p24", s.RecentProjects[0]);
    }

    [Fact]
    public void Saved_settings_are_read_back_and_no_temporary_file_stays()
    {
        StudioSettings s = new();
        s.AddRecent(folder);
        Assert.True(s.Save(File_));
        Assert.False(File.Exists(File_ + ".tmp"));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(File_)!, "*" + Ample.Audio.IO.AtomicFile.TempSuffix));   // the random temporary file of #2546 is moved too
        Assert.Single(StudioSettings.Load(File_).RecentProjects);
    }

    [Fact]
    public void A_damaged_file_is_kept_aside_and_gives_the_defaults()
    {
        File.WriteAllText(File_, "{ this is not json");
        Assert.Empty(StudioSettings.Load(File_).RecentProjects);
        Assert.True(File.Exists(File_ + ".bad"));
        Assert.False(File.Exists(File_));
    }

    [Fact]
    public void Entries_from_the_file_that_are_not_full_paths_are_dropped()
    {
        string good = Path.Combine(folder, "good");
        string goodJson = System.Text.Json.JsonSerializer.Serialize(good);
        File.WriteAllText(File_, "{\"recentProjects\":[\"relative/path\",\"..\\\\x\",\"\"," + goodJson + "," + goodJson + "]}");
        StudioSettings s = StudioSettings.Load(File_);
        Assert.Equal([good], s.RecentProjects);
    }

    [Theory]
    [InlineData("{\"redux\":{\"level\":\"Everything\",\"typingPauseSeconds\":5}}", ReduxLevel.Everything, 5)]
    [InlineData("{\"redux\":{\"level\":\"Nonsense\",\"typingPauseSeconds\":999}}", ReduxLevel.Steps, 30)]
    [InlineData("{\"redux\":{\"level\":\"99\",\"typingPauseSeconds\":0}}", ReduxLevel.Steps, 0.5)]
    [InlineData("{\"redux\":null}", ReduxLevel.Steps, 2)]
    [InlineData("{}", ReduxLevel.Steps, 2)]
    public void The_redux_settings_from_a_file_are_held_to_known_values(string json, ReduxLevel level, double pause)
    {
        File.WriteAllText(File_, json);
        StudioSettings s = StudioSettings.Load(File_);
        Assert.Equal(level, s.Redux.ParsedLevel);
        Assert.Equal(level.ToString(), s.Redux.Level);
        Assert.Equal(pause, s.Redux.TypingPauseSeconds);
    }

    [Fact]
    public void A_folder_that_is_gone_is_not_offered()
    {
        StudioSettings s = new();
        s.AddRecent(folder);
        s.AddRecent(Path.Combine(folder, "gone"));
        Assert.Equal([folder], s.ExistingRecent());
    }

    [Fact]
    public void Saving_into_a_place_that_cannot_be_written_says_so_and_does_not_throw()
    {
        string blocked = Path.Combine(folder, "file-not-folder");
        File.WriteAllText(blocked, "x");
        Assert.False(new StudioSettings().Save(Path.Combine(blocked, "settings.json")));
    }
}
