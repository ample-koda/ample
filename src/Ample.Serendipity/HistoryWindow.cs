using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Ample.Serendipity;

/// <summary>
/// The history of a branch or a tag, read-only (opened from the Outline; the native twin of the web's History tab, first part): the revisions of the line with
/// their notes, newest first, the files of a revision, and a file of that revision compared with the file as it is now. "Restore this file…" asks with the same
/// comparison and puts the old text back into the file as one change that Undo takes back (the way AMPLE Redux restores). Nothing in the history is changed.
/// </summary>
public sealed class HistoryWindow : Window
{
    private readonly string projectRoot;
    private readonly ListBox revisions = new() { MinWidth = 260 };
    private readonly ListBox files = new() { MaxHeight = 140, Margin = new Thickness(0, 0, 0, 6) };
    private readonly Border compare = new();
    private readonly TextBlock status = NeonParts.Label(string.Empty, "Muted", 11.5);
    private readonly Button restore = NeonParts.Small("Restore this file…", "Restore this file", "Put this version of the file back (one change, Undo takes it back)");
    private OutlineNode? shown;
    private (string Path, string Text)? chosen;
    private int ticket;
    private string? wanted;   // the file to choose once the first revision is read

    /// <summary>Initializes a new instance of the <see cref="HistoryWindow"/> class.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="title">What is shown ("Branch garage", "Tag v1").</param>
    /// <param name="list">The revisions, newest first.</param>
    /// <param name="file">The file to choose in the first revision, or null.</param>
    public HistoryWindow(string projectRoot, string title, IReadOnlyList<OutlineNode> list, string? file = null)
    {
        wanted = file;
        this.projectRoot = projectRoot ?? throw new ArgumentNullException(nameof(projectRoot));
        ArgumentNullException.ThrowIfNull(list);
        Title = "History: " + title;
        Width = 1000;
        Height = 640;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        AutomationProperties.SetName(revisions, "Revisions");
        AutomationProperties.SetName(files, "Files of the revision");
        foreach (OutlineNode n in list)
        {
            string at = n.At.Length >= 16 ? n.At[..16].Replace('T', ' ') : n.At;
            string text = $"{OutlineModel.ShortId(n.NodeId)}  {at}  {n.Message}{(n.Kind.Length > 0 ? "  (" + n.Kind + ")" : string.Empty)}";
            ListBoxItem item = new() { Content = NeonParts.Label(text, "Text", 12), Tag = n };
            AutomationProperties.SetName(item, text);
            revisions.Items.Add(item);
        }

        revisions.SelectionChanged += (_, _) => ShowRevision((revisions.SelectedItem as ListBoxItem)?.Tag as OutlineNode);
        files.SelectionChanged += (_, _) => _ = ShowFileAsync((files.SelectedItem as ListBoxItem)?.Tag as (string Path, string Data)?);
        restore.IsEnabled = false;
        restore.Click += async (_, _) => await RestoreChosenAsync();
        DockPanel right = new() { Margin = new Thickness(10, 0, 0, 0) };
        DockPanel foot = new() { Margin = new Thickness(0, 6, 0, 0) };
        DockPanel.SetDock(restore, Dock.Right);
        foot.Children.Add(restore);
        foot.Children.Add(status);
        DockPanel.SetDock(files, Dock.Top);
        DockPanel.SetDock(foot, Dock.Bottom);
        right.Children.Add(files);
        right.Children.Add(foot);
        right.Children.Add(compare);
        Grid grid = new() { Margin = new Thickness(10) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(320) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(right, 1);
        grid.Children.Add(revisions);
        grid.Children.Add(right);
        Content = grid;
        status.Text = list.Count == 0 ? "This line has no revisions to show." : "Choose a revision, then a file, to compare it with the file as it is now.";
        if (revisions.Items.Count > 0) revisions.SelectedIndex = 0;
    }

    /// <summary>Gets or sets what Restore does: puts a text back into a file of the project (the project path, the text, the label of the revision).</summary>
    public Func<string, string, string, Task>? Restore { get; set; }

    /// <summary>Gets the texts of the revision rows (newest first).</summary>
    public IReadOnlyList<string> RevisionTexts => [.. revisions.Items.OfType<ListBoxItem>().Select(AutomationProperties.GetName)];

    private void ShowRevision(OutlineNode? node)
    {
        shown = node;
        files.Items.Clear();
        compare.Child = null;
        chosen = null;
        restore.IsEnabled = false;
        if (node is null) return;
        int mine = ++ticket;
        _ = Task.Run(() => OutlineModel.FilesOf(projectRoot, node.NodeId)).ContinueWith(
            read =>
            {
                if (mine != ticket || read.Status != TaskStatus.RanToCompletion) return;
                foreach ((string path, string data) in read.Result)
                {
                    ListBoxItem item = new() { Content = NeonParts.Label(path, "Text", 12), Tag = (path, data) };
                    AutomationProperties.SetName(item, path);
                    files.Items.Add(item);
                }

                if (wanted is not null) files.SelectedItem = files.Items.OfType<ListBoxItem>().FirstOrDefault(i => AutomationProperties.GetName(i) == wanted);
                wanted = null;
                status.Text = files.Items.Count == 0 ? "This revision has no files to show." : $"{files.Items.Count} files in {OutlineModel.ShortId(node.NodeId)}.";
            },
            SynchronizationContext.Current is null ? TaskScheduler.Current : TaskScheduler.FromCurrentSynchronizationContext());
    }

    private async Task ShowFileAsync((string Path, string Data)? file)
    {
        compare.Child = null;
        chosen = null;
        restore.IsEnabled = false;
        if (file is not { } f || shown is not { } node) return;
        int mine = ++ticket;
        (string? then, string? now) = await Task.Run(() => (OutlineModel.TextOf(projectRoot, f.Data), OutlineModel.CurrentText(projectRoot, f.Path)));
        if (mine != ticket) return;   // another file or revision was chosen meanwhile
        if (then is null)
        {
            status.Text = "The content of this version is not in the takebank any more (a cleanup removed it).";
            return;
        }

        compare.Child = new DiffView(($"{OutlineModel.ShortId(node.NodeId)}", then), ("Now", now ?? string.Empty));
        chosen = (f.Path, then);
        restore.IsEnabled = Restore is not null && then != now;
        status.Text = now is null ? "The file is not in the project now." : then == now ? "The file is the same now." : string.Empty;
    }

    private async Task RestoreChosenAsync()
    {
        if (chosen is not { } c || shown is not { } node || Restore is not { } put) return;
        string label = $"{OutlineModel.ShortId(node.NodeId)} ({node.Message})";
        string now = OutlineModel.CurrentText(projectRoot, c.Path) ?? string.Empty;
        int answer = ChoiceDialog.Ask(this, "Restore " + c.Path, $"Put {c.Path} back as it was at {label}? Undo takes it back.", ["Restore", "Cancel"], ("Now", now), (label, c.Text));
        if (answer != 0) return;
        await put(c.Path, c.Text, label);
        status.Text = "Restored " + c.Path + ".";
    }
}
