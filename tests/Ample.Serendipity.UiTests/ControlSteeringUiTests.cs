using System.IO;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;

namespace Ample.Serendipity.UiTests;

/// <summary>Steering a parameter with a control from the Properties window (plan C1, spec control-lanes).</summary>
[StudioCloses]
public sealed class ControlSteeringUiTests
{
    private const string Song = "composition \"controls\" { ample 1  tempo 120  master-seed 5 }\n\n"
        + "curve sweep {\n  value auto(1:0, 4:1000)\n}\n\n"
        + "filter lp at 1 for 4 {\n  cutoff 1200\n}\n\n"
        + "master out {\n  from lp.audio -> audio\n}\n";

    [UiFact]
    public void The_steer_button_of_a_parameter_writes_the_control_as_a_connection()
    {
        // the first start makes the project with its starter song; only its window is closed (disposing it would remove the scratch folder with the project)
        StudioApp first = StudioApp.Start();
        first.WaitForTab("song.amplet");
        string scratch = first.ScratchFolder;
        first.CloseApp();
        File.WriteAllText(Path.Combine(scratch, "project", "song.amplet"), Song);
        using StudioApp studio = StudioApp.Start(scratch);
        studio.WaitForTab("song.amplet");
        Assert.Equal("lp", studio.ChooseBlock("lp"));   // through the board's card list (UI Automation only, no real key: Z29)
        studio.WaitFor("Steer cutoff with a control").Patterns.Invoke.Pattern.Invoke();
        Window chooser = Retry.WhileNull(() => studio.Main.ModalWindows.FirstOrDefault(w => w.Title == "Steer cutoff"), TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(200)).Result
            ?? throw new TimeoutException("the control chooser did not open");
        chooser.FindFirstDescendant(studio.By.ByName("Steer"))!.Patterns.Invoke.Pattern.Invoke();
        UiAssert.True(Retry.WhileFalse(() => studio.StatusText().Contains("lp cutoff is steered by sweep.", StringComparison.Ordinal), TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(200)).Result, studio.StatusText());
        studio.WaitForTab("song.amplet*");
    }
}
