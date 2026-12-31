using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace Ample.Serendipity;

/// <summary>What the Source Control panel can start in the window. The panel draws and asks; the window acts.</summary>
public sealed class SourceControlHost
{
    /// <summary>Gets what opens the wizard that turns source control on.</summary>
    public required Action TurnOn { get; init; }

    /// <summary>Gets what turns source control off (it asks first).</summary>
    public required Action TurnOff { get; init; }

    /// <summary>Gets what saves the open files and makes a checkpoint: its message, the files in it (null: all), and whether it gets a tag. True when one was made.</summary>
    public required Func<string, IReadOnlyList<string>?, bool, Task<bool>> Checkpoint { get; init; }

    /// <summary>Gets what switches to a branch.</summary>
    public required Action<string> Switch { get; init; }

    /// <summary>Gets what makes a new branch from here.</summary>
    public required Action NewBranch { get; init; }

    /// <summary>Gets what compares a file with the newest revision.</summary>
    public required Action<ChangeRow> Compare { get; init; }

    /// <summary>Gets what opens a file.</summary>
    public required Action<ChangeRow> Open { get; init; }

    /// <summary>Gets what puts a file back as it is in the newest revision (it asks first).</summary>
    public required Action<ChangeRow> Discard { get; init; }

    /// <summary>Gets what puts every changed file back as it is in the newest checkpoint (it asks first).</summary>
    public required Action DiscardAll { get; init; }

    /// <summary>Gets what brings back what the last <see cref="DiscardAll"/> took away.</summary>
    public required Action UndoDiscardAll { get; init; }

    /// <summary>Gets what copies the project path of a file.</summary>
    public required Action<ChangeRow> CopyPath { get; init; }

    /// <summary>Gets what shows a revision in the History tab (null: the whole tab).</summary>
    public required Action<string?> ShowRevision { get; init; }

    /// <summary>Gets what opens the Branches tab.</summary>
    public required Action ShowBranches { get; init; }

    /// <summary>Gets what opens the Compare tab.</summary>
    public required Action ShowCompare { get; init; }

    /// <summary>Gets what reads the changes again.</summary>
    public required Action Refresh { get; init; }
}

