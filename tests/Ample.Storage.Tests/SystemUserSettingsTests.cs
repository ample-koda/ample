using Ample.Audio.IO;

namespace Ample.Core.Tests;

/// <summary>The system-user settings: defaults of the user of this computer, a choice per project, and what a project itself may say.</summary>
public sealed class SystemUserSettingsTests : IDisposable
{
    private static readonly SystemUserSetting Tools = SystemUserSettings.CodexOwnTools;
    private static readonly SystemUserSetting Look = new("editor.look", "default", ["default", "metal"], ProjectMayChoose: true);
    private readonly string home = Path.Combine(Path.GetTempPath(), "ample-user-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly string project;

    public SystemUserSettingsTests()
    {
        Directory.CreateDirectory(home);
        project = Path.Combine(home, "songs", "one");
    }

    private string FilePath => AmpleHome.SettingsPath(home);

    public void Dispose() => Directory.Delete(home, recursive: true);

    [Fact]
    public void The_nearest_choice_decides()
    {
        Assert.Equal(new SystemUserAnswer("default", SystemUserSource.BuiltIn), SystemUserSettings.Resolve(home, Look, project));
        SystemUserSettings.SetDefault(home, Look, "metal");
        Assert.Equal(new SystemUserAnswer("metal", SystemUserSource.MyDefault), SystemUserSettings.Resolve(home, Look, project));
        Assert.Equal(new SystemUserAnswer("default", SystemUserSource.ProjectFile), SystemUserSettings.Resolve(home, Look, project, "default"));
        SystemUserSettings.SetForProject(home, Look, project, "metal");
        Assert.Equal(new SystemUserAnswer("metal", SystemUserSource.ThisProject), SystemUserSettings.Resolve(home, Look, project, "default"));
        SystemUserSettings.SetForProject(home, Look, project, null);
        SystemUserSettings.SetDefault(home, Look, null);
        Assert.Equal(SystemUserSource.BuiltIn, SystemUserSettings.Resolve(home, Look, project).Source);
    }

    [Fact]
    public void A_project_cannot_give_itself_the_tools_of_the_person()
    {
        Assert.Equal(new SystemUserAnswer("off", SystemUserSource.BuiltIn), SystemUserSettings.Resolve(home, Tools, project, "on"));
        SystemUserSettings.SetForProject(home, Tools, project + Path.DirectorySeparatorChar, "on");
        Assert.True(SystemUserSettings.Resolve(home, Tools, project).IsOn);
        Assert.False(SystemUserSettings.Resolve(home, Tools, Path.Combine(project, "inside")).IsOn);   // a project unpacked inside this one
        Assert.False(SystemUserSettings.Resolve(home, Tools, Path.GetDirectoryName(project)!).IsOn);
        Assert.False(SystemUserSettings.Resolve(home, Tools).IsOn);
    }

    [Fact]
    public void Every_setting_that_gives_access_starts_closed_and_every_setting_starts_at_one_of_its_values()
    {
        Assert.Equal((SystemUserSettings.Off, false), (Tools.BuiltIn, Tools.ProjectMayChoose));
        Assert.All(SystemUserSettings.All, s => Assert.Contains(s.BuiltIn, s.Values));
        Assert.Equal(SystemUserSettings.All.Count, SystemUserSettings.All.Select(s => s.Name).Distinct().Count());
    }

    [Theory]
    [InlineData("{ \"defaults\": { \"assistant.codexOwnTools\": \"on\"")]
    [InlineData("[]")]
    [InlineData("")]
    [InlineData("{ \"defaults\": { \"assistant.codexOwnTools\": \"on\" }, \"projects\": [] }")]
    [InlineData("{ \"defaults\": { \"assistant.codexOwnTools\": \"on\" }, \"projects\": { \"C:\\\\a\": \"off\" } }")]
    [InlineData("{ \"defaults\": { \"assistant.codexOwnTools\": \"on\" }, \"defaults\": { } }")]
    [InlineData("{ \"defaults\": { \"assistant.codexOwnTools\": \"on\" }, \"projects\": null }")]
    [InlineData("{ \"defaults\": { \"assistant.codexOwnTools\": \"on\" }, \"projects\": { \"C:\\\\a\": null } }")]
    public void A_broken_file_opens_nothing_and_is_not_written_over(string text)
    {
        File.WriteAllText(FilePath, text);
        Assert.False(SystemUserSettings.Resolve(home, Tools, project).IsOn);
        Assert.Throws<IOException>(() => SystemUserSettings.SetDefault(home, Tools, "on"));
        Assert.Throws<IOException>(() => SystemUserSettings.SetForProject(home, Tools, project, "on"));
        Assert.Equal(text, File.ReadAllText(FilePath));
    }

    [Theory]
    [InlineData("\"yes\"", false)]
    [InlineData("\"ON\"", false)]
    [InlineData("1", false)]
    [InlineData("null", false)]
    [InlineData("[\"on\"]", false)]
    [InlineData("true", true)]
    [InlineData("\"on\"", true)]
    public void Only_a_known_value_counts(string json, bool on)
    {
        File.WriteAllText(FilePath, "{ \"defaults\": { \"assistant.codexOwnTools\": " + json + " } }");
        Assert.Equal(
            on ? new SystemUserAnswer("on", SystemUserSource.MyDefault) : new SystemUserAnswer("off", SystemUserSource.BuiltIn),
            SystemUserSettings.Resolve(home, Tools, project));
        Assert.Throws<ArgumentException>(() => SystemUserSettings.SetDefault(home, Tools, "yes"));
    }

    [Fact]
    public void A_wrong_word_for_a_project_does_not_fall_through_to_a_default_that_is_on()
    {
        SystemUserSettings.SetDefault(home, Tools, "on");
        SystemUserSettings.SetForProject(home, Tools, project, "off");
        File.WriteAllText(FilePath, File.ReadAllText(FilePath).Replace("\"off\"", "\"of\"", StringComparison.Ordinal));
        Assert.False(SystemUserSettings.Resolve(home, Tools, project).IsOn);
        Assert.Equal("off", SystemUserSettings.ChoiceFor(home, Tools, project));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("1")]
    [InlineData("\"\"")]
    [InlineData("\"ON\"")]
    [InlineData("\"null\"")]
    [InlineData("[]")]
    [InlineData("{ \"value\": \"on\" }")]
    public void A_value_that_no_setting_has_counts_as_a_choice_for_the_built_in_value_and_never_as_no_choice(string json)
    {
        SystemUserSettings.SetDefault(home, Tools, "on");
        SystemUserSettings.SetForProject(home, Tools, project, "off");
        File.WriteAllText(FilePath, File.ReadAllText(FilePath).Replace("\"off\"", json, StringComparison.Ordinal));
        Assert.True(SystemUserSettings.Resolve(home, Tools).IsOn);
        Assert.Equal(new SystemUserAnswer("off", SystemUserSource.BuiltIn), SystemUserSettings.Resolve(home, Tools, project));
        Assert.Equal("off", SystemUserSettings.ChoiceFor(home, Tools, project));   // the settings page shows it as chosen, not as "my default"

        SystemUserSettings.SetForProject(home, Tools, project, null);   // taking the choice away is what makes the project follow the default again
        Assert.True(SystemUserSettings.Resolve(home, Tools, project).IsOn);
    }

    [Fact]
    public void The_two_users_of_the_file_leave_each_others_part_and_unknown_names_alone()
    {
        File.WriteAllText(FilePath, "{ \"packsFolder\": \"/packs\", \"newer\": { \"x\": 1 }, \"defaults\": { \"later.setting\": \"a\" } }");
        SystemUserSettings.SetDefault(home, Tools, "on");
        SystemUserSettings.SetForProject(home, Tools, project, "off");
        Assert.Equal("/packs", AmpleHome.ReadSettings(home).PacksFolder);
        AmpleHome.UpdateSettings(home, now => now with { PacksFolder = "/other" });
        Assert.Equal("/other", AmpleHome.ReadSettings(home).PacksFolder);
        Assert.True(SystemUserSettings.Resolve(home, Tools).IsOn);
        Assert.False(SystemUserSettings.Resolve(home, Tools, project).IsOn);
        string text = File.ReadAllText(FilePath);
        Assert.Contains("\"later.setting\": \"a\"", text, StringComparison.Ordinal);
        Assert.Contains("\"x\": 1", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Choices_made_at_the_same_moment_are_all_kept()
    {
        const int Writers = 8;
        using Barrier together = new(Writers);
        await Task.WhenAll(Enumerable.Range(0, Writers).Select(i => Task.Factory.StartNew(
            () =>
            {
                together.SignalAndWait();
                if (i == 0) AmpleHome.UpdateSettings(home, now => now with { PacksFolder = "/packs" });
                else SystemUserSettings.SetForProject(home, Tools, project + i, "on");
            },
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default)));
        Assert.Equal("/packs", AmpleHome.ReadSettings(home).PacksFolder);
        Assert.All(Enumerable.Range(1, Writers - 1), i => Assert.True(SystemUserSettings.Resolve(home, Tools, project + i).IsOn));
        Assert.Empty(Directory.EnumerateFiles(home, "*" + AtomicFile.TempSuffix));
    }
}
