using System.Windows;

namespace Ample.Serendipity;

/// <summary>M11: Tools > Linked folders and bundles, and the settings that the AMPLE plugins have in this project.</summary>
public partial class MainWindow
{
    private void LibrariesClick(object sender, RoutedEventArgs e)
    {
        if (session is not { } current) { Status.Text = "Open a project first."; return; }
        new LibrariesWindow(current, ActiveSong) { Owner = this }.Show();
    }

    private void ShowProjectPlugins()
    {
        if (session is not { } current) { Status.Text = "Open a project first."; return; }
        new LibrariesWindow(current, ActiveSong, pluginSettings: true) { Owner = this }.Show();
    }
}
