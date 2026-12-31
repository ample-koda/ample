using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace Ample.Serendipity.Plugins;

/// <summary>The plugins of this computer: the scan folders (machine setting, never a project), what was found and why other files cannot be used.</summary>
public sealed class PluginManagerWindow : Window
{
    private readonly TextBox folders = new() { AcceptsReturn = true, Height = 90, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly ListBox found = new();
    private readonly TextBox problems = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Height = 80 };
    private readonly Controls.PathTextBlock status = new() { Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.Gray };
    private readonly Button add = new() { Content = "Add folder…", Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(0, 0, 6, 0) };
    private readonly Button scan = new() { Content = "Scan", Padding = new Thickness(10, 2, 10, 2) };
    private readonly Button project = new() { Content = "Settings in this project…", Padding = new Thickness(10, 2, 10, 2), Visibility = Visibility.Collapsed };
    private readonly ListBox files = new() { SelectionMode = SelectionMode.Extended };
    private readonly Button approve = new() { Content = "Approve", Padding = new Thickness(10, 2, 10, 2), IsEnabled = false };
    private readonly Button revoke = new() { Content = "Revoke", Padding = new Thickness(10, 2, 10, 2), IsEnabled = false };

    /// <summary>Initializes a new instance of the <see cref="PluginManagerWindow"/> class.</summary>
    public PluginManagerWindow()
        : this(null)
    {
    }