/// <summary>
/// The Source Control tool window (as Git Changes in Visual Studio): the branch with its switcher, the message and the Checkpoint button (Ctrl+Enter), the changed files with
/// their letters, and the last revisions. A double click or Enter on a file compares it with the newest revision. While source control is off it is a start page.
/// </summary>
public sealed class SourceControlPanel : DockPanel
{
    private readonly ScrollViewer start = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly TextBlock startWhy = Words(string.Empty, "Muted");
    private readonly Button turnOn = NeonParts.Small("Turn on source control…", "Turn on source control", "Opens a few short steps; nothing changes before the last one");
    private readonly DockPanel work = new();
    private readonly ComboBox branches = new() { MinWidth = 110, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBox message = new()
    {
        AcceptsReturn = true,
        TextWrapping = TextWrapping.Wrap,
        MinHeight = 46,
        MaxHeight = 140,
        MaxLength = 2000,
        Padding = new Thickness(4, 3, 4, 3),
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
    };

    private readonly TextBlock hint = NeonParts.Label("What changed? (needed)", "Muted");
    private readonly Button checkpoint = NeonParts.Small("Checkpoint", "Checkpoint", "Saves the open files and makes a checkpoint (Ctrl+Enter)");
    private readonly Button andTag = NeonParts.Small("Checkpoint and tag…", "Checkpoint and tag", "Makes the checkpoint and gives it a locked name");
    private readonly Button undoDiscard = NeonParts.Small("Undo discard", "Undo discard", "Brings back the changes that were discarded");
    private readonly HashSet<string> leftOut = new(StringComparer.Ordinal);   // the files that stay out of the next checkpoint; a new change goes in
    private readonly TextBlock heading = NeonParts.Heading("Changes");
    private readonly TextBlock note = Words(string.Empty, "Muted");
    private readonly ListBox files = HistoryLists.Make("Changed files", rows: true);
    private readonly ListBox latest = HistoryLists.Make("Latest checkpoints", rows: true);
    private SourceControlFacts? facts;
    private bool filling;
    private bool locked;   // an older state is looked at: nothing may change
    private bool working;

    /// <summary>Initializes a new instance of the <see cref="SourceControlPanel"/> class.</summary>
    public SourceControlPanel()
    {
        SetResourceReference(BackgroundProperty, "Panel");
        AutomationProperties.SetName(this, "Source Control");
        BuildStart();
        BuildWork();
        Children.Add(start);
        Children.Add(work);
        ShowOff(null);
    }

    /// <summary>Gets or sets what the panel can start in the window (the window sets it before anything can be pressed).</summary>
    public SourceControlHost? Host { get; set; }

    /// <summary>Gets the changed files that are listed, as a screen reader says them.</summary>
    public IReadOnlyList<string> Listed => [.. files.Items.OfType<ListBoxItem>().Select(AutomationProperties.GetName)];

    /// <summary>Gets the revisions that are listed.</summary>
    public IReadOnlyList<string> LatestShown => [.. latest.Items.OfType<ListBoxItem>().Select(AutomationProperties.GetName)];

    /// <summary>Gets the branch the branch box shows, or null while it is empty.</summary>
    public string? CurrentBranch => branches.SelectedItem as string;

    /// <summary>Gets whether the start page is shown.</summary>
    public bool OnStartPage => start.Visibility == Visibility.Visible;

    /// <summary>Gets what the start page says about this project.</summary>
    public string StartText => startWhy.Text;

    /// <summary>Gets what is said above the list of files.</summary>
    public string Note => note.Text;

    /// <summary>Shows the start page: source control is off, or no project is open.</summary>
    /// <param name="state">The state of the project, or null without one.</param>
    public void ShowOff(SourceControlState? state)
    {
        facts = null;
        start.Visibility = Visibility.Visible;
        work.Visibility = Visibility.Collapsed;
        startWhy.Text = state is null ? "Open a project first." : state.Reason ?? "It is off for this project. No checkpoints are made until you turn it on.";
        turnOn.IsEnabled = state is { CanTurnOn: true };
    }

    /// <summary>Shows the changes of a project that has source control on.</summary>
    /// <param name="shown">What is known, or null while it is read.</param>
    /// <param name="readOnly">Whether an older state is looked at, so that nothing may change.</param>
    public void ShowOn(SourceControlFacts? shown, bool readOnly = false)
    {
        if (facts is not null && ReferenceEquals(facts, shown) && locked == readOnly && !OnStartPage) return;   // the lists keep their place
        facts = shown;
        locked = readOnly;
        start.Visibility = Visibility.Collapsed;
        work.Visibility = Visibility.Visible;
        string? chosen = Chosen?.Path;
        filling = true;
        try
        {
            branches.ItemsSource = shown?.Branches;
            branches.SelectedItem = shown?.Branch;
        }
        finally
        {
            filling = false;
        }

        branches.IsEnabled = shown is not null && !readOnly;
        files.Items.Clear();
        if (shown is null) leftOut.Clear();   // another project, or it was off
        else leftOut.IntersectWith(shown.Changes.Select(c => c.Path));
        foreach (ChangeRow row in shown?.Changes ?? []) files.Items.Add(FileRow(row));
        files.SelectedItem = files.Items.OfType<ListBoxItem>().FirstOrDefault(i => ((ChangeRow)i.Tag).Path == chosen);
        int count = files.Items.Count;
        note.Text = readOnly ? "You are looking at an older checkpoint. Exit the preview to make a new one."
            : shown is null ? "The changes are being read…"
            : shown.Problem ?? (count == 0 ? "No changes since the newest checkpoint." : string.Empty);
        note.Visibility = note.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        latest.Items.Clear();
        foreach (OutlineNode node in shown?.Latest ?? []) latest.Items.Add(RevisionRow(node, shown!.Branch));
        andTag.Visibility = shown?.Features.HasFlag(SourceControlFeatures.Tags) == true ? Visibility.Visible : Visibility.Collapsed;
        Enable();
    }

    /// <summary>Puts the keyboard in the message.</summary>
    public void FocusMessage()
    {
        if (work.Visibility == Visibility.Visible) message.Focus();
        else turnOn.Focus();
    }

    /// <summary>Shows or hides the button that takes back a "discard all".</summary>
    /// <param name="possible">Whether there is something to bring back.</param>
    public void ShowUndoDiscard(bool possible) => undoDiscard.Visibility = possible ? Visibility.Visible : Visibility.Collapsed;

    private bool CanChoose => facts?.Features.HasFlag(SourceControlFeatures.PartialCommit) == true;

    // null: all of them
    private IReadOnlyList<string>? ChosenFiles => leftOut.Count == 0 || facts is null ? null : [.. facts.Changes.Select(c => c.Path).Where(p => !leftOut.Contains(p))];

    private ChangeRow? Chosen => (files.SelectedItem as ListBoxItem)?.Tag as ChangeRow;

    private static TextBlock Words(string text, string brush)
    {
        TextBlock words = NeonParts.Label(text, brush);
        words.TextWrapping = TextWrapping.Wrap;
        words.TextTrimming = TextTrimming.None;
        return words;
    }

    /// <summary>The sentence of the start page that names the system of AMPLE itself.</summary>
    internal const string BuiltInLine = "AMPLE Flux is the source control that comes with AMPLE.";

    private void BuildStart()
    {
        StackPanel page = new() { Margin = new Thickness(14, 14, 14, 14) };
        // The page is for every system, so its title is the neutral one. Under it stands the one that comes with AMPLE, with its whole name: the mark, AMPLE Flux
        // and its line (the panel that is on has no logo).
        page.Children.Add(NeonParts.Label("Source control", "Text", 16, bold: true));
        TextBlock title = FluxMark.Wordmark(17);
        title.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        TextBlock tagline = Words(FluxMark.Tagline, "Text");
        tagline.Opacity = 0.8;
        StackPanel names = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        names.Children.Add(title);
        names.Children.Add(tagline);
        StackPanel brand = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        brand.Children.Add(FluxMark.Colour(40));
        brand.Children.Add(names);
        page.Children.Add(brand);
        foreach (string line in new[]
        {
            BuiltInLine,
            "Keep the states of this project that matter: a checkpoint is a state you can always go back to.",
            "Try something on a branch of its own, compare two versions line by line, and put back one file or everything.",
            "The history is kept in the project folder and goes along with it. Undo and AMPLE Redux work with or without it.",
        })
        {
            TextBlock words = Words(line, "Text");
            words.Margin = new Thickness(0, 8, 0, 0);
            page.Children.Add(words);
        }

        startWhy.Margin = new Thickness(0, 14, 0, 8);
        AutomationProperties.SetName(startWhy, "State of source control");
        page.Children.Add(startWhy);
        turnOn.Padding = new Thickness(12, 4, 12, 4);
        turnOn.HorizontalAlignment = HorizontalAlignment.Left;
        turnOn.Click += (_, _) => Host!.TurnOn();
        page.Children.Add(turnOn);
        start.Content = page;
    }

    private void BuildWork()
    {
        AutomationProperties.SetName(branches, "Current branch");
        branches.ToolTip = "The branch you are on. Choose another one to switch to it";
        branches.SelectionChanged += (_, _) =>
        {
            if (filling || branches.SelectedItem is not string name || name == facts?.Branch) return;
            filling = true;
            try
            {
                branches.SelectedItem = facts?.Branch;   // it changes when the switch is done: the window may still ask something
            }
            finally
            {
                filling = false;
            }

            Host!.Switch(name);
        };
        Button newBranch = NeonParts.Small("New branch…", "New branch", "A new branch that starts here");
        newBranch.Click += (_, _) => Host!.NewBranch();
        Button more = NeonParts.Small("⋯", "More source control commands", "Branches, history, compare, refresh, turn off");
        more.Click += (_, _) => HistoryMenus.Open(more, MoreMenu());
        DockPanel top = new() { Margin = new Thickness(8, 8, 8, 6) };
        SetDock(more, Dock.Right);
        SetDock(newBranch, Dock.Right);
        more.Margin = new Thickness(0);
        newBranch.Margin = new Thickness(6, 0, 4, 0);
        top.Children.Add(more);
        top.Children.Add(newBranch);
        top.Children.Add(branches);

        AutomationProperties.SetName(message, "Message of the checkpoint");
        message.SetResourceReference(Control.BackgroundProperty, "Field");
        message.SetResourceReference(Control.ForegroundProperty, "Text");
        message.SetResourceReference(Control.BorderBrushProperty, "Line");
        message.SetResourceReference(System.Windows.Controls.Primitives.TextBoxBase.CaretBrushProperty, "Text");
        message.TextChanged += (_, _) => Enable();
        message.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.Control) return;
            e.Handled = true;
            if (checkpoint.IsEnabled) Commit(tag: false);
        };
        hint.Margin = new Thickness(7, 4, 0, 0);
        hint.VerticalAlignment = VerticalAlignment.Top;
        hint.IsHitTestVisible = false;
        Grid box = new() { Margin = new Thickness(8, 0, 8, 6) };
        box.Children.Add(message);
        box.Children.Add(hint);
        checkpoint.Click += (_, _) => Commit(tag: false);
        andTag.Click += (_, _) => Commit(tag: true);
        ToolTipService.SetShowOnDisabled(checkpoint, true);
        WrapPanel buttons = new() { Margin = new Thickness(8, 0, 8, 4) };
        buttons.Children.Add(checkpoint);
        buttons.Children.Add(andTag);
        undoDiscard.Click += (_, _) => Host!.UndoDiscardAll();
        undoDiscard.Margin = new Thickness(0, 4, 4, 0);
        undoDiscard.Visibility = Visibility.Collapsed;
        buttons.Children.Add(undoDiscard);
        note.Margin = new Thickness(10, 0, 10, 4);
        AutomationProperties.SetName(note, "State of the changes");

