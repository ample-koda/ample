using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Ample.Serendipity;

/// <summary>
/// The quick file switcher (Ctrl+P, as in the web Studio): a small box at the top of the window; a few letters of a path find a file of the project, the arrows choose and Enter opens it.
/// With nothing typed the files opened last come first. The files are collected off the UI thread when the box opens.
/// </summary>
public partial class MainWindow
{
    private const int RecentFileCount = 30;
    private readonly List<string> recentFiles = [];   // project-relative paths, the one opened last first
    private Popup? fileSwitcher;

    /// <summary>Notes that a file was opened (it comes first in the switcher with nothing typed).</summary>
    private void NoteRecentFile(StudioSession current, string fullPath)
    {
        string relative = current.RelativePath(fullPath);
        recentFiles.Remove(relative);
        recentFiles.Insert(0, relative);
        if (recentFiles.Count > RecentFileCount) recentFiles.RemoveRange(RecentFileCount, recentFiles.Count - RecentFileCount);
    }

    /// <summary>Opens the file switcher (a second press while it is open puts the cursor back in it).</summary>
    private async void ShowFileSwitcher()
    {
        if (session is not { } current)
        {
            Status.Text = "Open a project to switch between its files.";
            return;
        }

        if (fileSwitcher is { IsOpen: true } open && open.Child is FrameworkElement shown && shown.Tag is TextBox typed)
        {
            typed.Focus();
            typed.SelectAll();
            return;
        }

        TextBox box = new() { MinWidth = 520, Padding = new Thickness(6, 4, 6, 4), FontSize = 13 };
        System.Windows.Automation.AutomationProperties.SetName(box, "Open a file of the project");
        ListBox list = new() { MaxHeight = 380, BorderThickness = new Thickness(0), Background = System.Windows.Media.Brushes.Transparent };
        list.SetResourceReference(Control.ForegroundProperty, "Text");
        System.Windows.Automation.AutomationProperties.SetName(list, "Files of the project");
        TextBlock hint = new() { Text = "Reading the files of the project…", Margin = new Thickness(6, 4, 6, 4), Opacity = 0.7 };
        StackPanel content = new() { Tag = box };
        content.Children.Add(box);
        content.Children.Add(hint);
        content.Children.Add(list);
        Border frame = new() { Child = content, Padding = new Thickness(4), BorderThickness = new Thickness(1), Tag = box };
        frame.SetResourceReference(Border.BackgroundProperty, "Chrome");
        frame.SetResourceReference(Border.BorderBrushProperty, "Accent");
        Popup popup = new()
        {
            Child = frame,
            PlacementTarget = this,
            Placement = PlacementMode.Relative,
            HorizontalOffset = Math.Max(0, (ActualWidth - 540) / 2),
            VerticalOffset = 40,
            StaysOpen = false,
            AllowsTransparency = true,
        };
        fileSwitcher = popup;
        IReadOnlyList<string> files = [];
        void Refresh()
        {
            list.Items.Clear();
            foreach (string path in FileSwitcher.Rank(files, box.Text, recentFiles)) list.Items.Add(path);
            if (list.Items.Count > 0) list.SelectedIndex = 0;
            hint.Text = files.Count == 0 ? hint.Text : list.Items.Count == 0 ? "No file matches." : string.Empty;
            hint.Visibility = hint.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        async void Choose()
        {
            if (list.SelectedItem is not string relative) return;
            popup.IsOpen = false;
            string full;
            try
            {
                full = Ample.Audio.IO.ProjectPath.Resolve(new Ample.Audio.IO.PhysicalFileSystem(), current.ProjectRoot, relative);
            }
            catch (Exception ex) when (ex is ArgumentException or UnauthorizedAccessException or IOException or Ample.Core.Abstractions.AmpleException)
            {
                Status.Text = relative + " cannot be opened: " + ex.Message;
                return;
            }

            await OpenFileAsync(full);
        }

        box.TextChanged += (_, _) => Refresh();
        box.PreviewKeyDown += (_, e) =>
        {
            switch (e.Key)
            {
                case Key.Down when list.Items.Count > 0:
                    list.SelectedIndex = Math.Min(list.Items.Count - 1, list.SelectedIndex + 1);
                    list.ScrollIntoView(list.SelectedItem);
                    e.Handled = true;
                    break;
                case Key.Up when list.Items.Count > 0:
                    list.SelectedIndex = Math.Max(0, list.SelectedIndex - 1);
                    list.ScrollIntoView(list.SelectedItem);
                    e.Handled = true;
                    break;
                case Key.Enter:
                    Choose();
                    e.Handled = true;
                    break;
                case Key.Escape:
                    popup.IsOpen = false;
                    e.Handled = true;
                    break;
            }
        };
        list.MouseDoubleClick += (_, _) => Choose();
        popup.IsOpen = true;
        box.Focus();
        string root = current.ProjectRoot;
        IReadOnlyList<string> collected = await Task.Run(() => FileSwitcher.Collect(root));
        if (!ReferenceEquals(fileSwitcher, popup) || !ReferenceEquals(session, current)) return;   // closed and opened again, or another project
        files = collected;
        hint.Text = files.Count == 0 ? "The project has no files the Studio can open." : string.Empty;
        Refresh();
    }
}
