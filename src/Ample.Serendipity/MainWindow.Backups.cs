using System.Windows;

namespace Ample.Serendipity;

/// <summary>M6: Project > Backups.</summary>
public partial class MainWindow
{
    private void BackupsClick(object sender, RoutedEventArgs e)
    {
        if (session is not { } current) { Status.Text = "Open a project first."; return; }
        new BackupsWindow(current, act =>
        {
            if (ReferenceEquals(session, current)) return Flows!.RestoreBackupAsync(act);
            Say("The project of this window is not open any more, so nothing was restored.", ToastKind.Error);
            return Task.CompletedTask;
        })
        { Owner = this }.Show();
    }
}
