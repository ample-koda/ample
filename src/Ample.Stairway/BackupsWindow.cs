using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Ample.Core.Abstractions;

namespace Ample.Stairway;

/// <summary>
/// M6: Tools > Backups: the age of the last backup, a folder the person chooses, make a backup, list what the folder holds, verify one and restore one into a new
/// folder. Removing old backups and restoring into the open project are dangerous acts and stay with the command line (<c>ample backup prune</c>, <c>restore</c>).
/// </summary>
public sealed class BackupsWindow : Window
{
    private readonly StudioSession session;
    private readonly TextBlock age = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
    private readonly TextBox folder = new() { MinWidth = 360, IsReadOnly = true, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly CheckBox takes = new() { Content = "Include the takes", IsChecked = true, VerticalAlignment = VerticalAlignment.Center };
    private readonly ListBox list = new() { Margin = new Thickness(0, 8, 0, 8) };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel actions = new() { Orientation = Orientation.Horizontal };

    internal BackupsWindow(StudioSession session)
    {
        this.session = session;
        Title = "Backups";
        Width = 700;
        Height = 460;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        status.SetResourceReference(ForegroundProperty, "Text");
        FontSize = 12;

        StackPanel where = new() { Orientation = Orientation.Horizontal };
        where.Children.Add(folder);
        where.Children.Add(Make("Choose folder…", Choose));
        StackPanel make = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        make.Children.Add(Make("Back up now", () => Run(async () => await session.CreateBackupAsync(folder.Text, takes.IsChecked == true), refresh: true)));
        make.Children.Add(takes);
        actions.Children.Add(Make("Verify", () => OnChosen(id => session.VerifyBackupAsync(folder.Text, id), refresh: true)));
        actions.Children.Add(Make("Restore into a new folder…", Restore));

        DockPanel root = new() { Margin = new Thickness(12) };
        foreach (FrameworkElement top in new FrameworkElement[] { age, where, make })
        {
            DockPanel.SetDock(top, Dock.Top);
            root.Children.Add(top);
        }

        DockPanel.SetDock(status, Dock.Bottom);
        root.Children.Add(status);
        DockPanel.SetDock(actions, Dock.Bottom);
        root.Children.Add(actions);
        root.Children.Add(list);
        Content = root;
        AutomationProperties.SetName(this, "Backups");
        AutomationProperties.SetName(folder, "Backup folder");
        AutomationProperties.SetName(list, "Backups in the folder");
        ShowAge();
    }

    /// <summary>Gets the number of backups listed (for a test).</summary>
    public int Rows => list.Items.Count;

    internal void UseFolder(string target)
    {
        folder.Text = target;
        Refresh();
    }

    private static Button Make(string text, Action run)
    {
        Button button = new() { Content = text, Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(0, 0, 8, 0) };
        button.Click += (_, _) => run();
        return button;
    }

    private void ShowAge()
    {
        DoctorCheck check = BackupRules.Age(session.LastBackup());
        age.Text = (check.State == DoctorState.Ok ? "✔  " : "⚠  ") + check.Detail;
    }

    private void Choose()
    {
        Microsoft.Win32.OpenFolderDialog dialog = new() { Title = "Choose the folder that holds the backups" };
        if (dialog.ShowDialog(this) == true) UseFolder(dialog.FolderName);
    }

    private void Refresh()
    {
        list.Items.Clear();
        status.Text = string.Empty;
        try
        {
            foreach ((string id, string text) in session.ListBackups(folder.Text)) list.Items.Add(new ListBoxItem { Content = text, Tag = id });
            if (list.Items.Count > 0) list.SelectedIndex = 0;
            else status.Text = "There is no backup in this folder yet.";
        }
        catch (Exception ex) when (Expected(ex))
        {
            status.Text = ex.Message;
        }
    }

    private void OnChosen(Func<string, Task<string>> work, bool refresh)
    {
        if (list.SelectedItem is not ListBoxItem { Tag: string id }) { status.Text = "Choose a backup in the list first."; return; }
        Run(() => work(id), refresh);
    }

    private void Restore()
    {
        if (list.SelectedItem is not ListBoxItem) { status.Text = "Choose a backup in the list first."; return; }
        Microsoft.Win32.OpenFolderDialog dialog = new() { Title = "Choose a new, empty folder to restore into" };
        if (dialog.ShowDialog(this) == true) OnChosen(id => session.RestoreBackupAsync(folder.Text, id, dialog.FolderName), refresh: false);
    }

    private async void Run(Func<Task<string>> work, bool refresh)
    {
        IsEnabled = false;
        status.Text = "Working…";
        try
        {
            string done = await work();
            if (refresh) Refresh();
            status.Text = done;
            ShowAge();
        }
        catch (Exception ex) when (Expected(ex))
        {
            status.Text = ex.Message;
        }
        finally
        {
            IsEnabled = true;
        }
    }

    private static bool Expected(Exception ex) =>
        ex is AmpleException or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or InvalidDataException;
}
