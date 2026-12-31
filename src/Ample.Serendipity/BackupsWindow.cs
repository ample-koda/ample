using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Ample.Core.Abstractions;

namespace Ample.Serendipity;

/// <summary>
/// M6: Project > Backups: the age of the last backup, a folder the person chooses, make a backup, list what the folder holds, verify one and restore one into a new
/// folder, and the dangerous acts (a dry run first, then a button that names exactly what it does): remove old backups, restore into this project, and the
/// automatic backup into the chosen folder before every dangerous act.
/// </summary>
public sealed class BackupsWindow : Window
{
    private readonly StudioSession session;
    private readonly TextBlock age = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
    private readonly TextBox folder = new() { MinWidth = 360, IsReadOnly = true, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly CheckBox takes = new() { Content = "Include the takes", IsChecked = true, VerticalAlignment = VerticalAlignment.Center };
    private readonly ListBox list = new() { Margin = new Thickness(0, 8, 0, 8) };
    private readonly Controls.PathTextBlock status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel actions = new() { Orientation = Orientation.Horizontal };
    private readonly TextBox keep = new() { Text = "5", Width = 40, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly TextBox daily = new() { Text = "7", Width = 40, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly CheckBox auto = new() { Content = "Back up into this folder before every dangerous act", VerticalAlignment = VerticalAlignment.Center };

    private readonly Func<Func<Action, Task<bool>>, Task> replaceFiles;

    /// <summary>Initializes a new instance of the <see cref="BackupsWindow"/> class.</summary>
    /// <param name="session">The project.</param>
    /// <param name="replaceFiles">Runs an act that replaces the files of the project, around the open files (<see cref="HistoryFlows.RestoreBackupAsync"/>).</param>
    internal BackupsWindow(StudioSession session, Func<Func<Action, Task<bool>>, Task> replaceFiles)
    {
        this.session = session;
        this.replaceFiles = replaceFiles;
        Title = "Backups";
        Width = 700;
        Height = 540;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        status.SetResourceReference(ForegroundProperty, "Text");
        FontSize = 12;

        StackPanel where = new() { Orientation = Orientation.Horizontal };
        where.Children.Add(folder);
        where.Children.Add(Make("Choose folder…", Choose));
        StackPanel make = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        make.Children.Add(Make("Back up now", () => Run(async () => await session.CreateBackupAsync(Target, takes.IsChecked == true), refresh: true)));
        make.Children.Add(takes);
        actions.Children.Add(Make("Verify", () => OnChosen(id => session.VerifyBackupAsync(Target, id), refresh: true)));
        actions.Children.Add(Make("Restore into a new folder…", Restore));
        actions.Children.Add(Make("Restore into this project…", RestoreInPlace));
        StackPanel tidy = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        tidy.Children.Add(Make("Remove old backups…", Prune));
        tidy.Children.Add(new TextBlock { Text = "keep newest", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) });
        tidy.Children.Add(keep);
        tidy.Children.Add(new TextBlock { Text = "and one a day for the last", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 4, 0) });
        tidy.Children.Add(daily);
        tidy.Children.Add(new TextBlock { Text = "days", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) });
        auto.Margin = new Thickness(0, 8, 0, 0);
        auto.Click += (_, _) => SetAuto();

        DockPanel root = new() { Margin = new Thickness(12) };
        foreach (FrameworkElement top in new FrameworkElement[] { age, where, make, tidy, auto })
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
        AutomationProperties.SetName(keep, "Keep the newest backups");
        AutomationProperties.SetName(daily, "Keep one backup a day for this many days");
        ShowAge();
        if (session.BackupFolder is { } known) UseFolder(known);
    }

    // the box shows the user folder in the short way; the program gets the real one
    private string Target => UserFolderText.Real(folder.Text);

    /// <summary>Gets the number of backups listed (for a test).</summary>
    public int Rows => list.Items.Count;

    internal void UseFolder(string target)
    {
        session.ChooseBackupFolder(target);   // refuses a folder that cannot hold them, before the window takes it
        folder.Text = UserFolderText.Shown(target);
        auto.IsChecked = BackupRules.AutoTarget(session.LastBackup(), target) is not null;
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
        if (dialog.ShowDialog(this) != true) return;
        try { UseFolder(dialog.FolderName); }
        catch (InvalidOperationException ex) { status.Text = ex.Message; }
    }

    private void Refresh()
    {
        list.Items.Clear();
        status.Text = string.Empty;
        try
        {
            foreach ((string id, string text) in session.ListBackups(Target)) list.Items.Add(new ListBoxItem { Content = text, Tag = id });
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
        if (dialog.ShowDialog(this) == true) OnChosen(id => session.RestoreBackupAsync(Target, id, dialog.FolderName), refresh: false);
    }

    private void SetAuto()
    {
        try
        {
            session.SetAutoBackup(Target, auto.IsChecked == true);
            status.Text = auto.IsChecked == true ? "A backup into this folder is made before every dangerous act." : "No automatic backup before dangerous acts.";
        }
        catch (Exception ex) when (Expected(ex))
        {
            auto.IsChecked = false;
            status.Text = ex.Message;
        }
    }

    private async void Prune()
    {
        (Ample.Storage.Backup.PruneRules? rules, string? error) = BackupRules.Prune(keep.Text, daily.Text);
        if (rules is null) { status.Text = error!; return; }
        string target = Target;
        await AskAsync(new DangerousActModel(
            stop => session.PlanPruneAsync(target, rules, stop),
            (shown, typed, reason, stop) => session.PruneBackupsAsync(target, rules, shown, typed, reason, stop),
            () => session.AboutBackups(target),
            (into, stop) => session.CreateBackupAsync(into, true, stop)), "Old backups removed.");
    }

    private async void RestoreInPlace()
    {
        if (list.SelectedItem is not ListBoxItem { Tag: string id }) { status.Text = "Choose a backup in the list first."; return; }
        string target = Target;
        status.Text = string.Empty;
        await replaceFiles(before => AskAsync(
            new DangerousActModel(
                stop => session.PlanRestoreInPlaceAsync(target, id, stop),
                (shown, typed, reason, stop) =>
                {
                    before();
                    return session.RestoreInPlaceAsync(target, id, shown, typed, reason, stop);
                },
                () => session.AboutBackups(target),
                (into, stop) => session.CreateBackupAsync(into, true, stop)),
            $"Restored {id} into this project. Files that were not in the backup are in .ample/tmp/restore-trash-*."));
    }

    // the one dialog of the dangerous acts; the list and the age are read again afterwards (the act or a backup from the dialog can change both)
    private async Task<bool> AskAsync(DangerousActModel model, string done)
    {
        IsEnabled = false;
        status.Text = "Working out what would change…";
        bool did = false;
        try
        {
            did = await DangerousActWindow.AskAsync(this, model);
            Refresh();
            status.Text = did ? done : "Nothing was changed.";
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

        return did;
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
