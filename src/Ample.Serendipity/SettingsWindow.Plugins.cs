using System.Windows;
using System.Windows.Controls;
using Ample.Plugins.Standard;

namespace Ample.Serendipity;

public sealed partial class SettingsWindow
{
    partial void PluginFolders(StackPanel row, SettingItem item) => row.Children.Add(PluginFolderList(item));

    private StackPanel PluginFolderList(SettingItem item)
    {
        StackPanel list = new() { Margin = new Thickness(0, 4, 0, 0) };
        void Fill()
        {
            list.Children.Clear();
            List<string> chosen = [.. ForeignPlugins.Folders()];
            IReadOnlyList<PluginFolderSuggestions.Suggestion> offered = PluginFolderSuggestions.Find();
            List<(string Folder, string Source)> all = [.. offered.Select(s => (s.Folder, s.Source))];
            all.AddRange(chosen.Where(c => !all.Any(a => string.Equals(a.Folder, c, StringComparison.OrdinalIgnoreCase))).Select(c => (c, "added")));
            foreach ((string folder, string source) in all)
            {
                bool on = chosen.Any(c => string.Equals(c, folder, StringComparison.OrdinalIgnoreCase));
                CheckBox box = new() { Content = folder + "  (" + source + ")", IsChecked = on, Margin = new Thickness(0, 1, 0, 1) };
                System.Windows.Automation.AutomationProperties.SetName(box, "Search " + folder);
                box.Click += (_, _) =>
                {
                    List<string> now = [.. ForeignPlugins.Folders().Where(c => !string.Equals(c, folder, StringComparison.OrdinalIgnoreCase))];
                    if (box.IsChecked == true) now.Add(folder);
                    ForeignPlugins.SetFolders(now);
                    Changed?.Invoke();
                };
                list.Children.Add(box);
            }

            if (ForeignPlugins.FoldersProblem() is { } problem)
            {
                list.Children.Add(new TextBlock { Text = problem, TextWrapping = TextWrapping.Wrap, Foreground = System.Windows.Media.Brushes.IndianRed });
            }

            if (all.Count == 0) list.Children.Add(new TextBlock { Text = "No plugin folders" });
        }

        Button add = new() { Content = "Add folder…", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0), Padding = new Thickness(10, 2, 10, 2) };
        System.Windows.Automation.AutomationProperties.SetName(add, item.Title + ": add folder");
        add.Click += (_, _) =>
        {
            Microsoft.Win32.OpenFolderDialog dialog = new() { Title = "Plugin folder" };
            if (dialog.ShowDialog(this) != true || !System.IO.Path.IsPathRooted(dialog.FolderName)) return;
            ForeignPlugins.SetFolders([.. ForeignPlugins.Folders().Where(c => !string.Equals(c, dialog.FolderName, StringComparison.OrdinalIgnoreCase)), dialog.FolderName]);
            Fill();
            Changed?.Invoke();
        };
        Fill();
        Button manage = new() { Content = "Plugins…", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0), Padding = new Thickness(10, 2, 10, 2) };
        System.Windows.Automation.AutomationProperties.SetName(manage, item.Title + ": plugins");
        manage.Click += (_, _) => new Ample.Serendipity.Plugins.PluginManagerWindow { Owner = this }.Show();
        StackPanel whole = new();
        whole.Children.Add(list);
        StackPanel buttons = new() { Orientation = Orientation.Horizontal };
        add.Margin = new Thickness(0, 6, 8, 0);
        buttons.Children.Add(add);
        buttons.Children.Add(manage);
        whole.Children.Add(buttons);
        return whole;
    }
}
