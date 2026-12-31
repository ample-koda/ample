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
/// that differ with how many lines do, and the lines of the chosen file. The newest choice wins: what an older one finds is dropped. One side can also be the project as
/// it is now (<see cref="CompareModel.Now"/>): then a file can be put back as it is in the other one.
/// </summary>
public sealed class CompareView : DockPanel
{
    private const string About = "Changes from A to B, file by file. A branch is its newest checkpoint. Now is the open text, also when it is not saved.";
    private readonly CompareReader read;
    private readonly ComboBox before = Picker("A (before)");
    private readonly ComboBox after = Picker("B (after)");
    private readonly ListBox files = HistoryLists.Make("Changed files", rows: true);
    private readonly Controls.PathTextBlock count = NeonParts.PathLabel(string.Empty, "Text", 12, bold: true);
    private readonly TextBlock about = NeonParts.Label(About, "Muted", 11.5);
    private readonly TextBlock note = NeonParts.Label(string.Empty, "Muted", 12);
    private readonly Border lines = new();
    private readonly Button withNow = NeonParts.Small("Compare B with now", "Compare B with now", "Compare the state on the right with the project as it is now");
    private readonly Button restore = NeonParts.Small("Restore this file...", "Restore this file", "Put this file back as it is in the older checkpoint (Undo takes it back)");
    private CancellationTokenSource? reading;
    private bool readAgain;
    private HistoryModel? model;
    private IReadOnlyList<OutlineNode> also = [];   // revisions that were asked for: they can be chosen whatever their age
    private string? wanted;                         // the file to choose when the comparison is read
    private bool asked;                             // it was asked for by name, so it is said when it does not differ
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
        withNow.Click += (_, _) => Choose(Pair.To, CompareModel.Now, Chosen?.Path);
        restore.Click += (_, _) => RestoreChosen();
        files.SelectionChanged += (_, _) => ShowFile(Chosen);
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
        WrapPanel acts = new() { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, 0, 0) };
        acts.Children.Add(withNow);
        acts.Children.Add(restore);
        SetDock(acts, Dock.Bottom);
        right.Children.Add(acts);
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
        ShowActs();
    }

    /// <summary>Gets or sets what puts a file back as it is in a state, after a question (the project path, the text, what the state is called).</summary>
    public Func<string, string, string, Task>? Restore { get; set; }

    /// <summary>Gets whether one side is the project as it is now, which changes without the history.</summary>
    public bool ShowsNow => Pair.From == CompareModel.Now || Pair.To == CompareModel.Now;

    /// <summary>Gets the comparison of the chosen file, or null.</summary>
    public DiffView? Comparison => lines.Child as DiffView;

    private ComparedFile? Chosen => (files.SelectedItem as ListBoxItem)?.Tag as ComparedFile;

    // the text of the chosen file in the older state when the other side is now; null when there is nothing to put back
    private (string Path, string Text, string Label)? Older
    {
        get
        {
            if (Restore is null || Chosen is not { IsText: true } file || file.Before == file.After) return null;
            return Pair switch
            {
                (not null and not CompareModel.Now, CompareModel.Now) when file.Change != "added" => (file.Path, file.Before, LabelOf(before)),
                (CompareModel.Now, not null and not CompareModel.Now) when file.Change != "removed" => (file.Path, file.After, LabelOf(after)),
                _ => null,
            };
        }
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
            Fill(from, to);
            Read(quiet: from is not null && Pair == (from, to));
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
    /// <param name="file">The file to choose, or null to stay at the one that is chosen.</param>
    /// <param name="revisions">Revisions that can be chosen too, whatever their age; null keeps those there are.</param>
    public void Choose(string? from, string? to, string? file = null, IReadOnlyList<OutlineNode>? revisions = null)
    {
        if (model is null) return;
        also = revisions ?? also;
        Fill(from, to);
        (wanted, asked) = (file ?? Chosen?.Path, file is not null);
        Read(quiet: false);
    }

    /// <summary>Reads the same two states again and keeps the place when nothing changed.</summary>
    /// <returns>When it is shown.</returns>
    public Task RefreshAsync() => ReadAsync(quiet: true);

    private void Fill(string? from, string? to)
    {
        if (model is null) return;
        string a = model.QualifyRef(string.IsNullOrEmpty(from) ? "studio" : from)!, b = model.QualifyRef(string.IsNullOrEmpty(to) ? model.History.Current : to)!;
        string? Known(string reference) => CompareModel.IsOwn(reference) ? null : reference;
        List<CompareRef> refs = [new(CompareModel.Now, "Now"), .. model.CompareRefs(Known(a), Known(b))];
        foreach (OutlineNode n in also.Where(n => model.Node(n.NodeId) is not null))
        {
            refs.RemoveAll(r => r.Reference == n.NodeId);
            refs.Add(new(n.NodeId, $"{HistoryModel.Choice(n).Label}, {HistoryModel.TimeText(n.At)}"));   // the revisions of one branch, with their time
        }

        if (a == CompareModel.Nothing || b == CompareModel.Nothing) refs.Add(new(CompareModel.Nothing, "Before the first checkpoint"));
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

        ShowActs();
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

    private void Changed()
    {
        if (filling) return;
        (wanted, asked) = (Chosen?.Path, false);
        ShowActs();
        Read(quiet: false);
    }

    private async void Read(bool quiet) => await ReadAsync(quiet);   // what goes wrong is said above the list

    // quiet: the same states are read again; what is shown stays until something else was found
    private async Task ReadAsync(bool quiet)
    {
        if (filling || Pair is not ({ } from, { } to)) return;
        if (quiet && reading is not null)
        {
            readAgain = true;   // one read at a time: the one that runs is followed by one more
            return;
        }

        reading?.Cancel();
        using CancellationTokenSource mine = new();
        reading = mine;
        readAgain = false;
        if (!quiet)
        {
            files.Items.Clear();
            ShowFile(null);
            count.Text = "Reading...";
        }

        try
        {
            IReadOnlyList<ComparedFile> found = await read(from, to, mine.Token);
            if (!ReferenceEquals(reading, mine)) return;   // a newer choice replaced this one
            ShowFound(found, quiet);
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException
            or Ample.Core.Abstractions.AmpleException or Microsoft.Data.Sqlite.SqliteException)
        {
            if (!ReferenceEquals(reading, mine)) return;
            files.Items.Clear();
            ShowFile(null);
            count.Text = ex.Message;
        }
        finally
        {
            if (ReferenceEquals(reading, mine)) reading = null;
        }

        if (readAgain && reading is null) await ReadAsync(quiet: true);
    }

    private void ShowFound(IReadOnlyList<ComparedFile> found, bool quiet)
    {
        string summary = found.Count == 0 ? "No differences" : found.Count == 1 ? "1 file changed" : $"{found.Count} files changed";
        if (quiet && summary == count.Text && found.SequenceEqual(files.Items.OfType<ListBoxItem>().Select(i => (ComparedFile)i.Tag))) return;   // the place in the lines stays
        string? path = quiet ? Chosen?.Path : wanted;
        files.Items.Clear();
        count.Text = summary;
        foreach (ComparedFile file in found) files.Items.Add(Row(file));
        ListBoxItem? same = files.Items.OfType<ListBoxItem>().FirstOrDefault(i => ((ComparedFile)i.Tag).Path == path);
        files.SelectedItem = same ?? (files.Items.Count > 0 && (path is null || !asked) ? files.Items[0] : null);
        if (files.SelectedItem is null) ShowFile(null);
        if (same is null && asked && path is not null) Say($"{path} is the same in both.");
        asked = false;
    }

    private void Say(string text)
    {
        note.Text = text;
        note.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    // what can be done with these two states and the chosen file
    private void ShowActs()
    {
        withNow.Visibility = ShowsNow || Pair.To is null or CompareModel.Nothing ? Visibility.Collapsed : Visibility.Visible;
        restore.Visibility = ShowsNow && Restore is not null ? Visibility.Visible : Visibility.Collapsed;
        restore.IsEnabled = Older is not null;
    }

    private async void RestoreChosen()
    {
        if (Older is not { } older || Restore is not { } put) return;
        restore.IsEnabled = false;   // one question at a time
        try
        {
            await put(older.Path, older.Text, older.Label);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or Ample.Core.Abstractions.AmpleException)
        {
            Say("Not restored: " + ex.Message);
        }

        ShowActs();   // the window reads what is shown again after a restore (RefreshAsync)
    }

    private static ListBoxItem Row(ComparedFile file)
    {
        DockPanel row = new() { Margin = new Thickness(6, 3, 6, 3) };
        TextBlock what = NeonParts.Label(file.What, "Muted", 11.5);
        what.Margin = new Thickness(8, 0, 0, 0);
        SetDock(what, Dock.Right);
        row.Children.Add(what);
        row.Children.Add(NeonParts.Label(file.Path, "Text", 12));
        ListBoxItem item = new() { Content = row, Tag = file, ToolTip = file.Path, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(item, $"{file.Path} {file.What}");
        return item;
    }

    private void ShowFile(ComparedFile? file)
    {
        lines.Child = null;
        Say(file is null ? string.Empty
            : file.Binary ? "Binary file: line diff unavailable."
            : file.Before == file.After ? "No textual difference." : string.Empty);
        ShowActs();
        if (file is null || file.Binary || file.Before == file.After) return;
        lines.Child = new DiffView((LabelOf(before), file.Before), (LabelOf(after), file.After));
    }

    private static string LabelOf(ComboBox box) => (box.SelectedItem as CompareRef)?.Label ?? string.Empty;
}
