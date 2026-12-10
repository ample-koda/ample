using System.Windows;

namespace Ample.Serendipity;

/// <summary>M6: Tools > Backups.</summary>
public partial class MainWindow
{
    private void BackupsClick(object sender, RoutedEventArgs e)
    {
        if (session is not { } current) { Status.Text = "Open a project first."; return; }
        new BackupsWindow(current) { Owner = this }.Show();
    }
}
