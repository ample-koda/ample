using System.IO;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;
using Xunit.Abstractions;

namespace Ample.Serendipity.UiTests;

/// <summary>"Arrange…" in the menu of the chosen blocks opens the chooser of kinds; the chosen kind writes the layout lines as one change.</summary>
[StudioCloses]
public sealed class AutoFormatUiTests(ITestOutputHelper output)
{
    private const string Song = "composition \"format\" { ample 1  tempo 120  master-seed 5 }\n\n"
        + "synth lead {\n  wave saw\n}\n\n"
        + "filter lp {\n  cutoff 1200\n  from lead.audio -> audio\n}\n\n"
        + "master out {\n  from lp.audio -> audio\n}\n";

    [RealInputUiFact]
    public void Auto_format_opens_the_chooser_and_the_chosen_kind_places_the_blocks()
    {
        StudioApp first = StudioApp.Start();
        first.WaitForTab("song.amplet");
        string scratch = first.ScratchFolder;
        first.CloseApp();
        string path = Path.Combine(scratch, "project", "song.amplet");
        File.WriteAllText(path, Song);
        using StudioApp studio = StudioApp.Start(scratch);
        studio.WaitForTab("song.amplet");
        AutomationElement board = studio.BlockBoard();
        string chosen = studio.ChooseBlock("lead");
        AutomationElement card = board.FindFirstDescendant(studio.By.ByName(chosen)) ?? throw new InvalidOperationException("no card " + chosen);
        AutomationElement other = board.FindAllChildren(studio.By.ByControlType(FlaUI.Core.Definitions.ControlType.ListItem)).FirstOrDefault(c => c.Name != chosen)
            ?? throw new InvalidOperationException("no second card");
        card.Patterns.SelectionItem.Pattern.AddToSelection();
        other.Patterns.SelectionItem.Pattern.AddToSelection();
        AutomationElement item = studio.RightClickInFront(card, "Arrange…", output.WriteLine);
        item.AsMenuItem().Invoke();
        Window chooser = Retry.WhileNull(() => studio.Main.ModalWindows.FirstOrDefault(w => w.Title == "Auto format"), TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(200)).Result
            ?? throw new TimeoutException("the chooser did not open");
        foreach (string kind in new[] { "Fit to screen", "Signal flow left → right", "Signal flow top → bottom", "Compact grid", "By groups and buses", "New blocks only" })
        {
            UiAssert.True(chooser.FindFirstDescendant(studio.By.ByName(kind)) is not null, "no choice " + kind);
        }

        chooser.FindFirstDescendant(studio.By.ByName("Compact grid"))!.Patterns.SelectionItem.Pattern.Select();
        chooser.FindFirstDescendant(studio.By.ByName("Format"))!.Patterns.Invoke.Pattern.Invoke();
        UiAssert.True(Retry.WhileFalse(() => studio.StatusText().StartsWith("Auto format: Compact grid", StringComparison.Ordinal), TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(200)).Result, studio.StatusText());
        studio.WaitForTab("song.amplet*");
    }
}
