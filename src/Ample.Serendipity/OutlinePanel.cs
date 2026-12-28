using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>One row of the Blocks list of the Outline.</summary>
/// <param name="Name">The block (or the id of a group).</param>
/// <param name="Title">What the row shows.</param>
/// <param name="Type">The type chip ("drums", "mixer", "group").</param>
/// <param name="Class">The class of the block (stable, pinned, live) that colours the chip; groups are stable.</param>
/// <param name="Group">Whether it is a group of the board.</param>
/// <param name="Line">The line of the block in the song (0 for a group).</param>
public sealed record OutlineBlock(string Name, string Title, string Type, string Class, bool Group, int Line);

/// <summary>
/// The Outline panel (the twin of the web's Structure tab with the list icon, <c>renderStructure</c> in <c>web/app/panels.js</c>): BRANCHES (the path from the root
/// line to the current one and its direct sub-branches, ★ for studio, ● for the current line, the note of each), TAGS (LOCKED), and BLOCKS with a search and the type
/// chip of each block. A click on a block chooses it on the board, a double click opens it (its line in the source; a group opens on the board).
/// </summary>
public sealed class OutlinePanel : DockPanel
{
    private readonly StackPanel branches = new();
    private readonly StackPanel tags = new();
    private readonly StackPanel blocks = new();
    private readonly TextBlock tagsHeading = NeonParts.Heading("Tags (locked)");
    private readonly TextBlock empty;
    private readonly FindField search;
    private SongDocument? song;
    private string query = string.Empty;
    private OutlineHistory history = OutlineHistory.Empty;
    private DateTime historyRead = DateTime.MinValue;
    private int readTicket;
    private Action? turnOn;

