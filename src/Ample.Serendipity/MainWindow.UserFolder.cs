using AvalonDock.Layout;

namespace Ample.Serendipity;

/// <summary>The places of the main window that hold a path: the chip of the project, the tooltips of the tabs and the Solution Explorer.</summary>
public partial class MainWindow
{
    // the folder of the project as its name: a project that is the user folder has no account name in the title bar
    private void ShowProjectChip(string root)
    {
        ProjectChipText.Text = UserFolderText.NameOf(root);
        ProjectChip.ToolTip = UserFolderText.Shown(root);
    }

    // after the setting "User folder in paths" changed: what was written once is written again
    private void ShowUserFolder()
    {
        if (session is { } open) ShowProjectChip(open.ProjectRoot);
        foreach (LayoutDocument item in Dock.Layout.Descendents().OfType<LayoutDocument>())
        {
            if (item.Content is IStudioDocument doc) item.ToolTip = UserFolderText.Shown(doc.Path);
            else if (item.Content is ReduxView && session is { } current) item.ToolTip = ReduxTip(current.ProjectRoot);
        }

        Explorer.ShowUserFolder();
    }

    private static string ReduxTip(string root) => "The black box of " + UserFolderText.Shown(root);
}
