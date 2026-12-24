using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Ample.Serendipity;

/// <summary>What Compare reads: the files of two states and what differs between them.</summary>
/// <param name="from">The reference of the first state.</param>
/// <param name="to">The reference of the second state.</param>
/// <param name="cancellationToken">Stops the read.</param>
/// <returns>The files that differ.</returns>
public delegate Task<IReadOnlyList<ComparedFile>> CompareReader(string from, string to, CancellationToken cancellationToken);

/// <summary>
/// The Compare tab (the native twin of <c>compareDialog</c> in <c>web/app/history.js</c>): any two states of the project (a branch, a tag, a revision), the files
/// that differ with their added and removed lines, and the lines of the chosen file. The newest choice wins: what an older one finds is dropped.
/// </summary>
public sealed class CompareView : DockPanel
{
    private const string About = "Changes from A to B, file by file. A branch means its saved tip: edits that are not saved are not part of it.";
    private readonly CompareReader read;
    private readonly ComboBox before = Picker("A (before)");
    private readonly ComboBox after = Picker("B (after)");
    private readonly ListBox files = HistoryLists.Make("Changed files", rows: true);
    private readonly TextBlock count = NeonParts.Label(string.Empty, "Text", 12, bold: true);
    private readonly TextBlock about = NeonParts.Label(About, "Muted", 11.5);
    private readonly TextBlock note = NeonParts.Label(string.Empty, "Muted", 12);
    private readonly Border lines = new();
    private CancellationTokenSource? reading;
    private HistoryModel? model;
    private bool filling;

