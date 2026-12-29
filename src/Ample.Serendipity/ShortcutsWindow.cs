using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>
/// The shortcut overview (plan U2, Options > Keyboard shortcuts): every command that has keys in the active profile, the person's own keys marked, a search box over the
/// command, the keys and the place they work, and the list as plain text to copy, save or print. The keys are changed in the settings, not here.
/// </summary>
public sealed class ShortcutsWindow : Window
{
    private readonly IReadOnlyList<ShortcutLine> lines;
    private readonly string profileTitle;
    private readonly StackPanel list = new() { Margin = new Thickness(12, 6, 12, 12) };
    private readonly TextBox search = new() { MinWidth = 280, Padding = new Thickness(4, 2, 4, 2) };
    private IReadOnlyList<ShortcutLine> shown = [];

    internal ShortcutsWindow(IReadOnlyList<ShortcutLine> lines, string profileTitle)
    {
        this.lines = lines;
        this.profileTitle = profileTitle;
        Title = "Keyboard shortcuts";
        Width = 760;
        Height = 620;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 12;
        AutomationProperties.SetName(this, "Keyboard shortcuts");
        AutomationProperties.SetName(search, "Search the shortcuts");
        DockPanel root = new();
        StackPanel bar = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 10, 12, 0) };
        bar.Children.Add(search);
        bar.Children.Add(MakeButton("Copy as text", (_, _) => Copy()));
        bar.Children.Add(MakeButton("Save as text…", (_, _) => SaveAsText()));
        bar.Children.Add(MakeButton("Print…", (_, _) => Print()));
        DockPanel.SetDock(bar, Dock.Top);
        root.Children.Add(bar);
        TextBlock note = new()
        {
            Text = "Profile: " + profileTitle + ". Your own keys are marked; change keys in Settings > Shortcuts.",
            Margin = new Thickness(12, 6, 12, 0),
            Opacity = 0.75,
            TextWrapping = TextWrapping.Wrap,
        };
        DockPanel.SetDock(note, Dock.Top);
        root.Children.Add(note);
        root.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;
        search.TextChanged += (_, _) => Fill();
        Loaded += (_, _) => search.Focus();
        Fill();
    }

    /// <summary>Gets the number of commands shown now.</summary>
    public int Rows => shown.Count;

    /// <summary>Gets the list as it is shown now, as plain text.</summary>
    public string ShownText => ShortcutSheet.Text(shown, profileTitle);

    private static Button MakeButton(string text, RoutedEventHandler click)
    {
        Button button = new() { Content = text, Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(8, 0, 0, 0) };
        button.Click += click;
        return button;
    }

    private void Fill()
    {
        shown = ShortcutSheet.Filter(lines, search.Text);
        list.Children.Clear();
        if (shown.Count == 0) list.Children.Add(new TextBlock { Text = "No shortcut matches.", Opacity = 0.7, Margin = new Thickness(0, 4, 0, 4) });
        foreach (ShortcutLine line in shown) list.Children.Add(Row(line));
    }

    private static FrameworkElement Row(ShortcutLine line)
    {
        Grid row = new() { Margin = new Thickness(0, 2, 0, 2) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
        TextBlock keys = new() { Text = line.Keys, FontFamily = new FontFamily("Consolas"), FontWeight = line.Own ? FontWeights.Bold : FontWeights.Normal };
        TextBlock title = new() { Text = line.Title + (line.Own ? " (own keys)" : string.Empty), TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = line.Title };
        TextBlock where = new() { Text = line.Where, Opacity = 0.75 };
        Grid.SetColumn(title, 1);
        Grid.SetColumn(where, 2);
        row.Children.Add(keys);
        row.Children.Add(title);
        row.Children.Add(where);
        return row;
    }

    private void Copy()
    {
        try
        {
            Clipboard.SetText(ShownText);
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            // the clipboard is held by another program: the person can try again
        }
    }

    private void SaveAsText()
    {
        Microsoft.Win32.SaveFileDialog dialog = new() { FileName = "AMPLE Studio shortcuts.txt", Filter = "Text (*.txt)|*.txt", DefaultExt = ".txt" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            File.WriteAllText(dialog.FileName, ShownText.Replace("\n", Environment.NewLine, StringComparison.Ordinal));   // the person chose the file
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StudioMessage.Tell(this, "Keyboard shortcuts", "The file could not be written: " + ex.Message, StudioMessageKind.Warning);
        }
    }

    private void Print()
    {
        PrintDialog dialog = new();
        if (dialog.ShowDialog() != true) return;
        Paragraph text = new();
        foreach (string line in ShownText.Split('\n'))
        {
            text.Inlines.Add(new Run(line));
            text.Inlines.Add(new LineBreak());
        }

        FlowDocument page = new(text)
        {
            FontFamily = new FontFamily("Consolas"),
            FontSize = 10,
            PagePadding = new Thickness(48),
            ColumnWidth = double.PositiveInfinity,
            PageWidth = dialog.PrintableAreaWidth,
            PageHeight = dialog.PrintableAreaHeight,
        };
        dialog.PrintDocument(((IDocumentPaginatorSource)page).DocumentPaginator, "AMPLE Studio shortcuts");
    }
}