    // rows given: shown as they are, the machine is not read (pictures and tests)
    internal PluginManagerWindow(List<ApprovalRow>? rows)
    {
        Title = "Plugins";
        Width = 640;
        Height = 700;
        MinWidth = 480;
        MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Back");
        folders.Text = string.Join(Environment.NewLine, ForeignPlugins.Folders().Select(UserFolderText.Shown));
        System.Windows.Automation.AutomationProperties.SetName(folders, "Scan folders");
        System.Windows.Automation.AutomationProperties.SetName(found, "Plugins");
        System.Windows.Automation.AutomationProperties.SetName(scan, "Scan");
        System.Windows.Automation.AutomationProperties.SetName(add, "Add folder");
        System.Windows.Automation.AutomationProperties.SetName(files, "Plugin files");
        System.Windows.Automation.AutomationProperties.SetName(approve, "Approve");
        System.Windows.Automation.AutomationProperties.SetName(revoke, "Revoke");
        StyleFiles();
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 6) };
        buttons.Children.Add(add);
        buttons.Children.Add(scan);
        buttons.Children.Add(approve);
        buttons.Children.Add(revoke);
        buttons.Children.Add(project);
        buttons.Children.Add(status);
        System.Windows.Automation.AutomationProperties.SetName(project, "Settings in this project");
        project.Margin = new Thickness(6, 0, 0, 0);
        project.Click += (_, _) => ProjectSettings?.Invoke();
        approve.Margin = new Thickness(6, 0, 0, 0);
        revoke.Margin = new Thickness(6, 0, 0, 0);
        files.SelectionChanged += (_, _) => ShowSelection();
        approve.Click += (_, _) => Decide(approving: true);
        revoke.Click += (_, _) => Decide(approving: false);
        add.Click += async (_, _) => await PickFoldersAsync().ConfigureAwait(true);
        scan.Click += async (_, _) => await ScanAsync().ConfigureAwait(true);
        // the two lists share the room that is left, so a larger window shows more of both; each has its own title, so that one does not seem to lie over the other
        Grid root = new() { Margin = new Thickness(8) };
        Put(root, Label("Scan folders, one per line"));
        Put(root, folders);
        Put(root, buttons);
        Put(root, Label("Plugin files (a file runs only while its hash is approved; select several with Ctrl or Shift)"));
        Put(root, Label("An approval covers the file itself, not the libraries it loads from its own folder"));
        Put(root, files, share: 3);
        Put(root, Label("Plugins"));
        Put(root, found, share: 2);
        Put(root, Label("Not usable"));
        Put(root, problems);
        Content = root;
        if (rows is null) Fill();
        else ShowRows(rows);
    }

    private Action? projectSettings;

    /// <summary>Gets or sets what opens the settings that the plugins have in the open project; null hides the button.</summary>
    internal Action? ProjectSettings
    {
        get => projectSettings;
        set
        {
            projectSettings = value;
            project.Visibility = value is null ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    private static TextBlock Label(string text) => new() { Text = text, Foreground = Brushes.Gainsboro, Margin = new Thickness(0, 6, 0, 2), TextWrapping = TextWrapping.Wrap };

    // the next row of the window: as high as what is in it, or a share of what is left
    private static void Put(Grid root, UIElement part, double share = 0)
    {
        Grid.SetRow(part, root.RowDefinitions.Count);
        root.RowDefinitions.Add(new RowDefinition { Height = share > 0 ? new GridLength(share, GridUnitType.Star) : GridLength.Auto });
        root.Children.Add(part);
    }

    private void Fill()
    {
        found.ItemsSource = PluginCatalog.Plugins.Select(p =>
            $"{p.Name} {p.Version}  ·  {p.Id}  ·  {(p.Foreign is { } f ? f.Format + " " + f.Bits + "-bit" : "Standard")}  ·  {p.Kind}  ·  {p.Params.Count} parameters").ToList();
        problems.Text = UserFolderText.InText(string.Join(Environment.NewLine, PluginCatalog.Problems));
        WindowAside.Start(this, FillWaitingAsync, "list of the plugin files", ex => status.Text = "The plugin files could not be listed: " + ex.Message);
    }

    // hashing a big file takes a while: off the UI thread
    private async Task FillWaitingAsync()
    {
        ShowRows(await Task.Run(Rows).ConfigureAwait(true));
    }

    internal void ShowRows(List<ApprovalRow> rows)
    {
        ListCollectionView view = new(rows);
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(ApprovalRow.Group)));
        files.ItemsSource = view;
        ShowSelection();
    }

    /// <summary>Selects rows by position (pictures and tests).</summary>
    /// <param name="indexes">The positions in the list as shown.</param>
    internal void SelectRows(params int[] indexes)
    {
        files.SelectedItems.Clear();
        foreach (int i in indexes) files.SelectedItems.Add(((ListCollectionView)files.ItemsSource).GetItemAt(i));
    }

    private static List<ApprovalRow> Rows()
    {
        List<(string Format, string Hash, string Name)> waiting =
            [.. ForeignPlugins.Pending().Select(p => (p.Format, p.Hash, Path.GetFileName(p.File)))];
        foreach (InstalledPlugin plugin in StandardPlugins.Discover(StandardPlugins.Root).Plugins.Where(p => !PluginApprovals.Current.Allows(p)))
        {
            waiting.Add((PluginApprovals.FormatOf(plugin), PluginApprovals.HashOf(plugin), plugin.Id + " " + plugin.Version));
        }

        return ApprovalRows.Build(waiting, PluginApprovals.Current.Read());
    }

    private IEnumerable<ApprovalRow> Selected => files.SelectedItems.OfType<ApprovalRow>();

    private void ShowSelection()
    {
        int waiting = Selected.Count(r => !r.Approved), approved = Selected.Count(r => r.Approved);
        approve.IsEnabled = waiting > 0;
        revoke.IsEnabled = approved > 0;
        approve.Content = waiting > 1 ? "Approve " + waiting : "Approve";
        revoke.Content = approved > 1 ? "Revoke " + approved : "Revoke";
    }

    private void Decide(bool approving)
    {
        List<ApprovalRow> chosen = [.. Selected];
        try
        {
            int count = approving ? ApprovalRows.Approve(PluginApprovals.Current, chosen) : ApprovalRows.Revoke(PluginApprovals.Current, chosen);
            status.Text = (approving ? "Approved " : "Revoked ") + count + (count == 1 ? " file" : " files");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            status.Text = "The approvals could not be saved: " + ex.Message;
            return;
        }

        WindowAside.Start(this, FillWaitingAsync, "list of the plugin files", ex => status.Text = "The plugin files could not be listed: " + ex.Message);
        WindowAside.Start(this, ScanAsync, "scan of the plugins", ex => status.Text = "The scan failed: " + ex.Message);
    }

    private static readonly Brush WaitingColour = Freeze(new SolidColorBrush(Color.FromRgb(0xF2, 0xA9, 0x2E)));
    private static readonly Brush ApprovedColour = Freeze(new SolidColorBrush(Color.FromRgb(0x4C, 0xC9, 0x7C)));

    private static Brush Freeze(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }

    // one row: a coloured dot and the state word (never colour alone), then the name and the details; two groups with a count each
    private void StyleFiles()
    {
        FrameworkElementFactory dot = new(typeof(System.Windows.Shapes.Ellipse));
        dot.SetValue(WidthProperty, 11.0);
        dot.SetValue(HeightProperty, 11.0);
        dot.SetValue(MarginProperty, new Thickness(0, 0, 6, 0));
        dot.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        dot.SetBinding(System.Windows.Shapes.Shape.FillProperty, new Binding(nameof(ApprovalRow.Approved)) { Converter = new StateBrush() });
        FrameworkElementFactory state = new(typeof(TextBlock));
        state.SetBinding(TextBlock.TextProperty, new Binding(nameof(ApprovalRow.State)));
        state.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(ApprovalRow.Approved)) { Converter = new StateBrush() });
        state.SetValue(WidthProperty, 68.0);
        state.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        FrameworkElementFactory name = new(typeof(TextBlock));
        name.SetBinding(TextBlock.TextProperty, new Binding(nameof(ApprovalRow.Name)));
        name.SetValue(TextBlock.ForegroundProperty, Brushes.Gainsboro);
        name.SetValue(MarginProperty, new Thickness(0, 0, 10, 0));
        FrameworkElementFactory detail = new(typeof(TextBlock));
        detail.SetBinding(TextBlock.TextProperty, new Binding(nameof(ApprovalRow.Detail)));
        detail.SetValue(TextBlock.ForegroundProperty, Brushes.Gray);
        FrameworkElementFactory row = new(typeof(StackPanel));
        row.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        row.SetValue(PaddingProperty, new Thickness(0, 2, 0, 2));
        row.AppendChild(dot);
        row.AppendChild(state);
        row.AppendChild(name);
        row.AppendChild(detail);
        files.ItemTemplate = new DataTemplate { VisualTree = row };

        FrameworkElementFactory title = new(typeof(TextBlock));
        title.SetBinding(TextBlock.TextProperty, new Binding("Name"));
        title.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        title.SetValue(TextBlock.ForegroundProperty, Brushes.WhiteSmoke);
        FrameworkElementFactory count = new(typeof(TextBlock));
        count.SetBinding(TextBlock.TextProperty, new Binding("ItemCount") { StringFormat = "  ({0})" });
        count.SetValue(TextBlock.ForegroundProperty, Brushes.Gray);
        FrameworkElementFactory header = new(typeof(StackPanel));
        header.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        header.SetValue(MarginProperty, new Thickness(0, 6, 0, 2));
        header.AppendChild(title);
        header.AppendChild(count);
        files.GroupStyle.Add(new GroupStyle { HeaderTemplate = new DataTemplate { VisualTree = header } });
    }

    private sealed class StateBrush : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) =>
            value is true ? ApprovedColour : WaitingColour;

        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) =>
            throw new NotSupportedException();
    }

    // the folders of the box as they really are, one on each line
    private string Typed() => string.Join(Environment.NewLine,
        folders.Text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(UserFolderText.Real));

    // the chosen folders come under the ones that are there, and are searched at once
    private async Task PickFoldersAsync()
    {
        Microsoft.Win32.OpenFolderDialog dialog = new() { Title = "Plugin folders", Multiselect = true };
        if (dialog.ShowDialog(this) != true) return;
        folders.Text = string.Join(Environment.NewLine, WithFolders(Typed(), dialog.FolderNames).Split(Environment.NewLine).Select(UserFolderText.Shown));
        await ScanAsync().ConfigureAwait(true);
    }

    /// <summary>Adds folders to a list with one on each line; one that is there already is not added again.</summary>
    /// <param name="text">The list.</param>
    /// <param name="chosen">The folders to add; one without a full path is left out.</param>
    /// <returns>The new list.</returns>
    internal static string WithFolders(string text, IEnumerable<string> chosen)
    {
        List<string> all = [.. text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
        foreach (string folder in chosen.Where(Path.IsPathFullyQualified))
        {
            if (!all.Any(a => Same(a, folder))) all.Add(folder);
        }

        return string.Join(Environment.NewLine, all);

        static bool Same(string a, string b) => string.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b), StringComparison.OrdinalIgnoreCase);
    }

    private async Task ScanAsync()
    {
        scan.IsEnabled = add.IsEnabled = false;
        status.Text = "Scanning…";
        try
        {
            ForeignPlugins.SetFolders(Typed().Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            await Task.Run(PluginCatalog.Scan).ConfigureAwait(true);
            Fill();
            status.Text = found.Items.Count + " plugins";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            status.Text = "The folders could not be saved: " + ex.Message;
        }
        finally
        {
            scan.IsEnabled = add.IsEnabled = true;
        }
    }
}
