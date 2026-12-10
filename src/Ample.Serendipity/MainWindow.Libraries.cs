using System.Windows;

namespace Ample.Serendipity;

/// <summary>M11: Tools > Libraries and plugins.</summary>
public partial class MainWindow
{
    private void LibrariesClick(object sender, RoutedEventArgs e)
    {
        if (session is not { } current) { Status.Text = "Open a project first."; return; }
        new LibrariesWindow(current, ActiveSong) { Owner = this }.Show();
    }
}
