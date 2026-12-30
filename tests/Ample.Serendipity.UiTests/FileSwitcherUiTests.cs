using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;

namespace Ample.Serendipity.UiTests;

/// <summary>The quick file switcher in the real window (only UI Automation patterns, no real keys or mouse).</summary>
[StudioCloses]
public sealed class FileSwitcherUiTests
{
    [UiFact]
    public void Go_to_file_lists_the_files_of_the_project_and_finds_one_by_a_few_letters()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        studio.Menu("File", "Go to file…");
        AutomationElement box = Retry.WhileNull(() => studio.FindAnywhere("Open a file of the project"), TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(200)).Result
            ?? throw new TimeoutException("the file switcher did not open");
        AutomationElement list = studio.FindAnywhere("Files of the project") ?? throw new InvalidOperationException("no list");
        studio.Need(Retry.WhileNull(() => list.FindFirstDescendant(studio.By.ByName("song.amplet")), TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(200)).Result);
        box.Patterns.Value.Pattern.SetValue("sng");   // letters in order: still the song
        studio.Need(Retry.WhileNull(() => list.FindFirstDescendant(studio.By.ByName("song.amplet")), TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(200)).Result);
        box.Patterns.Value.Pattern.SetValue("zzzz");   // nothing matches
        UiAssert.True(Retry.WhileFalse(() => list.FindAllChildren().Length == 0, TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(200)).Result);
    }
}