    /// <summary>Initializes a new instance of the <see cref="OutlinePanel"/> class.</summary>
    public OutlinePanel()
    {
        SetResourceReference(BackgroundProperty, "Panel");
        AutomationProperties.SetName(this, "Outline");
        StackPanel body = new() { Margin = new Thickness(0, 0, 0, 8) };
        body.Children.Add(NeonParts.Heading("Branches (path to here and direct sub-branches)"));
        body.Children.Add(branches);
        body.Children.Add(tagsHeading);
        body.Children.Add(tags);
        body.Children.Add(NeonParts.Heading("Blocks"));
        Grid box = NeonParts.SearchBox("Search blocks..", "Search Structure blocks", typed =>
        {
            query = typed;
            Filter();
        }, out search);
        box.Margin = new Thickness(8, 0, 8, 4);
        search.ToolTip = "Search block names and types";
        body.Children.Add(box);
        body.Children.Add(blocks);
        empty = NeonParts.Label("No matching blocks.", "Muted", 11.5);
        empty.Margin = new Thickness(10, 2, 8, 2);
        body.Children.Add(empty);
        Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) Refresh(readHistory: true);
        };
        Refresh(readHistory: false);
    }

    /// <summary>Gets the Branches rows that are shown.</summary>
    public IReadOnlyList<string> BranchLabels => [.. branches.Children.OfType<FrameworkElement>().Select(AutomationProperties.GetName)];

    /// <summary>Gets the names of the block rows that are shown (the search applied).</summary>
    public IReadOnlyList<string> ShownBlocks => [.. blocks.Children.OfType<FrameworkElement>().Where(r => r.Visibility == Visibility.Visible && r.Tag is OutlineBlock)
        .Select(r => ((OutlineBlock)r.Tag).Name)];

    /// <summary>The rows of the Blocks list for a song: every block in source order with its type, then the groups of the board.</summary>
    /// <param name="doc">The parsed song, or null.</param>
    /// <param name="groups">The groups of the board.</param>
    /// <returns>The rows.</returns>
    public static IReadOnlyList<OutlineBlock> BlockRows(AmpleDocument? doc, IEnumerable<BoardGroup>? groups)
    {
        List<OutlineBlock> rows = [.. (doc?.Blocks ?? []).Select(b => new OutlineBlock(b.Name, b.Name, b.Type, b.Class.Length > 0 ? b.Class : "stable", false, b.Line))];
        rows.AddRange((groups ?? []).Select(g => new OutlineBlock(g.Id, g.Title.Length > 0 ? g.Title : g.Id, "group", "stable", true, 0)));
        return rows;
    }

    /// <summary>Whether a row matches the search (its name, title and type hold the text, case does not matter; twin of <c>matchesRow</c> in <c>web/lib/display-text.mjs</c>).</summary>
    /// <param name="row">The row.</param>
    /// <param name="text">The search.</param>
    /// <returns>True when it is shown.</returns>
    public static bool Matches(OutlineBlock row, string? text) =>
        $"{row?.Name} {row?.Title} {row?.Type} {row?.Class}".Contains((text ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>Follows the song that is shown (null when none is): its blocks, its board selection and the history of its project.</summary>
    /// <param name="next">The song.</param>
    public void Show(SongDocument? next)
    {
        if (ReferenceEquals(song, next)) return;
        if (song is not null)
        {
            song.Checked -= SongChecked;
            song.SelectionChanged -= SelectionMoved;
        }

        song = next;
        if (song is not null)
        {
            song.Checked += SongChecked;
            song.SelectionChanged += SelectionMoved;
        }

        history = OutlineHistory.Empty;
        Refresh(readHistory: true);
    }

    /// <summary>Shows a history (a test gives one; the panel reads the project's own when a song is shown).</summary>
    /// <param name="shown">The history.</param>
    public void ShowHistory(OutlineHistory shown)
    {
        history = shown ?? OutlineHistory.Empty;
        PaintHistory();
    }

    private void SongChecked(IReadOnlyList<Diagnostic> _) => Refresh(readHistory: DateTime.UtcNow - historyRead > TimeSpan.FromSeconds(5));

    private void SelectionMoved(string? block)
    {
        foreach (Border row in blocks.Children.OfType<Border>()) Mark(row, row.Tag is OutlineBlock b && b.Name == block);
    }

    private void Refresh(bool readHistory)
    {
        PaintBlocks();
        PaintHistory();
        if (!readHistory || turnOn is not null || song is not { } doc || !IsVisible) return;
        historyRead = DateTime.UtcNow;
        int mine = ++readTicket;
        string root = doc.ProjectRoot;
        _ = Task.Run(() => OutlineModel.Read(root)).ContinueWith(
            read =>
            {
                if (turnOn is not null || mine != readTicket || !ReferenceEquals(song, doc) || read.Status != TaskStatus.RanToCompletion) return;   // another song or a newer read
                history = read.Result;
                PaintHistory();
            },
            TaskScheduler.FromCurrentSynchronizationContext());
    }

    /// <summary>Gets or sets what turns source control on while it is off for the project, or null: the panel then says so instead of a list of branches.</summary>
    public Action? SourceControlOff
    {
        get => turnOn;
        set
        {
            turnOn = value;
            if (value is not null) history = OutlineHistory.Empty;
            PaintHistory();
        }
    }

    private void PaintHistory()
    {
        branches.Children.Clear();
        tagsHeading.Visibility = tags.Visibility = turnOn is null ? Visibility.Visible : Visibility.Collapsed;
        if (turnOn is { } start)
        {
            branches.Children.Add(None("Source control is off."));
            Button on = NeonParts.Small("Turn on source control…", "Turn on source control", "Opens a few short steps; nothing changes before the last one");
            on.HorizontalAlignment = HorizontalAlignment.Left;
            on.Margin = new Thickness(10, 2, 8, 2);
            on.Click += (_, _) => start();
            branches.Children.Add(on);
            return;
        }

        foreach (BranchRow row in OutlineModel.Branches(history))
        {
            DockPanel line = new() { Margin = new Thickness(8 + (row.Depth * 14), 1, 8, 1), Background = Brushes.Transparent };
            TextBlock name = NeonParts.Label(row.Label, row.Archived ? "Muted" : "Text", 12, bold: row.Current);
            TextBlock note = NeonParts.Label("  " + row.Note + (row.Archived ? " (archived)" : string.Empty), "Muted", 11.5);
            line.Children.Add(name);
            line.Children.Add(note);
            line.ToolTip = "Click: show this branch in the Branches tab. Double-click: go to its tip. Right-click: more";
            line.Cursor = Cursors.Hand;
            AutomationProperties.SetName(line, row.Label);
            string branch = row.Name;
            bool droppedLine = row.Archived;
            line.MouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;
                if (e.ClickCount == 1) Host?.ShowBranch(branch);
                else if (e.ClickCount == 2 && !droppedLine) Host?.Act(a => a.GoToLineAsync(branch));
            };
            HistoryMenus.Attach(line, () => Host is { } host && new HistoryModel(history) is { } model && model.Line(branch) is { } at ? HistoryMenus.Branch(model, at, host) : null);
            branches.Children.Add(line);
        }

        if (branches.Children.Count == 0) branches.Children.Add(None(song is null ? "No song open" : "This project has no history yet."));
        tags.Children.Clear();
        foreach (OutlineTag tag in history.Tags)
        {
            TextBlock row = NeonParts.Label($"🏷 {tag.Name}  → {OutlineModel.ShortId(tag.NodeId)}", "Text", 12);
            row.Margin = new Thickness(8, 1, 8, 1);
            row.ToolTip = (tag.Reason.Length > 0 ? tag.Reason + ". " : string.Empty) + "Click: show it in History. Double-click: go there. Right-click: more";
            row.Cursor = Cursors.Hand;
            AutomationProperties.SetName(row, tag.Name);
            OutlineTag named = tag;
            row.MouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;
                if (e.ClickCount == 1) Host?.ShowRevision(named.NodeId);
                else if (e.ClickCount == 2) Host?.Act(a => a.GoToNodeAsync(named.NodeId));
            };
            HistoryMenus.Attach(row, () => Host is { } host ? HistoryMenus.Tag(new HistoryModel(history), named, host) : null);
            tags.Children.Add(row);
        }

        if (tags.Children.Count == 0) tags.Children.Add(None("none"));
    }

    /// <summary>Gets or sets what the rows of the branches and the tags start in the window.</summary>
    public HistoryHost? Host { get; set; }

    private static TextBlock None(string text)
    {
        TextBlock none = NeonParts.Label(text, "Muted", 11.5);
        none.Margin = new Thickness(10, 2, 8, 2);
        none.TextWrapping = TextWrapping.Wrap;
        return none;
    }

    private void PaintBlocks()
    {
        blocks.Children.Clear();
        string? chosen = song?.ChosenBlock;
        foreach (OutlineBlock b in BlockRows(song?.Parsed, song?.Groups)) blocks.Children.Add(BlockRow(b, b.Name == chosen));
        Filter();
    }

    private Border BlockRow(OutlineBlock b, bool selected)
    {
        DockPanel content = new();
        TextBlock icon = NeonParts.Label(b.Group ? "▣" : "▫", "Muted", 12);
        icon.Margin = new Thickness(0, 0, 6, 0);
        SetDock(icon, Dock.Left);
        content.Children.Add(icon);
        Border chip = NeonParts.Chip(b.Type, "Muted");
        if (ClassBrush(b.Class) is { } tint)
        {
            chip.BorderBrush = tint;
            ((TextBlock)chip.Child).Foreground = tint;
        }

        SetDock(chip, Dock.Right);
        content.Children.Add(chip);
        content.Children.Add(NeonParts.Label(b.Title, "Text", 12));
        Border row = new() { Child = content, Padding = new Thickness(8, 1, 8, 1), Tag = b, Background = Brushes.Transparent, Cursor = Cursors.Hand };
        row.ToolTip = b.Group ? "Click: choose it on the board. Double-click: open the group" : "Click: choose it on the board. Double-click: show this block in the source";
        AutomationProperties.SetName(row, b.Name);
        Mark(row, selected);
        row.MouseLeftButtonDown += (_, e) =>
        {
            if (song is not { } doc) return;
            if (e.ClickCount == 2)
            {
                if (b.Group) doc.OpenGroup(b.Name);
                else doc.GoToLine(b.Line + 1, 1);
            }
            else if (!b.Group)
            {
                doc.SelectBlock(b.Name);
            }

            e.Handled = true;
        };
        ListMenu.Attach(row, _ => MenuFor(b), "project-block");
        return row;
    }

    // the menu of a block, the same as under its song in the Project panel
    internal IReadOnlyList<ListMenuLine> MenuFor(OutlineBlock b)
    {
        if (song is not { } doc) return [];
        if (b.Group) return [new("Open", () => doc.OpenGroup(b.Name))];
        ListMenuLine Ask(string text, string action, bool enabled = true) => new(text, () => BlockActionRequested?.Invoke(doc.Path, b.Name, action), enabled);
        return
        [
            Ask("Open", "open"),
            new("Show in the text", () => doc.GoToLine(b.Line + 1, 1)),
            Ask("Show in the rack", "rack"),
            Ask("Board", "Board"),
            Ask("Playlist", "Playlist"),
            Ask("Mixer", "Mixer"),
            Ask("Play on its own", "play"),
            new(string.Empty, () => { }),
            new("Copy name", () => ListMenu.Copy(b.Name)),
            Ask("Duplicate", "duplicate", !doc.IsReadOnly),
            Ask("Delete", "delete", !doc.IsReadOnly),
        ];
    }

    /// <summary>Raised by the menu of a block: the song's full path, the block and what is asked (<c>open</c>, <c>rack</c>, <c>duplicate</c>, <c>delete</c>).</summary>
    public event Action<string, string, string>? BlockActionRequested;

    // stable is green, pinned the accent, live the warm colour (the web's .cls.stable/.pinned/.live)
    private Brush? ClassBrush(string cls) => cls switch
    {
        "stable" => TryFindResource("PulseGlowGreen") is Color green ? new SolidColorBrush(green) : null,
        "pinned" => TryFindResource("Accent") as Brush,
        "live" => TryFindResource("FuseGlowWarm") is Color warm ? new SolidColorBrush(warm) : null,
        _ => null,
    };

    private static void Mark(Border row, bool on)
    {
        if (on) row.SetResourceReference(Border.BackgroundProperty, "Selection");
        else row.Background = Brushes.Transparent;
    }

    private void Filter()
    {
        int shown = 0;
        foreach (Border row in blocks.Children.OfType<Border>())
        {
            bool match = row.Tag is OutlineBlock b && Matches(b, query);
            row.Visibility = match ? Visibility.Visible : Visibility.Collapsed;
            if (match) shown++;
        }

        empty.Visibility = shown > 0 ? Visibility.Collapsed : Visibility.Visible;
    }
}
