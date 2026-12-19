using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;

namespace Ample.Serendipity.Tests;

/// <summary>
/// A row of the Solution Explorer lists for UI Automation only what says more than its own name (2026-12-18: a client that reads the window walks every
/// peer after a layout, and three texts per row made the explorer most of the window's peers, a layout pass of up to 3.4 s).
/// </summary>
public sealed class ExplorerAutomationTreeTests
{
    private static void OnSta(Action body)
    {
        Exception? failure = null;
        WpfThread.Run(() =>
        {
            try { body(); }
            catch (Exception exception) { failure = exception; }
        });
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
    }

    private static IEnumerable<AutomationPeer> All(AutomationPeer peer)
    {
        foreach (AutomationPeer child in peer.GetChildren() ?? [])
        {
            yield return child;
            foreach (AutomationPeer below in All(child)) yield return below;
        }
    }

    // the list of rows (a panel itself has no automation peer)
    private static ExplorerList ListOf(SolutionExplorerPanel panel) =>
        (ExplorerList)typeof(SolutionExplorerPanel).GetField("list", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(panel)!;

    [Fact]
    public void A_row_lists_no_text_that_its_name_already_says() => OnSta(() =>
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-explorer-peers-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllText(Path.Combine(folder, "song.amplet"), "composition \"t\" { ample 1 tempo 100 }\n");
            SolutionExplorerPanel panel = new();
            panel.Show(folder);
            panel.Measure(new Size(400, 600));
            panel.Arrange(new Rect(0, 0, 400, 600));
            List<AutomationPeer> rows = [.. All(UIElementAutomationPeer.CreatePeerForElement(ListOf(panel))).Where(p => p.GetClassName() == "ExplorerRow")];
            AutomationPeer song = rows.Single(r => r.GetName() == "song.amplet");
            Assert.DoesNotContain(All(song), p => p.GetAutomationControlType() == AutomationControlType.Text);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    });
}
