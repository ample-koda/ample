using System.IO;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;

namespace Ample.Serendipity.UiTests;

/// <summary>Revert of a document (A7) and a song that cannot be read into blocks opening in the Source view (A8), through UI Automation patterns only.</summary>
[StudioCloses]
public sealed class RevertAndOpenUiTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(200);

    [UiFact]
    public void Revert_puts_the_saved_text_back_and_undo_brings_the_change_back()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        studio.Menu("Edit", "Find and replace…");
        studio.WaitFor("Find").Patterns.Value.Pattern.SetValue("tempo");
        studio.WaitFor("Replace with").Patterns.Value.Pattern.SetValue("tempo-changed");
        studio.WaitFor("Replace all").Patterns.Invoke.Pattern.Invoke();
        studio.WaitForTab("song.amplet*");
        studio.Menu("File", "Revert");
        studio.Need(Retry.WhileNull(() => studio.DocumentTab("song.amplet"), Wait, Poll).Result);   // no changes any more
        studio.Menu("Edit", "Undo");
        studio.Need(Retry.WhileNull(() => studio.DocumentTab("song.amplet*"), Wait, Poll).Result);  // the revert was one change
    }

    [UiFact]
    public void A_song_that_cannot_be_read_into_blocks_opens_in_the_source_view()
    {
        using StudioApp first = StudioApp.Start();   // kept until the end: disposing it removes the scratch folder
        first.WaitForTab("song.amplet");
        string scratch = first.ScratchFolder;
        first.CloseApp();

        // a block that is never closed: the text cannot be read into blocks
        File.WriteAllText(Path.Combine(scratch, "project", "song.amplet"), "composition \"broken\" { ample 1  tempo 120  master-seed 1 }\nsynth pad at 1 for 2 {\n  wave saw\n");
        using StudioApp second = StudioApp.Start(scratch);
        second.WaitForTab("song.amplet");
        AutomationElement source = second.ViewTab("Source");
        UiAssert.True(Retry.WhileFalse(() => source.Patterns.SelectionItem.PatternOrDefault?.IsSelected.ValueOrDefault == true, Wait, Poll).Result, second.StatusText());
    }
}