        files.MouseDoubleClick += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Left && Chosen is { } row) Look(row);
        };
        files.PreviewKeyDown += (_, e) =>   // the list takes the space bar for itself in KeyDown
        {
            if (e.Key is not (Key.Enter or Key.Space) || Chosen is not { } row) return;
            e.Handled = true;
            if (e.Key == Key.Enter) Look(row);
            else if (Box((ListBoxItem)files.SelectedItem) is { IsEnabled: true } box) box.IsChecked = box.IsChecked != true;
        };
        HistoryMenus.Attach(files, () => Chosen is { } row ? FileMenu(row) : null);

        latest.MouseDoubleClick += (_, _) => ShowLatest();
        latest.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            ShowLatest();
        };
        Button all = NeonParts.Small("Show all", "Show all checkpoints", "Opens the History tab");
        all.Click += (_, _) => Host!.ShowRevision(null);
        DockPanel latestTop = new() { Margin = new Thickness(0, 6, 8, 2) };
        SetDock(all, Dock.Right);
        latestTop.Children.Add(all);
        TextBlock latestHeading = NeonParts.Heading("Latest checkpoints");
        latestHeading.Margin = new Thickness(latestHeading.Margin.Left, 0, 0, 0);
        latestHeading.VerticalAlignment = VerticalAlignment.Center;   // on one line with its button
        latestTop.Children.Add(latestHeading);
        DockPanel below = new() { MaxHeight = 230, Margin = new Thickness(0, 0, 0, 6) };
        SetDock(latestTop, Dock.Top);
        below.Children.Add(latestTop);
        below.Children.Add(latest);

        foreach (UIElement part in new UIElement[] { top, box, buttons, heading, note })
        {
            SetDock(part, Dock.Top);
            work.Children.Add(part);
        }

        SetDock(below, Dock.Bottom);
        work.Children.Add(below);
        work.Children.Add(files);
    }

    private void ShowLatest()
    {
        if ((latest.SelectedItem as ListBoxItem)?.Tag is OutlineNode node) Host!.ShowRevision(node.NodeId);
    }

    // a new file has nothing to be compared with: it is opened, as in Visual Studio
    private void Look(ChangeRow row) => (row.HasOlder ? Host!.Compare : Host!.Open)(row);

    private void Enable()
    {
        hint.Visibility = message.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        string? why = locked ? "You are looking at an older checkpoint." : SourceControlModel.WhyNoCheckpoint(facts, message.Text, ChosenFiles?.Count ?? int.MaxValue);
        checkpoint.IsEnabled = andTag.IsEnabled = why is null && !working;
        int all = facts?.Changes.Count ?? 0, some = ChosenFiles?.Count ?? all;
        heading.Text = facts is null ? "CHANGES" : some == all ? FormattableString.Invariant($"CHANGES ({all})") : FormattableString.Invariant($"CHANGES ({some} of {all} chosen)");
        checkpoint.ToolTip = why ?? "Saves the open files and makes a checkpoint (Ctrl+Enter)";
    }

    private async void Commit(bool tag)
    {
        if (working) return;
        string typed = message.Text;
        working = true;
        Enable();
        try
        {
            if (await Host!.Checkpoint(typed.Trim(), ChosenFiles, tag) && message.Text == typed) message.Clear();   // what was typed meanwhile stays
        }
        finally
        {
            working = false;
            Enable();
        }
    }

    private static CheckBox? Box(ListBoxItem item) => ((DockPanel)item.Content).Children.OfType<CheckBox>().FirstOrDefault();

    // whether the file goes into the next checkpoint
    private CheckBox FileBox(ChangeRow row)
    {
        CheckBox box = new()
        {
            IsChecked = !leftOut.Contains(row.Path),
            IsEnabled = !locked,
            Focusable = false,
            ToolTip = "In the checkpoint",
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0),
        };
        AutomationProperties.SetName(box, $"{row.Path} in the checkpoint");
        HistoryLists.OnToggled(box, () =>
        {
            if (box.IsChecked == true) leftOut.Remove(row.Path);
            else leftOut.Add(row.Path);
            Enable();
        });
        return box;
    }

    private ListBoxItem FileRow(ChangeRow row)
    {
        int cut = row.Path.LastIndexOf('/');
        DockPanel line = new() { Margin = new Thickness(8, 2, 10, 2) };
        TextBlock letter = NeonParts.Label(row.Letter, LetterBrush(row.Letter), 12, bold: true);
        letter.MinWidth = 14;
        letter.TextAlignment = TextAlignment.Right;
        letter.Margin = new Thickness(6, 0, 0, 0);
        SetDock(letter, Dock.Right);
        line.Children.Add(letter);
        if (row.Unsaved)
        {
            TextBlock unsaved = NeonParts.Label("not saved", "Muted", 11);
            unsaved.FontStyle = FontStyles.Italic;
            SetDock(unsaved, Dock.Right);
            line.Children.Add(unsaved);
        }

        if (CanChoose) line.Children.Add(FileBox(row));
        StackPanel name = new() { Orientation = Orientation.Horizontal };
        TextBlock file = NeonParts.Label(row.Path[(cut + 1)..]);
        if (row.Kind == WorkingChangeKind.Deleted) file.TextDecorations = TextDecorations.Strikethrough;
        name.Children.Add(file);
        if (cut > 0) name.Children.Add(NeonParts.Label("   " + row.Path[..cut], "Muted", 11));
        line.Children.Add(name);
        ListBoxItem item = new() { Content = line, Tag = row, ToolTip = row.Title };
        AutomationProperties.SetName(item, row.Title);
        KodaTargets.SetItem(item, () => KodaItems.File(row.Path));
        return item;
    }

    /// <summary>The theme colour of a letter, the same in the panel and in the Project panel.</summary>
    /// <param name="letter">The letter.</param>
    /// <returns>The key of the brush.</returns>
    internal static string LetterBrush(string letter) => letter switch { "A" => "TabActiveText", "D" => "Error", _ => "Warning" };

    private static ListBoxItem RevisionRow(OutlineNode node, string branch)
    {
        StackPanel line = new() { Margin = new Thickness(8, 2, 8, 2) };
        line.Children.Add(NeonParts.Label(node.Message));
        line.Children.Add(NeonParts.Label($"{HistoryModel.ShortId(node.NodeId)}  {HistoryModel.TimeText(node.At)}", "Muted", 11));
        ListBoxItem item = new() { Content = line, Tag = node, ToolTip = "Double-click: show it in the History tab" };
        AutomationProperties.SetName(item, $"{node.Message}, {HistoryModel.TimeText(node.At)}");
        KodaTargets.SetItem(item, () => KodaHistory.Revision(node, branch));
        return item;
    }

    private ContextMenu FileMenu(ChangeRow row)
    {
        ContextMenu menu = HistoryMenus.New(row.Path);
        HistoryMenus.Add(menu, "Open", () => Host!.Open(row), row.Kind != WorkingChangeKind.Deleted);
        HistoryMenus.Add(menu, "Compare with the newest checkpoint", () => Host!.Compare(row), row.HasOlder);
        menu.Items.Add(new Separator());
        MenuItem discard = HistoryMenus.Add(menu, row.Kind == WorkingChangeKind.Deleted ? "Put the file back…" : "Discard changes…", () => Host!.Discard(row), !locked);
        discard.ToolTip = row.HasOlder ? "The file becomes as it is in the newest checkpoint" : "This file is new: there is no older version of it";
        AddDiscardAll(menu);
        menu.Items.Add(new Separator());
        HistoryMenus.Add(menu, "Copy path in the project", () => Host!.CopyPath(row));
        return menu;
    }

    private void AddDiscardAll(ContextMenu menu) =>
        HistoryMenus.Add(menu, "Discard all changes…", () => Host!.DiscardAll(), !locked && facts?.Changes.Any(c => c.HasOlder) == true).ToolTip =
            "Every changed file becomes as it is in the newest checkpoint. New files stay";

    private ContextMenu MoreMenu()
    {
        ContextMenu menu = HistoryMenus.New("Source control");
        HistoryMenus.Add(menu, "Branches", Host!.ShowBranches);
        HistoryMenus.Add(menu, "History", () => Host!.ShowRevision(null));
        HistoryMenus.Add(menu, "Compare two checkpoints", Host!.ShowCompare);
        menu.Items.Add(new Separator());
        AddDiscardAll(menu);
        HistoryMenus.Add(menu, "Refresh", Host!.Refresh);
        menu.Items.Add(new Separator());
        HistoryMenus.Add(menu, "Turn off source control for this project…", Host!.TurnOff, !locked);
        return menu;
    }
}
