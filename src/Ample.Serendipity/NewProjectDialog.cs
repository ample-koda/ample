using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace Ample.Serendipity;

/// <summary>M1: the New project window: the name, the folder it goes in (typed or chosen with Browse), and what is wrong when it cannot be made.</summary>
public sealed class NewProjectDialog : Window
{
    private readonly TextBox name = new() { MinWidth = 300 };
    private readonly TextBox parent = new() { MinWidth = 300 };
    private readonly Controls.PathTextBlock problem = new() { Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap, MaxWidth = 460 };

    internal NewProjectDialog(string lastParent)
    {
        Title = "New project";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        problem.SetResourceReference(TextBlock.ForegroundProperty, "Error");
        FontFamily = new System.Windows.Media.FontFamily("Segoe UI");
        FontSize = 12;
        parent.Text = UserFolderText.Shown(StartFolder(lastParent));
        System.Windows.Automation.AutomationProperties.SetName(name, "Name");
        System.Windows.Automation.AutomationProperties.SetName(parent, "Folder");

        StackPanel root = new() { Margin = new Thickness(16) };
        root.Children.Add(Row("Name", name, null));
        Button browse = new() { Content = "Browse…", Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(6, 0, 0, 0) };
        System.Windows.Automation.AutomationProperties.SetName(browse, "Browse for the folder");
        browse.Click += (_, _) => Browse();
        root.Children.Add(Row("Folder", parent, browse));
        root.Children.Add(new TextBlock { Text = "A new folder with the name is made inside the folder.", Margin = new Thickness(0, 4, 0, 0), Opacity = 0.75 });
        root.Children.Add(problem);
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        Button create = new() { Content = "Create", Padding = new Thickness(14, 4, 14, 4), IsDefault = true };
        Button cancel = new() { Content = "Cancel", Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
        create.Click += (_, _) => Create();
        buttons.Children.Add(create);
        buttons.Children.Add(cancel);
        root.Children.Add(buttons);
        Content = root;
        Loaded += (_, _) => name.Focus();
    }

    // what the box of the folder holds, for a test
    internal string ParentText => parent.Text;

    /// <summary>Gets the folder of the new project, after Create.</summary>
    public string? Target { get; private set; }

    /// <summary>Gives the folder the window starts in: the last one when it is still there, else Documents.</summary>
    /// <param name="lastParent">The parent folder of the last new project, or empty.</param>
    /// <param name="exists">Whether a folder exists (default: the disk).</param>
    /// <returns>The folder.</returns>
    public static string StartFolder(string? lastParent, Func<string, bool>? exists = null)
    {
        exists ??= Directory.Exists;
        if (!string.IsNullOrWhiteSpace(lastParent) && Path.IsPathRooted(lastParent) && exists(lastParent)) return lastParent;
        return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    }

    /// <summary>Asks for the new project.</summary>
    /// <param name="owner">The window it belongs to.</param>
    /// <param name="lastParent">The parent folder of the last new project, or empty.</param>
    /// <returns>The folder of the project (not made yet), or null when cancelled.</returns>
    public static string? Ask(Window? owner, string lastParent)
    {
        NewProjectDialog dialog = new(lastParent) { Owner = owner };
        return dialog.ShowDialog() == true ? dialog.Target : null;
    }

    private static DockPanel Row(string label, TextBox box, Button? extra)
    {
        DockPanel row = new() { Margin = new Thickness(0, 4, 0, 4) };
        row.Children.Add(new TextBlock { Text = label, Width = 60, VerticalAlignment = VerticalAlignment.Center });
        if (extra is not null)
        {
            DockPanel.SetDock(extra, Dock.Right);
            row.Children.Add(extra);
        }

        row.Children.Add(box);
        return row;
    }

    private void Browse()
    {
        Microsoft.Win32.OpenFolderDialog dialog = new() { Title = "Choose the folder the new project goes in", InitialDirectory = StartFolder(UserFolderText.Real(parent.Text)) };
        if (dialog.ShowDialog(this) == true) parent.Text = UserFolderText.Shown(dialog.FolderName);
    }

    private void Create()
    {
        (string? path, string? why) = NewProjectRules.Target(UserFolderText.Real(parent.Text), name.Text.Trim(), p => File.Exists(p) || Directory.Exists(p));
        if (path is null)
        {
            problem.Text = why ?? "That is not a project folder.";
            return;
        }

        Target = path;
        DialogResult = true;
    }
}
