namespace Ample.Cli.Tests;

public sealed class DoctorBrowserTests
{
    [Fact]
    public void Missing_koda_browser_is_a_note_with_the_install_command()
    {
        string home = Path.Combine(Path.GetTempPath(), "ample-doctor-browser-" + Guid.NewGuid().ToString("N"));

        (string level, string text, string fix) = AssistantCheck.Browser(home);

        Assert.Equal("note", level);
        Assert.Contains("not installed", text, StringComparison.Ordinal);
        Assert.Contains("ample packs install koda-browser", fix, StringComparison.Ordinal);
    }

    [Fact]
    public void An_empty_koda_browser_folder_counts_as_not_installed()
    {
        string home = Path.Combine(Path.GetTempPath(), "ample-doctor-browser-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(home, "koda-browser"));
        try
        {
            Assert.Equal("note", AssistantCheck.Browser(home).Level);
        }
        finally
        {
            Directory.Delete(home, recursive: true);
        }
    }

    [Fact]
    public void An_installed_koda_browser_is_ok_and_needs_no_fix()
    {
        string home = Path.Combine(Path.GetTempPath(), "ample-doctor-browser-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(home, "koda-browser"));
        File.WriteAllText(Path.Combine(home, "koda-browser", "marker.txt"), "x");
        try
        {
            (string level, string _, string fix) = AssistantCheck.Browser(home);

            Assert.Equal("ok", level);
            Assert.Equal(string.Empty, fix);
        }
        finally
        {
            Directory.Delete(home, recursive: true);
        }
    }

    private static readonly System.Text.Json.JsonSerializerOptions JsonOptions = new(System.Text.Json.JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    private static string BrowserHome(string? stamp)
    {
        string home = Path.Combine(Path.GetTempPath(), "ample-doctor-browser-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(home, "koda-browser"));
        File.WriteAllText(Path.Combine(home, "koda-browser", "marker.txt"), "x");
        if (stamp is not null) File.WriteAllText(Path.Combine(home, "koda-browser", KodaBrowserInstall.VersionStampName), stamp);
        return home;
    }

    [Theory]
    [InlineData("0.1.30", "0.1.31", true)]
    [InlineData("0.1.31", "0.1.31", false)]
    [InlineData("0.2.0", "0.1.31", false)]
    [InlineData("0.1.9", "0.1.10", true)]
    [InlineData("0.1.31-beta.2", "0.1.31", false)]
    [InlineData("0.1.30+abc", "0.1.31-beta", true)]
    [InlineData("", "0.1.31", true)]
    [InlineData("garbage", "0.1.31", true)]
    [InlineData("0.1.30", "garbage", false)]
    public void A_pack_is_older_when_its_version_is_lower_and_unknown_counts_as_older(string installed, string current, bool older)
    {
        Assert.Equal(older, AssistantCheck.IsOlder(installed, current));
    }

    [Fact]
    public void A_koda_browser_from_an_older_ample_is_a_note_that_asks_for_an_update_and_a_current_one_is_ok()
    {
        string old = BrowserHome("0.1.30");
        string same = BrowserHome("0.1.31");
        string none = BrowserHome(null);
        try
        {
            (string level, string text, _, bool update) = AssistantCheck.BrowserStatus(old, "0.1.31");
            Assert.Equal(("note", true), (level, update));
            Assert.Contains("0.1.30", text, StringComparison.Ordinal);
            Assert.False(AssistantCheck.BrowserStatus(same, "0.1.31").Update);
            Assert.Equal("ok", AssistantCheck.BrowserStatus(same, "0.1.31").Level);
            Assert.StartsWith("version 0.1.31:", AssistantCheck.BrowserStatus(same, "0.1.31").Text, StringComparison.Ordinal);
            Assert.True(AssistantCheck.BrowserStatus(none, "0.1.31").Update);   // an install from before the stamp: cannot be shown to be current
            Assert.False(AssistantCheck.BrowserStatus(old, null).Update);       // nothing to compare with: as before
        }
        finally
        {
            foreach (string h in new[] { old, same, none }) Directory.Delete(h, recursive: true);
        }
    }

    [Fact]
    public void The_doctor_ticks_the_update_of_koda_browser_but_never_the_first_download()
    {
        string old = BrowserHome("0.1.30");
        string missing = Path.Combine(Path.GetTempPath(), "ample-doctor-browser-" + Guid.NewGuid().ToString("N"));
        try
        {
            DoctorJson.Item update = DoctorJson.BrowserItem(old, "0.1.31");
            Assert.True(update.Fix!.Preselect);
            Assert.Contains("Update", update.Fix.Title, StringComparison.Ordinal);
            DoctorJson.Item first = DoctorJson.BrowserItem(missing, "0.1.31");
            Assert.Null(first.Fix!.Preselect);
            Assert.Contains("Download", first.Fix.Title, StringComparison.Ordinal);
            Assert.Contains("\"preselect\": true", System.Text.Json.JsonSerializer.Serialize(new[] { update }, JsonOptions), StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(old, recursive: true);
        }
    }
}
