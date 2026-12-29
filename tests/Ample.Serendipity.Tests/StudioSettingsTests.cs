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
        Assert.True(File.Exists(File_));   // it stays until the next save: a second reader is told the same, and it is no first start
        StudioSettings again = StudioSettings.Load(File_);
        Assert.False(again.FirstStart);
        Assert.NotNull(again.Problem);
        Assert.False(File.Exists(File_ + ".bad2"));   // the same text is kept once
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

    [Theory]
    [InlineData("\"Editor\":{\"FontSize\":\"big\",\"WordWrap\":true}", "Editor.FontSize")]
    [InlineData("\"Editor\":{\"FontSize\":{},\"WordWrap\":true}", "Editor.FontSize")]
    [InlineData("\"LlamaStanding\":\"yes\",\"Editor\":{\"WordWrap\":true}", "LlamaStanding")]
    [InlineData("\"LlamaPlaces\":{\"C:\\\\my songs\\\\a.b|lama\":[1,\"x\"]},\"Editor\":{\"WordWrap\":true}", "LlamaPlaces")]
    public void One_bad_value_costs_that_value_only(string part, string named)
    {
        string text = "{\"RecentProjects\":[" + System.Text.Json.JsonSerializer.Serialize(folder) + "],\"Shortcuts\":{\"Keys\":{\"save\":\"Ctrl+Alt+S\"}},"
            + "\"Assistant\":{\"ClaudeAccepted\":true}," + part + "}";
        File.WriteAllText(File_, text);
        StudioSettings read = StudioSettings.Load(File_);
        Assert.Equal([folder], read.RecentProjects);
        Assert.Equal("Ctrl+Alt+S", read.Shortcuts.Keys["save"]);
        Assert.True(read.Assistant.ClaudeAccepted);
        Assert.True(read.Editor.WordWrap);
        Assert.Equal(new EditorSettings().FontSize, read.Editor.FontSize);
        Assert.Contains(named, read.Problem, StringComparison.Ordinal);
        Assert.Equal(text, File.ReadAllText(File_ + ".bad"));
        Assert.True(read.Save(File_));
        Assert.Null(StudioSettings.Load(File_).Problem);
    }

    [Fact]
    public void A_second_damaged_file_does_not_replace_the_copy_of_the_first()
    {
        File.WriteAllText(File_, "{ first");
        _ = StudioSettings.Load(File_);
        File.WriteAllText(File_, "{ second");
        Assert.Contains("settings.json.bad2", StudioSettings.Load(File_).Problem, StringComparison.Ordinal);
        Assert.Equal("{ first", File.ReadAllText(File_ + ".bad"));
        Assert.Equal("{ second", File.ReadAllText(File_ + ".bad2"));
    }

    [Fact]
    public void A_file_that_another_program_holds_is_never_written_over()
    {
        new StudioSettings { LlamaStanding = true }.Save(File_);
        StudioSettings read;
        using (new FileStream(File_, FileMode.Open, FileAccess.Read, FileShare.None)) read = StudioSettings.Load(File_);
        Assert.Contains("another program", read.Problem, StringComparison.Ordinal);
        Assert.False(read.FirstStart);
        Assert.False(read.Save(File_));
        Assert.True(StudioSettings.Load(File_).LlamaStanding);
        Assert.False(File.Exists(File_ + ".bad"));
    }

    [Fact]
    public void What_a_later_version_wrote_is_still_there_after_a_save()
    {
        File.WriteAllText(File_, """
            {"Editor":{"fontSize":17,"LineGlow":true,"Later":{"A":[1,2]}},"NewGroup":{"X":"y"},"NewNull":null,
             "Shortcuts":{"Keys":{"build":"Ctrl+Alt+B"}}}
            """);
        StudioSettings s = StudioSettings.Load(File_);
        Assert.Null(s.Problem);
        s.Shortcuts.ResetAll();
        s.Editor.FontSize = 18;
        Assert.True(s.Save(File_));
        System.Text.Json.Nodes.JsonObject file = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(File_))!.AsObject();
        Assert.True((bool)file["Editor"]!["LineGlow"]!);
        Assert.Equal(2, (int)file["Editor"]!["Later"]!["A"]![1]!);
        Assert.Equal("y", (string?)file["NewGroup"]!["X"]);
        Assert.True(file.ContainsKey("NewNull"));
        Assert.Equal(18, (double)file["Editor"]!["FontSize"]!);   // the own value is the new one, and once
        Assert.False(file["Editor"]!.AsObject().ContainsKey("fontSize"));
        Assert.DoesNotContain("Ctrl+Alt+B", File.ReadAllText(File_), StringComparison.Ordinal);   // a key that was reset does not come back
        Assert.Equal(18, StudioSettings.Load(File_).Editor.FontSize);
    }

    [Fact]
    public void What_a_later_version_wrote_stays_beside_a_value_that_does_not_read()
    {
        File.WriteAllText(File_, """{"Editor":{"FontSize":"big","LineGlow":true}}""");
        StudioSettings s = StudioSettings.Load(File_);
        Assert.NotNull(s.Problem);
        Assert.True(s.Save(File_));
        Assert.Contains("LineGlow", File.ReadAllText(File_), StringComparison.Ordinal);
        Assert.Null(StudioSettings.Load(File_).Problem);
    }

    [Fact]
    public void Two_Studios_do_not_write_over_each_other()
    {
        new StudioSettings { Editor = { FontSize = 12 } }.Save(File_);
        StudioSettings a = StudioSettings.Load(File_), b = StudioSettings.Load(File_);
        a.Editor.FontSize = 20;
        a.Assistant.ClaudeAccepted = false;
        a.Shortcuts.Keys["build"] = "Ctrl+Alt+B";
        Assert.True(a.Save(File_));
        b.Editor.WordWrap = !b.Editor.WordWrap;
        b.Shortcuts.Keys["stop"] = "Ctrl+Alt+S";
        Assert.True(b.Save(File_));
        b.Playback.LoopSong = true;   // once more: what the other wrote is still not a change of this one
        Assert.True(b.Save(File_));
        StudioSettings now = StudioSettings.Load(File_);
        Assert.Equal((20, b.Editor.WordWrap, true), (now.Editor.FontSize, now.Editor.WordWrap, now.Playback.LoopSong));
        Assert.Equal(("Ctrl+Alt+B", "Ctrl+Alt+S"), (now.Shortcuts.Keys["build"], now.Shortcuts.Keys["stop"]));
        a.Shortcuts.Keys.Remove("build");
        a.Editor.FontSize = 21;
        Assert.True(a.Save(File_));
        now = StudioSettings.Load(File_);
        Assert.Equal((21, false, true), (now.Editor.FontSize, now.Shortcuts.Keys.ContainsKey("build"), now.Shortcuts.Keys.ContainsKey("stop")));
    }

    [Fact]
    public void A_right_that_one_Studio_took_back_does_not_come_back_through_the_other()
    {
        new StudioSettings { Assistant = { ClaudeAccepted = true } }.Save(File_);
        StudioSettings a = StudioSettings.Load(File_), b = StudioSettings.Load(File_);
        a.Assistant.ClaudeAccepted = false;
        Assert.True(a.Save(File_));
        b.Editor.FontSize = 22;
        Assert.True(b.Save(File_));
        Assert.False(StudioSettings.Load(File_).Assistant.ClaudeAccepted);
    }

    [Fact]
    public void Two_first_starts_and_a_file_that_was_damaged_meanwhile_lose_nothing()
    {
        StudioSettings a = StudioSettings.Load(File_), b = StudioSettings.Load(File_);
        a.Editor.FontSize = 20;
        Assert.True(a.Save(File_));
        b.Playback.LoopSong = true;
        Assert.True(b.Save(File_));
        StudioSettings now = StudioSettings.Load(File_);
        Assert.Equal((20, true), (now.Editor.FontSize, now.Playback.LoopSong));
        File.WriteAllText(File_, "{ half");
        now.Editor.FontSize = 23;
        Assert.True(now.Save(File_));
        Assert.Equal("{ half", File.ReadAllText(File_ + ".bad"));
        Assert.Equal((23, true), (StudioSettings.Load(File_).Editor.FontSize, StudioSettings.Load(File_).Playback.LoopSong));
    }
}
