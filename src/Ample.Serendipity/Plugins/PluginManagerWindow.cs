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
    private readonly TextBox problems = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MinHeight = 80 };
    private readonly TextBlock status = new() { Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.Gray };
    private readonly Button scan = new() { Content = "Scan", Padding = new Thickness(10, 2, 10, 2) };
    private readonly ListBox files = new() { MinHeight = 90, MaxHeight = 190, SelectionMode = SelectionMode.Extended };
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
        Height = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Back");
        folders.Text = string.Join(Environment.NewLine, ForeignPlugins.Folders());
        System.Windows.Automation.AutomationProperties.SetName(folders, "Scan folders");
        System.Windows.Automation.AutomationProperties.SetName(found, "Plugins");
        System.Windows.Automation.AutomationProperties.SetName(scan, "Scan");
        System.Windows.Automation.AutomationProperties.SetName(files, "Plugin files");
        System.Windows.Automation.AutomationProperties.SetName(approve, "Approve");
        System.Windows.Automation.AutomationProperties.SetName(revoke, "Revoke");
        StyleFiles();
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 6) };
        buttons.Children.Add(scan);
        buttons.Children.Add(approve);
        buttons.Children.Add(revoke);
        buttons.Children.Add(status);
        approve.Margin = new Thickness(6, 0, 0, 0);
        revoke.Margin = new Thickness(6, 0, 0, 0);
        files.SelectionChanged += (_, _) => ShowSelection();
        approve.Click += (_, _) => Decide(approving: true);
        revoke.Click += (_, _) => Decide(approving: false);
        scan.Click += async (_, _) => await ScanAsync().ConfigureAwait(true);
        DockPanel root = new() { Margin = new Thickness(8) };
        Label("Scan folders, one per line", root);
        DockPanel.SetDock(folders, Dock.Top);
        root.Children.Add(folders);
        DockPanel.SetDock(buttons, Dock.Top);
        root.Children.Add(buttons);
        Label("Plugin files (a file runs only while its hash is approved; select several with Ctrl or Shift)", root);
        DockPanel.SetDock(files, Dock.Top);
        root.Children.Add(files);
        Label("Not usable", root, bottom: false);
        DockPanel.SetDock(problems, Dock.Bottom);
        root.Children.Add(problems);
        root.Children.Add(found);
        Content = root;
        if (rows is null) Fill();
        else ShowRows(rows);
    }

    private static void Label(string text, DockPanel root, bool bottom = true)
    {
        TextBlock label = new() { Text = text, Foreground = Brushes.Gainsboro, Margin = new Thickness(0, 4, 0, 2) };
        DockPanel.SetDock(label, bottom ? Dock.Top : Dock.Bottom);
        root.Children.Add(label);
    }

    private void Fill()
    {
        found.ItemsSource = PluginCatalog.Plugins.Select(p =>
            $"{p.Name} {p.Version}  ·  {p.Id}  ·  {(p.Foreign is { } f ? f.Format + " " + f.Bits + "-bit" : "Standard")}  ·  {p.Kind}  ·  {p.Params.Count} parameters").ToList();
        problems.Text = string.Join(Environment.NewLine, PluginCatalog.Problems);
        PluginAside.Start(FillWaitingAsync, "list of the plugin files");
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

        PluginAside.Start(FillWaitingAsync, "list of the plugin files");
        PluginAside.Start(ScanAsync, "scan of the plugins");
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

    private async Task ScanAsync()
    {
        scan.IsEnabled = false;
        status.Text = "Scanning…";
        try
        {
            ForeignPlugins.SetFolders(folders.Text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            await Task.Run(PluginCatalog.Scan).ConfigureAwait(true);
            Fill();
            status.Text = found.Items.Count + " plugins";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            status.Text = "The folders could not be saved: " + ex.Message;
        }
        finally
        {
            scan.IsEnabled = true;
        }
    }
}
