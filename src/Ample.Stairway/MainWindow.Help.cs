using System.Windows;

namespace Ample.Stairway;

/// <summary>Help anchors in the window (plan Q2): the code of a Build Log line and Help for this block open the help page of this installation.</summary>
public partial class MainWindow
{
    // the help page is found from the AMPLE folder of this installation, never from the project
    private void OpenHelp(string anchor)
    {
        string? root = StudioSession.FindAmpleRoot();
        bool opened = HelpAnchors.Open(root, anchor);
        Status.Text = opened ? "Help: " + anchor : "The help page is not installed (docs/help/help.html), so " + anchor + " cannot be shown.";
    }

    // Q1: Help > Guide (the web's /guide/), the guide page of the view that shows, the help page (/help) and its language reference
    private void GuideClick(object sender, RoutedEventArgs e) => OpenAddress(HelpAnchors.GuideUrl(StudioSession.FindAmpleRoot()), "The guide");

    private void GuideForViewClick(object sender, RoutedEventArgs e)
    {
        string page = HelpAnchors.GuidePageFor(ActiveSong?.ViewIndex);
        OpenAddress(HelpAnchors.GuideUrl(StudioSession.FindAmpleRoot(), page), "The guide page " + page);
    }

    private void HelpPageClick(object sender, RoutedEventArgs e) => OpenAddress(HelpAnchors.PageUrl(StudioSession.FindAmpleRoot()), "The help page");

    private void LanguageReferenceClick(object sender, RoutedEventArgs e) => OpenHelp(HelpAnchors.ForSection("language-index")!);

    private void HelpForProblemClick(object sender, RoutedEventArgs e)
    {
        if (HelpAnchors.ForCode(ErrorList.SelectedDiagnostic?.Code) is not { } anchor)
        {
            Status.Text = "Choose a problem in the Error List to see its help.";
            return;
        }

        OpenHelp(anchor);
    }

    private void OpenAddress(string? url, string what)
    {
        bool opened = HelpAnchors.OpenUrl(url);
        Status.Text = opened ? what + " is open in the browser." : what + " is not installed with this AMPLE (docs/guide and docs/help), so it cannot be shown.";
    }

    private void HelpForBlockClick(object sender, RoutedEventArgs e)
    {
        if (ActiveSong?.SelectedNode is not { } block)
        {
            Status.Text = "Choose a block on the board to see its help.";
            return;
        }

        if (HelpAnchors.ForBlock(block.Type) is not { } anchor)
        {
            Status.Text = "There is no help page for " + block.Type + ".";
            return;
        }

        OpenHelp(anchor);
    }
}
