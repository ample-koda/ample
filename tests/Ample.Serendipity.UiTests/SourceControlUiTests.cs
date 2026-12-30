using System.Drawing;
using System.IO;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Tools;

namespace Ample.Serendipity.UiTests;

/// <summary>Source control with the real mouse in the real Studio.</summary>
[StudioCloses]
public sealed class SourceControlUiTests
{
    // so long that the Undo of the bar stands above the cross of the tab
    private const string Branch = "idea-for-the-end";

    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// The notice with Undo goes at the first click, so the second click of a double click falls on what lies under it. When the notice was a bar above the documents
    /// that was the cross of the tab, and the song closed.
    /// </summary>
    [RealInputUiFact]
    public async Task A_double_click_on_the_Undo_of_a_dropped_branch_leaves_the_song_open()
    {
        using StudioApp first = StudioApp.Start();   // kept until the end: disposing it removes the scratch folder
        first.WaitForTab("song.amplet");
        first.CloseApp();
        string home = Path.Combine(first.ScratchFolder, "home");
        Directory.CreateDirectory(home);
        using (StudioSession session = await StudioSession.OpenAsync(first.ProjectFolder, StudioApp.FindRepositoryRoot()))
        {
            session.SourceControlChoices = new SourceControlChoices(home);
            session.SourceControlChoices.Write(session.ProjectRoot, AmpleSourceControl.ProviderId, true);
            session.RefreshSourceControl();
            await session.ForkAsync(Branch, null);
        }

        using StudioApp studio = StudioApp.Start(first.ScratchFolder, new Dictionary<string, string> { ["AMPLE_HOME"] = home });
        studio.WaitForTab("song.amplet");
        studio.Menu("Project", "Source control", "Branches");
        UiAssert.True(Retry.WhileFalse(() => studio.WaitFor("Drop " + Branch).IsEnabled, Wait, Poll).Result, "the branch can be dropped");
        ClickUndo(studio, 2);
        ClickUndo(studio, 3);

        // one click on the cross still closes the song
        Rectangle tab = studio.Need(studio.DocumentTab("song.amplet")).Parent.BoundingRectangle;
        studio.Click(Middle(Cross(studio, tab)), FlaUI.Core.Input.MouseButton.Left);
        UiAssert.True(Retry.WhileFalse(() => studio.DocumentTab("song.amplet") is null, Wait, Poll).Result, "the cross closes the song");
        studio.Pictures("sc33-closed");
    }

    private static void ClickUndo(StudioApp studio, int clicks)
    {
        int before = Undos(studio).Length;
        studio.WaitFor("Drop " + Branch).Patterns.Invoke.Pattern.Invoke();   // in a small window the button can be out of sight; the mouse is for Undo
        UiAssert.True(Retry.WhileFalse(() => Undos(studio).Length > before, Wait, Poll).Result, "the notice with Undo is there");
        Rectangle undo = Undos(studio).Select(studio.PlaceOf).OrderByDescending(r => r.Bottom).First();   // the notice lies at the foot of the documents
        studio.Pictures($"sc33-{clicks}-before");
        Rectangle tab = studio.Need(studio.DocumentTab("song.amplet")).Parent.BoundingRectangle;
        UiAssert.True(undo.Top > tab.Bottom, $"Undo {undo} lies over the documents, below the tab {tab}");
        Point at = Middle(undo);
        studio.MoveTo(at);
        studio.Clicks(at, clicks, 90);   // the pace of a hand; the notice has to be gone before the next click

        UiAssert.True(Retry.WhileFalse(() => Undos(studio).Length == before, Wait, Poll).Result, "the notice went");
        UiAssert.True(Retry.WhileFalse(() => studio.WaitFor("Drop " + Branch).IsEnabled, Wait, Poll).Result, "the branch is back");
        studio.Pictures($"sc33-{clicks}-after");
        studio.Need(studio.DocumentTab("song.amplet"));   // the song is still open
        UiAssert.True(studio.Main.ModalWindows.Length == 0, "no question came");
    }

    // a tab that is not the active one has its cross only under the mouse
    private static Rectangle Cross(StudioApp studio, Rectangle tab)
    {
        studio.MoveTo(Middle(tab));
        Rectangle? cross = Retry.WhileNull(
            () => studio.Main.FindAllDescendants(studio.By.ByControlType(ControlType.Button)).Select(e => e.BoundingRectangle)
                .Where(r => r.Width > 0 && tab.Contains(Middle(r))).OrderByDescending(r => r.Right).Select(r => (Rectangle?)r).FirstOrDefault(),
            Wait, Poll).Result;
        return cross ?? throw new TimeoutException("the tab has no cross" + studio.Dump());
    }

    private static Point Middle(AutomationElement of) => Middle(of.BoundingRectangle);

    private static Point Middle(Rectangle at) => new(at.X + (at.Width / 2), at.Y + (at.Height / 2));

    private static AutomationElement[] Undos(StudioApp studio) =>
        [.. studio.Main.FindAllDescendants(studio.By.ByName("Undo").And(studio.By.ByControlType(ControlType.Button)))];
}