    /// <summary>Initializes a new instance of the <see cref="CompareView"/> class.</summary>
    /// <param name="read">Reads what differs between two states.</param>
    public CompareView(CompareReader read)
    {
        this.read = read ?? throw new ArgumentNullException(nameof(read));
        SetResourceReference(BackgroundProperty, "Panel");
        AutomationProperties.SetName(this, "Compare");
        Button swap = NeonParts.Small("⇄", "Swap A and B", "Swap A and B");
        swap.Margin = new Thickness(8, 0, 8, 0);
        swap.Click += (_, _) => Choose((after.SelectedItem as CompareRef)?.Reference, (before.SelectedItem as CompareRef)?.Reference);
        before.SelectionChanged += (_, _) => Changed();
        after.SelectionChanged += (_, _) => Changed();
        files.SelectionChanged += (_, _) => ShowFile((files.SelectedItem as ListBoxItem)?.Tag as ComparedFile);
        Grid bar = new() { Margin = new Thickness(10, 8, 10, 2) };   // one row: the two pickers share what the captions leave
        foreach (UIElement part in new UIElement[] { Caption("A (before)"), before, swap, Caption("B (after)"), after })
        {
            bool picker = ReferenceEquals(part, before) || ReferenceEquals(part, after);
            Grid.SetColumn(part, bar.ColumnDefinitions.Count);
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = picker ? new GridLength(1, GridUnitType.Star) : GridLength.Auto, MaxWidth = picker ? 360 : double.PositiveInfinity });
            bar.Children.Add(part);
        }

        SetDock(bar, Dock.Top);
        about.Margin = new Thickness(10, 2, 10, 6);
        SetDock(about, Dock.Top);
        Children.Add(bar);
        Children.Add(about);

        DockPanel left = new() { Margin = new Thickness(10, 0, 0, 8) };
        count.Margin = new Thickness(0, 0, 0, 6);
        SetDock(count, Dock.Top);
        left.Children.Add(count);
        left.Children.Add(files);
        DockPanel right = new() { Margin = new Thickness(8, 0, 10, 8) };
        note.TextWrapping = TextWrapping.Wrap;
        note.Margin = new Thickness(0, 0, 0, 6);
        SetDock(note, Dock.Top);
        right.Children.Add(note);
        right.Children.Add(lines);
        Grid body = new();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(280), MinWidth = 140 });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
        body.ColumnDefinitions.Add(new ColumnDefinition { MinWidth = 200 });
        GridSplitter splitter = new() { HorizontalAlignment = HorizontalAlignment.Stretch, Background = System.Windows.Media.Brushes.Transparent };
        AutomationProperties.SetName(splitter, "Width of the list of files");
        Grid.SetColumn(splitter, 1);
        Grid.SetColumn(right, 2);
        body.Children.Add(left);
        body.Children.Add(splitter);
        body.Children.Add(right);
        Children.Add(body);
    }

    /// <summary>Gets the files that are listed, with their counts.</summary>
    public IReadOnlyList<string> Listed => [.. files.Items.OfType<ListBoxItem>().Select(AutomationProperties.GetName)];

    /// <summary>Gets what is said above the list of files.</summary>
    public string Summary => count.Text;

    /// <summary>Gets what is said above the lines of the chosen file.</summary>
    public string Note => note.Text;

    /// <summary>Gets the two states that are chosen.</summary>
    public (string? From, string? To) Pair => ((before.SelectedItem as CompareRef)?.Reference, (after.SelectedItem as CompareRef)?.Reference);

    /// <summary>Gives the pickers a history; the two states stay chosen while they are there, and are compared again (a branch may have moved on).</summary>
    /// <param name="shown">The history, or null when there is none.</param>
    /// <param name="why">What is said when there is none.</param>
    public void Show(HistoryModel? shown, string? why = null)
    {
        (string? from, string? to) = Pair;
        model = shown;
        if (shown is not null && shown.History.Nodes.Count > 0)
        {
            Choose(from, to);
            return;
        }

        reading?.Cancel();
        reading = null;
        filling = true;
        try
        {
            before.ItemsSource = after.ItemsSource = null;
        }
        finally
        {
            filling = false;
        }

        files.Items.Clear();
        ShowFile(null);
        count.Text = why ?? "This project has no history yet. Save all or make a checkpoint to begin.";
    }

    /// <summary>Compares two states.</summary>
    /// <param name="from">The first one (a branch, a tag or a revision), or null for studio.</param>
    /// <param name="to">The second one, or null for the current branch.</param>
    public void Choose(string? from, string? to)
    {
        if (model is null) return;
        string a = model.QualifyRef(string.IsNullOrEmpty(from) ? "studio" : from)!, b = model.QualifyRef(string.IsNullOrEmpty(to) ? model.History.Current : to)!;
        IReadOnlyList<CompareRef> refs = model.CompareRefs(a, b);
        filling = true;
        try
        {
            before.ItemsSource = refs;
            after.ItemsSource = refs;
            before.SelectedItem = refs.FirstOrDefault(r => r.Reference == a);
            after.SelectedItem = refs.FirstOrDefault(r => r.Reference == b);
        }
        finally
        {
            filling = false;
        }

        Changed();
    }

    private static ComboBox Picker(string name)
    {
        ComboBox box = new() { MaxDropDownHeight = 420, DisplayMemberPath = nameof(CompareRef.Label), IsTextSearchEnabled = true, VerticalAlignment = VerticalAlignment.Center };
        TextSearch.SetTextPath(box, nameof(CompareRef.Label));
        VirtualizingPanel.SetIsVirtualizing(box, true);
        AutomationProperties.SetName(box, name);
        return box;
    }

    private static TextBlock Caption(string text)
    {
        TextBlock caption = NeonParts.Label(text, "Muted", 12);
        caption.Margin = new Thickness(0, 0, 6, 0);
        return caption;
    }

    private async void Changed()
    {
        if (filling || Pair is not ({ } from, { } to)) return;
        reading?.Cancel();
        using CancellationTokenSource mine = new();
        reading = mine;
        string? kept = ((files.SelectedItem as ListBoxItem)?.Tag as ComparedFile)?.Path;
        files.Items.Clear();
        ShowFile(null);
        count.Text = "Reading...";
        try
        {
            IReadOnlyList<ComparedFile> found = await read(from, to, mine.Token);
            if (!ReferenceEquals(reading, mine)) return;   // a newer choice replaced this one
            count.Text = found.Count == 0 ? "No differences" : found.Count == 1 ? "1 file changed" : $"{found.Count} files changed";
            foreach (ComparedFile file in found) files.Items.Add(Row(file));
            files.SelectedItem = files.Items.OfType<ListBoxItem>().FirstOrDefault(i => ((ComparedFile)i.Tag).Path == kept) ?? (files.Items.Count > 0 ? files.Items[0] : null);
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException
            or Ample.Core.Abstractions.AmpleException or Microsoft.Data.Sqlite.SqliteException)
        {
            if (ReferenceEquals(reading, mine)) count.Text = ex.Message;
        }
        finally
        {
            if (ReferenceEquals(reading, mine)) reading = null;
        }
    }

    private static ListBoxItem Row(ComparedFile file)
    {
        DockPanel row = new() { Margin = new Thickness(6, 3, 6, 3) };
        TextBlock counts = NeonParts.Label(file.Counts, "Muted", 11.5);
        SetDock(counts, Dock.Right);
        TextBlock change = NeonParts.Label(file.Change, "Muted", 11.5);
        change.Margin = new Thickness(8, 0, 8, 0);
        SetDock(change, Dock.Right);
        row.Children.Add(counts);
        row.Children.Add(change);
        row.Children.Add(NeonParts.Label(file.Path, "Text", 12));
        ListBoxItem item = new() { Content = row, Tag = file, ToolTip = file.Path, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(item, $"{file.Path} {file.Change} {file.Counts}");
        return item;
    }

    private void ShowFile(ComparedFile? file)
    {
        lines.Child = null;
        note.Text = file is null ? string.Empty
            : file.Binary ? "Binary file: line diff unavailable."
            : file.Before == file.After ? "No textual difference."
            : file.OnlyLineEnds ? "Only the ends of the lines differ (the line ends, or the last line has none)." : string.Empty;
        note.Visibility = note.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (file is null || file.Binary || file.Before == file.After) return;
        lines.Child = new DiffView((LabelOf(before), file.Before), (LabelOf(after), file.After));
    }

    private static string LabelOf(ComboBox box) => (box.SelectedItem as CompareRef)?.Label ?? string.Empty;
}
