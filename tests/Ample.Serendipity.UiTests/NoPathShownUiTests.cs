namespace Ample.Serendipity.UiTests;

/// <summary>The window never shows a path on this computer (it carries the name of the person's profile folder): only names inside the project.</summary>
[StudioCloses]
public sealed class NoPathShownUiTests
{
    [UiFact]
    public void No_text_of_the_window_holds_the_path_of_the_project_or_a_user_profile_folder()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        string[] names = [.. studio.Main.FindAllDescendants().Select(e => e.Properties.Name.ValueOrDefault ?? string.Empty)];
        Assert.DoesNotContain(names, n => n.Contains(studio.ScratchFolder, StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(names, n => n.Contains("\\Users\\", StringComparison.OrdinalIgnoreCase) || n.Contains("AppData", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(names, n => n == "song.amplet");   // the name of the file is shown instead
    }
}
