using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Ample.Serendipity;

/// <summary>
/// The project folder as a tree, drawn like the Visual Studio 2022 dark Solution Explorer: a toolbar (Refresh, Collapse All), a search box
/// ("Search Solution Explorer", filters the files by name and shows the folders they are in) and one row per folder or file. The root row is
/// the project folder; below it folders come first, then files, both alphabetical (case-insensitive). The private <c>.ample</c> folder,
/// <c>bin</c>, <c>obj</c>, <c>node_modules</c> and every name that starts with a dot are not shown, and links (junctions, symlinks) are never
/// walked, so the tree only holds paths inside the project. A double click or Enter on a file asks to open it (<see cref="OpenRequested"/>).
/// The open folders, the selection and the scroll position stay when <see cref="Show"/> is called again for the same folder. The folder is
/// watched and the tree follows changes on disk (300 ms after the last one).
/// </summary>
public sealed partial class SolutionExplorerPanel : DockPanel
{
    private static readonly Brush Back = Solid(0x25, 0x25, 0x26);
    private static readonly Brush HeaderBack = Solid(0x2D, 0x2D, 0x30);
    private static readonly Brush HoverBack = Solid(0x3E, 0x3E, 0x40);
    private static readonly Brush SelectionBack = Solid(0x09, 0x47, 0x71);
    private static readonly Brush LineBrush = Solid(0x3F, 0x3F, 0x46);
    private static readonly Brush TextBrush = Solid(0xF1, 0xF1, 0xF1);
    private static readonly Brush Muted = Solid(0x9D, 0x9D, 0x9D);
    private static readonly Brush Accent = Solid(0x00, 0x7A, 0xCC);
    private static readonly Brush FieldBack = Solid(0x33, 0x33, 0x37);
    private static readonly Brush MenuBack = Solid(0x1B, 0x1B, 0x1C);
    private static readonly Brush MenuEdge = Solid(0x33, 0x33, 0x37);

    private static readonly Brush SolutionBrush = Solid(0xC5, 0x86, 0xC0);
    private static readonly Brush FolderBrush = Solid(0xDC, 0xB6, 0x7A);

    private static readonly FontFamily UiFont = new("Segoe UI");
    private static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    private const double RowHeight = 22;
    private const double IndentWidth = 16;
    private const int MaxDepth = 64;
    private const int MaxEntries = 50_000;

    // Segoe MDL2 / Fluent glyphs.
    private const string SearchGlyph = "";
    private const string RefreshGlyph = "";
    private const string CollapseAllGlyph = "";
    private const string SolutionGlyph = "";
    private const string FolderGlyph = "";
    private const string FolderOpenGlyph = "";
    private const string DocumentGlyph = "";

    private static readonly StringComparer PathComparer = StringComparer.OrdinalIgnoreCase;
    private static readonly string[] SkippedFolders = ["bin", "obj", "node_modules"];

    private static ControlTemplate? menuTemplate;
    private static ControlTemplate? itemTemplate;
    private static ControlTemplate? submenuTemplate;

    /// <summary>The data format of a drag of rows of the tree: the full paths (a drop on a folder row moves them there after a question).</summary>
    public const string PathsFormat = "AmpleProjectPaths";

    private readonly TextBox search;
    private readonly TextBlock placeholder;
    private readonly ExplorerList list = new();
    private readonly HashSet<string> selection = new(PathComparer);   // the chosen rows (click, Ctrl+click, Shift+click, a rectangle)
    private string? anchorPath;   // where a Shift+click counts from
    private readonly Canvas overlay = new() { IsHitTestVisible = false };
    private readonly Border band = new() { BorderThickness = new Thickness(1), Visibility = Visibility.Collapsed };
    private Point? bandStart;
    private readonly Dictionary<string, (DateTime Written, string Text)> lengths = new(PathComparer);   // the Length column of sound files, read off the UI thread
    private readonly HashSet<string> measuring = new(PathComparer);
    private readonly Dictionary<string, TextBlock> lengthLabels = new(PathComparer);   // the Length label of each sound row shown now
    private readonly ScrollViewer scroller;
    private readonly Border host;
    private readonly DispatcherTimer debounce;
    private readonly HashSet<string> expanded = new(PathComparer);
    private readonly List<Row> rows = [];
    private string? root;
    private Node? tree;
    private string? selectedPath;
    private FileSystemWatcher? watcher;
    private int watchGeneration;

    public SolutionExplorerPanel()
    {
        Background = Back;
        LastChildFill = true;

        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        Border refresh = ToolButton(RefreshGlyph, "Refresh (F5)", Refresh);
        refresh.ToolTipOpening += (_, _) => refresh.ToolTip = $"Refresh ({RefreshKeys})";
        buttons.Children.Add(refresh);
        buttons.Children.Add(ToolButton(CollapseAllGlyph, "Collapse All", CollapseAll));
        var toolbar = new Border
        {
            Background = Back,
            Padding = new Thickness(4, 3, 4, 1),
            Child = buttons,
        };
        SetDock(toolbar, Dock.Top);
        Children.Add(toolbar);

        search = new TextBox
        {
            Background = FieldBack,
            Foreground = TextBrush,
            CaretBrush = TextBrush,
            SelectionBrush = Accent,
            BorderBrush = LineBrush,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(3, 1, 22, 1),
            FontFamily = UiFont,
            FontSize = 12,
            Height = 24,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        System.Windows.Automation.AutomationProperties.SetName(search, "Search Solution Explorer");   // the placeholder is not read by a screen reader
        placeholder = new TextBlock
        {
            Text = "Search Solution Explorer",
            Foreground = Muted,
            FontFamily = UiFont,
            FontSize = 12,
            Margin = new Thickness(7, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        };
        var icon = new TextBlock
        {
            Text = SearchGlyph,
            FontFamily = IconFont,
            FontSize = 12,
            Foreground = Muted,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 7, 0),
            IsHitTestVisible = false,
        };
        var box = new Grid();
        box.Children.Add(search);
        box.Children.Add(placeholder);
        box.Children.Add(icon);
        var top = new Border
        {
            Background = Back,
            BorderBrush = LineBrush,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(6, 2, 6, 5),
            Child = box,
        };
        SetDock(top, Dock.Top);
        Children.Add(top);

        scroller = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
            Content = list,
        };
        list.Owner = this;
        System.Windows.Automation.AutomationProperties.SetName(list, "Project files");
        band.Background = SolidArgb(0x60, 0x26, 0x4F, 0x78);
        band.BorderBrush = Accent;
        overlay.Children.Add(band);
        Grid surface = new();
        surface.Children.Add(scroller);
        surface.Children.Add(overlay);   // the selection rectangle lies over the rows and takes no input
        SetDock(Audition, Dock.Bottom);
        Children.Add(Audition);
        host = new Border { Background = Back, Focusable = true, FocusVisualStyle = null, Child = surface };
        Children.Add(host);
        WireRectangle();

        debounce = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(300) };
        debounce.Tick += (_, _) =>
        {
            debounce.Stop();
            Refresh();
        };

        search.TextChanged += (_, _) =>
        {
            placeholder.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            Rebuild();
        };
        search.PreviewKeyDown += OnSearchKey;
        host.PreviewKeyDown += OnListKey;
        host.MouseLeftButtonDown += (_, e) =>
        {
            // a press on the empty space below the rows starts a selection rectangle (rows handle their own presses)
            host.Focus();
            bandStart = e.GetPosition(overlay);
            if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) SetSelection([]);
            host.CaptureMouse();
        };
        host.MouseRightButtonUp += (_, e) =>
        {
            if (tree is null) return;
            host.Focus();
            OpenMenu(tree, null);
            e.Handled = true;
        };
        PreviewKeyDown += (_, e) =>
        {
            // F5 is the Playlist in the Nectar keys
            if (NectarKeys ? e.Key != Key.E || Keyboard.Modifiers != (ModifierKeys.Control | ModifierKeys.Shift) : e.Key != Key.F5) return;
            Refresh();
            e.Handled = true;
        };
        Loaded += (_, _) =>
        {
            if (root is null || watcher is not null) return;
            StartWatcher();
            Refresh();
        };
        Unloaded += (_, _) => StopWatcher();
        Rebuild();
    }

    private static bool NectarKeys => KeyMap.ActiveProfile == KeyMap.ProfileFlStudio;

    private static string RefreshKeys => NectarKeys ? "Ctrl+Shift+E" : "F5";

    /// <summary>Gets the strip that plays the sound file that was clicked (issue 63).</summary>
    internal SoundAudition Audition { get; } = new();

    /// <summary>A file should be opened (double click or Enter); gives its full path.</summary>
    public event Action<string>? OpenRequested;

    /// <summary>Raised with the full path of a file that got a single click (no keys held): the window shows it in a preview tab when the setting is on (H1).</summary>
    public event Action<string>? PreviewRequested;

    /// <summary>A new song should be made in a folder (context menu "Add > New song…"); gives the folder's full path.</summary>
    public event Action<string>? NewSongRequested;

    /// <summary>A file or folder of a kind should be made in a folder (context menu "Add"): the folder's full path and the kind (<c>folder</c>, <c>lyrics</c>, ...).</summary>
    public event Action<string, string>? NewItemRequested;

    /// <summary>A file or folder should be renamed (F2): its full path.</summary>
    public event Action<string>? RenameRequested;

    /// <summary>The chosen files and folders should be deleted (Del): their full paths.</summary>
    public event Action<IReadOnlyList<string>>? DeleteRequested;

    /// <summary>A file or folder should be copied next to itself: its full path.</summary>
    public event Action<string>? DuplicateRequested;

    /// <summary>Files and folders should move into a folder (a drop of rows on a folder row, or "Move to folder…"): their full paths and the folder (null: ask which).</summary>
    public event Action<IReadOnlyList<string>, string?>? MoveRequested;

    /// <summary>A file should be used in the active song (a block that reads it, or the chosen block points at it): its full path.</summary>
    public event Action<string>? UseInSongRequested;

    /// <summary>The songs and modules that name a file should be listed: its full path.</summary>
    public event Action<string>? WhereUsedRequested;

    /// <summary>A sound file should play in its preview (the play button of its row): its full path.</summary>
    public event Action<string>? PlayRequested;

    /// <summary>Files from outside should be copied into a folder (G7, "Upload files…"): the folder's full path.</summary>
    public event Action<string>? UploadRequested;

    /// <summary>The details of a MIDI file should be shown (G9): its full path.</summary>
    public event Action<string>? MidiDetailsRequested;

    /// <summary>
    /// Gets or sets what "Point a block at it" offers for a file (G4): the blocks of the active song with a parameter that takes it, each as a label and what it does.
    /// Null or empty: the menu has no such entry.
    /// </summary>
    public Func<string, IReadOnlyList<(string Label, Action Run)>>? PointTargets { get; set; }
    /// <summary>A recording from the microphone should go into a folder (K4, "Record audio here…"): the folder's full path.</summary>
    public event Action<string>? RecordRequested;

    /// <summary>Gets the full paths of the chosen rows, in the order of the tree.</summary>
    public IReadOnlyList<string> SelectedPaths =>
        [.. rows.Where(r => selection.Contains(r.Node.FullPath) && !r.Node.IsRoot && !r.Node.IsOutline).Select(r => r.Node.FullPath)];

    /// <summary>Gets the project folder shown, or null.</summary>
    public string? Root => root;

    /// <summary>Chooses rows by their full paths (the others are not chosen any more); paths that are not shown are left out.</summary>
    /// <param name="paths">The full paths.</param>
    public void ChooseOnly(IEnumerable<string> paths)
    {
        SetSelection([.. (paths ?? []).Select(Normalize).OfType<string>()]);
        selectedPath = selection.FirstOrDefault();
        anchorPath = selectedPath;
        foreach (Row r in rows) Paint(r);
    }

    /// <summary>Asks for the chosen rows' action by its name (the Project menu of the window and the UI tests use it; the context menu runs the same).</summary>
    /// <param name="action">rename, delete, duplicate, move, use, where-used, copy-name, copy-relative, copy-full, new-folder, play, upload, midi-details, up.</param>
    /// <returns>False when nothing is chosen that the action takes.</returns>
    public bool Run(string action)
    {
        IReadOnlyList<string> chosen = SelectedPaths;
        Node? first = chosen.Count > 0 ? Find(chosen[0]) : selectedPath is { } focus ? Find(focus) : null;
        switch (action)
        {
            case "delete" when chosen.Count > 0: DeleteRequested?.Invoke(chosen); return true;
            case "move" when chosen.Count > 0: MoveRequested?.Invoke(chosen, null); return true;
            case "new-folder":
                Node? place = first is null ? tree : first.IsFolder ? first : first.Parent;
                if (place is null) return false;
                NewItemRequested?.Invoke(place.FullPath, "folder");
                return true;
            case "upload":
                Node? into = first is null ? tree : first.IsFolder ? first : first.Parent;
                if (into is null) return false;
                UploadRequested?.Invoke(into.FullPath);
                return true;
            case "up":
                // Up one folder (G7, Alt+Up): the folder that holds the chosen row is chosen, and closed when it was the chosen folder itself
                if (first?.Parent is not { } holder) return false;
                SelectAt(rows.FindIndex(r => r.Node == holder));
                return true;
        }

        if (first is null || first.IsRoot) return false;
        switch (action)
        {
            case "rename": RenameRequested?.Invoke(first.FullPath); return true;
            case "duplicate": DuplicateRequested?.Invoke(first.FullPath); return true;
            case "use" when !first.IsFolder || FileKinds.KindOf(first.FullPath, true) is not null: UseInSongRequested?.Invoke(first.FullPath); return true;
            case "where-used": WhereUsedRequested?.Invoke(first.FullPath); return true;
            case "copy-name": CopyText(first.Name); return true;
            case "copy-relative": CopyText(RelativeText(first.FullPath)); return true;
            case "copy-full": CopyText(first.FullPath); return true;
            case "play" when Playback.SoundFiles.IsSound(first.FullPath): PlayRequested?.Invoke(first.FullPath); return true;
            case "midi-details" when IsMidi(first.FullPath): MidiDetailsRequested?.Invoke(first.FullPath); return true;
            default: return false;
        }
    }

    // the path in the project as a song writes it (forward slashes)
    private string RelativeText(string fullPath) =>
        root is null ? fullPath : Path.GetRelativePath(root, fullPath).Replace(Path.DirectorySeparatorChar, '/');

    /// <summary>
    /// Shows the folder as a tree and watches it. For the same folder as before the open folders, the selection, the search text and the
    /// scroll position stay; for another folder they start fresh (only the root is open).
    /// </summary>
    public void Show(string projectRoot)
    {
        string? next = Normalize(projectRoot);
        if (next is null || !PathComparer.Equals(next, root))
        {
            Audition.Clear();   // a sound of the project that closes
            StopWatcher();
            expanded.Clear();
            selectedPath = null;
            selection.Clear();
            anchorPath = null;
            tree = null;
            root = next;
            scroller.ScrollToVerticalOffset(0);
            if (root is not null)
            {
                expanded.Add(root);
                if (IsLoaded) StartWatcher();
            }
        }
        else if (watcher is null && IsLoaded)
        {
            StartWatcher();
        }

        Refresh();
    }

    /// <summary>Opens the folders above a file of the project and selects it; raises no event. A path outside the project is ignored.</summary>
    public void Reveal(string fullPath)
    {
        if (root is null || Normalize(fullPath) is not { } path || !IsUnder(path, root)) return;
        if (Find(path) is null) Refresh();
        if (Find(path) is not { } node) return;
        for (Node? parent = node.Parent; parent is not null; parent = parent.Parent) expanded.Add(parent.FullPath);
        selectedPath = node.FullPath;
        anchorPath = node.FullPath;
        SetSelection([node.FullPath]);
        if (Searching && !Contains(node.Name, search.Text.Trim()) && !node.IsFolder) search.Clear();
        Rebuild();
        Dispatcher.InvokeAsync(
            () =>
            {
                if (rows.FirstOrDefault(r => PathComparer.Equals(r.Node.FullPath, selectedPath)) is { } row) row.Element.BringIntoView();
            },
            DispatcherPriority.Loaded);
    }

    private bool Searching => search.Text.Trim().Length > 0;

    private bool IsOpen(Node node) =>
        node.IsFolder ? Searching || expanded.Contains(node.FullPath) : node.Expandable && expanded.Contains(node.FullPath);

    // ---- reading the folder ----

    private void Refresh()
    {
        tree = root is null ? null : Scan(root);
        Rebuild();
    }

    private static Node? Scan(string folder)
    {
        try
        {
            if (!Directory.Exists(folder)) return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        string name = Path.GetFileName(folder);
        var top = new Node(folder, name.Length > 0 ? name : folder, isFolder: true, isRoot: true, parent: null);
        int budget = MaxEntries;
        Fill(top, 0, ref budget);
        return top;
    }

    private static void Fill(Node folder, int depth, ref int budget)
    {
        if (depth >= MaxDepth || budget <= 0) return;
        var folders = new List<Node>();
        var files = new List<Node>();
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = false,
            IgnoreInaccessible = true,
            ReturnSpecialDirectories = false,
            AttributesToSkip = FileAttributes.ReparsePoint,
        };
        try
        {
            foreach (FileSystemInfo entry in new DirectoryInfo(folder.FullPath).EnumerateFileSystemInfos("*", options))
            {
                if (budget <= 0) break;
                // Never walk or list a link: a junction or symlink can lead out of the project.
                if ((entry.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                bool isFolder = (entry.Attributes & FileAttributes.Directory) != 0;
                if (IsSkipped(entry.Name, isFolder)) continue;
                budget--;
                (isFolder ? folders : files).Add(new Node(entry.FullName, entry.Name, isFolder, isRoot: false, parent: folder));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // An unreadable folder shows what could be read (often nothing).
        }

        folders.Sort((a, b) => PathComparer.Compare(a.Name, b.Name));
        files.Sort((a, b) => PathComparer.Compare(a.Name, b.Name));
        folder.Children.AddRange(folders);
        folder.Children.AddRange(files);
        foreach (Node child in folders) Fill(child, depth + 1, ref budget);
    }

    private static bool IsSkipped(string name, bool isFolder) =>
        name.Length == 0
        || name[0] == '.'
        || (isFolder && SkippedFolders.Any(s => string.Equals(s, name, StringComparison.OrdinalIgnoreCase)));

    private static string? Normalize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try
        {
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or System.Security.SecurityException)
        {
            return null;
        }
    }

    /// <summary>True when <paramref name="path"/> (already full and normalized) is the folder itself or lies inside it.</summary>
    private static bool IsUnder(string path, string folder)
    {
        if (PathComparer.Equals(path, folder)) return true;
        string prefix = folder.EndsWith(Path.DirectorySeparatorChar) ? folder : folder + Path.DirectorySeparatorChar;
        return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private Node? Find(string path)
    {
        if (tree is null) return null;
        var stack = new Stack<Node>();
        stack.Push(tree);
        while (stack.Count > 0)
        {
            Node n = stack.Pop();
            if (PathComparer.Equals(n.FullPath, path)) return n;
            if (n.IsFolder && IsUnder(path, n.FullPath)) foreach (Node c in n.Children) stack.Push(c);
        }

        return null;
    }

    // ---- watching ----

    private void StartWatcher()
    {
        StopWatcher();
        if (root is null) return;
        int generation = ++watchGeneration;
        try
        {
            var w = new FileSystemWatcher(root)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName,
                InternalBufferSize = 64 * 1024,
            };
            w.Created += (_, e) => Changed(generation, e.FullPath);
            w.Deleted += (_, e) => Changed(generation, e.FullPath);
            w.Renamed += (_, e) =>
            {
                Changed(generation, e.OldFullPath);
                Changed(generation, e.FullPath);
            };
            w.Error += (_, _) => Changed(generation, null);
            w.EnableRaisingEvents = true;
            watcher = w;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            watcher = null;
        }
    }

    private void StopWatcher()
    {
        watchGeneration++;
        debounce.Stop();
        if (watcher is null) return;
        watcher.EnableRaisingEvents = false;
        watcher.Dispose();
        watcher = null;
    }

    /// <summary>Runs on a thread of the watcher: restarts the debounce on the Dispatcher, unless the change is in a part the tree does not show.</summary>
    private void Changed(int generation, string? path)
    {
        string? folder = root;
        if (folder is null || generation != watchGeneration) return;
        if (path is not null && IsHiddenPart(path, folder)) return;
        Dispatcher.InvokeAsync(
            () =>
            {
                if (generation != watchGeneration) return;
                debounce.Stop();
                debounce.Start();
            },
            DispatcherPriority.Background);
    }

    /// <summary>Whether a path lies in a part of the project that the tree does not show.</summary>
    /// <param name="path">The full path.</param>
    /// <param name="folder">The project folder.</param>
    /// <returns>True when it is hidden.</returns>
    internal static bool IsHiddenPart(string path, string folder)
    {
        if (!IsUnder(path, folder)) return true;
        string relative = path.Length > folder.Length ? path[folder.Length..] : "";
        string[] parts = relative.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);

        // The last part may be a deleted folder (its kind is unknown then), so every part is tested as a folder.
        return parts.Any(part => IsSkipped(part, isFolder: true));
    }

    // ---- drawing ----

    private void Rebuild()
    {
        string query = search.Text.Trim();
        double offset = scroller.VerticalOffset;
        list.Children.Clear();
        rows.Clear();
        lengthLabels.Clear();
        markLabels.Clear();

        if (tree is null)
        {
            Message(root is null ? "No project is open." : "The project folder could not be read.");
            return;
        }

        HashSet<Node>? keep = null;
        if (query.Length > 0)
        {
            keep = [];
            Mark(tree, query, keep);
        }

        Walk(tree, keep);
        if (keep is not null && keep.Count <= 1) Message("No matches found.");

        if (keep is null && selectedPath is not null && !rows.Any(r => PathComparer.Equals(r.Node.FullPath, selectedPath)))
        {
            // The selected item was hidden by a collapse or is gone: select the nearest row above it in the tree.
            for (string? p = Path.GetDirectoryName(selectedPath); p is not null; p = Path.GetDirectoryName(p))
            {
                if (rows.Any(r => PathComparer.Equals(r.Node.FullPath, p)))
                {
                    selectedPath = rows.First(r => PathComparer.Equals(r.Node.FullPath, p)).Node.FullPath;
                    if (selection.Count <= 1) SetSelection([selectedPath]);
                    break;
                }
            }
        }

        foreach (Row r in rows) Paint(r);
        scroller.ScrollToVerticalOffset(offset);
    }

    private static bool Mark(Node node, string query, HashSet<Node> keep)
    {
        bool any = !node.IsFolder && Contains(node.Name, query);
        if (node.IsFolder) foreach (Node child in node.Children) any |= Mark(child, query, keep);
        if (any || node.IsRoot) keep.Add(node);
        return any;
    }

    private void Walk(Node node, HashSet<Node>? keep)
    {
        if (keep is not null && !keep.Contains(node)) return;
        bool open = IsOpen(node);
        AddRow(new Row(node, RowElement(node, open)));
        if (!open) return;
        if (node.Expandable && !node.IsFolder && !node.IsOutline) PrepareOutline(node);
        foreach (Node child in node.Children) Walk(child, keep);
    }

    private void Message(string text) => list.Children.Add(new TextBlock
    {
        Text = text,
        Foreground = Muted,
        FontFamily = UiFont,
        FontSize = 12,
        Margin = new Thickness(8, 6, 8, 6),
        TextWrapping = TextWrapping.Wrap,
    });

    private static bool Contains(string? text, string query) =>
        text is not null && text.Contains(query, StringComparison.OrdinalIgnoreCase);

    private void AddRow(Row row)
    {
        row.Element.MouseEnter += (_, _) => { row.Hovered = true; Paint(row); };
        row.Element.MouseLeave += (_, _) => { row.Hovered = false; Paint(row); };
        row.Arrow.MouseLeftButtonDown += (_, e) =>
        {
            host.Focus();
            Select(row);
            Toggle(row.Node);
            e.Handled = true;
        };
        Point? pressed = null;
        row.Element.MouseMove += (_, e) =>
        {
            // a file or folder of the project dragged further than the system drag distance: a drop on the board makes a block for it, a drop on a folder
            // row moves the chosen rows there (after a question), a drop on a text or a field writes its path
            if (e.LeftButton != MouseButtonState.Pressed || pressed is not { } from || row.Node.IsRoot) return;
            Point now = e.GetPosition(row.Element);
            if (Math.Abs(now.X - from.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(now.Y - from.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            pressed = null;
            string[] dragged = selection.Contains(row.Node.FullPath) ? [.. SelectedPaths] : [row.Node.FullPath];
            DataObject data = new(DataFormats.FileDrop, dragged);
            data.SetData(PathsFormat, dragged);
            DragDrop.DoDragDrop(row.Element, data, DragDropEffects.Copy | DragDropEffects.Move);
        };
        row.Element.MouseLeftButtonUp += (_, e) =>
        {
            bool clicked = pressed is not null;   // a drag clears it: a dragged file is not previewed
            pressed = null;
            if (clicked && e.ClickCount == 1 && Keyboard.Modifiers == ModifierKeys.None && selection.Count <= 1) Preview(row.Node);
        };
        row.Element.MouseLeftButtonDown += (_, e) =>
        {
            pressed = e.GetPosition(row.Element);
            host.Focus();
            ModifierKeys keys = Keyboard.Modifiers;
            if ((keys & ModifierKeys.Shift) != 0) Extend(row);
            else if ((keys & ModifierKeys.Control) != 0) ToggleChosen(row);
            else if (!selection.Contains(row.Node.FullPath) || selection.Count <= 1) Select(row);
            else selectedPath = row.Node.FullPath;   // a press on a chosen row keeps the others chosen, so the group can be dragged
            if (e.ClickCount == 2) Activate(row.Node);
            e.Handled = true;
        };
        row.Element.MouseRightButtonUp += (_, e) =>
        {
            host.Focus();
            if (!selection.Contains(row.Node.FullPath)) Select(row);
            OpenMenu(row.Node, null);
            e.Handled = true;
        };
        if (row.Node.IsFolder)
        {
            row.Element.AllowDrop = true;
            row.Element.DragOver += (_, e) =>
            {
                e.Effects = e.Data.GetData(PathsFormat) is string[] { Length: > 0 } inner && inner.All(p => ProjectPathRulesAllow(p, row.Node.FullPath))
                    ? DragDropEffects.Move
                    : DragDropEffects.None;
                e.Handled = true;
            };
            row.Element.Drop += (_, e) =>
            {
                if (e.Data.GetData(PathsFormat) is not string[] { Length: > 0 } inner) return;
                e.Handled = true;
                MoveRequested?.Invoke(inner, row.Node.FullPath);   // the window asks first
            };
        }
        rows.Add(row);
        list.Children.Add(row.Element);
    }

    private Border RowElement(Node node, bool open)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(IndentWidth) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bool hasArrow = node.IsFolder ? node.Children.Count > 0 : node.Expandable;
        var arrow = new TextBlock
        {
            Text = hasArrow ? (open ? "▾" : "▸") : "",
            Foreground = TextBrush,
            Background = Brushes.Transparent,
            FontFamily = UiFont,
            FontSize = 12,
            TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Stretch,
            Padding = new Thickness(0, 2, 0, 0),
            IsHitTestVisible = hasArrow,
        };
        (string glyph, Brush brush) = Look(node, open);
        var icon = new TextBlock
        {
            Text = glyph,
            Foreground = brush,
            FontFamily = IconFont,
            FontSize = 13,
            Width = 16,
            Margin = new Thickness(1, 0, 5, 0),
            TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var name = new TextBlock
        {
            Text = node.Name,
            Foreground = TextBrush,
            FontFamily = UiFont,
            FontSize = 12,
            FontWeight = node.IsRoot ? FontWeights.SemiBold : FontWeights.Normal,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        Grid.SetColumn(arrow, 0);
        Grid.SetColumn(icon, 1);
        Grid.SetColumn(name, 2);
        grid.Children.Add(arrow);
        grid.Children.Add(icon);
        grid.Children.Add(name);
        if (!node.IsFolder && Playback.SoundFiles.IsSound(node.FullPath))
        {
            // a sound file: its length (read off the UI thread) and a play button that opens its preview (waveform, play, a click plays from there)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock length = new()
            {
                Text = LengthText(node.FullPath),
                Foreground = Muted,
                FontFamily = UiFont,
                FontSize = 11,
                Margin = new Thickness(6, 0, 4, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            lengthLabels[node.FullPath] = length;
            Border play = ToolButton("", "Play " + node.Name, () => PlayRequested?.Invoke(node.FullPath));   // Segoe MDL2 Play
            play.Width = 20;
            play.Height = 18;
            Grid.SetColumn(length, 3);
            Grid.SetColumn(play, 4);
            grid.Children.Add(length);
            grid.Children.Add(play);
        }

        AddMark(node, grid);
        var row = new ExplorerRow(this, node.FullPath, node.Name, node.IsRoot ? "project" : RelativeText(node.FullPath), node.IsFolder)
        {
            Height = RowHeight,
            Padding = new Thickness(2 + (node.Depth * IndentWidth), 0, 6, 0),
            Background = Back,
            Child = grid,
            ToolTip = Tip(node.FullPath),
        };
        row.Quiet.UnionWith([arrow, icon, name]);
        return row;
    }

    private bool ProjectPathRulesAllow(string path, string folder) =>
        root is not null && ProjectPathRules.MoveProblem(RelativeText(path), PathComparer.Equals(folder, root) ? string.Empty : RelativeText(folder)) is null;

    // the Length column: known (and the file unchanged), or "…" while it is read in the background
    private string LengthText(string fullPath)
    {
        DateTime written;
        try
        {
            written = File.GetLastWriteTimeUtc(fullPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return string.Empty;
        }

        if (lengths.TryGetValue(fullPath, out (DateTime Written, string Text) known) && known.Written == written) return known.Text;
        if (measuring.Add(fullPath))
        {
            _ = Task.Run(() => MeasuredLength(fullPath)).ContinueWith(
                done =>
                {
                    measuring.Remove(fullPath);
                    lengths[fullPath] = (written, done.Result);
                    if (lengthLabels.TryGetValue(fullPath, out TextBlock? label)) label.Text = done.Result;   // only that row changes
                },
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnRanToCompletion,
                TaskScheduler.FromCurrentSynchronizationContext());
        }

        return "…";
    }

    // the length of a sound file as m:ss, or empty when this machine cannot read it
    private static string MeasuredLength(string fullPath)
    {
        try
        {
            using NAudio.Wave.WaveStream sound = Playback.SoundFiles.Open(fullPath);
            return FilePreviewWindow.Clock(sound.TotalTime.TotalSeconds);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException
            or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            return string.Empty;
        }
    }

    private static (string Glyph, Brush Brush) Look(Node node, bool open)
    {
        if (node.IsRoot) return (SolutionGlyph, SolutionBrush);
        if (node.IsFolder) return (open ? FolderOpenGlyph : FolderGlyph, FolderBrush);
        if (node.IsOutline) return (node.Block.Length > 0 ? DocumentGlyph : FolderGlyph, node.Block.Length > 0 ? Muted : FolderBrush);
        // the kind, the glyph and the colour of a file are one rule (FileIcons), shared with the document tabs
        FileKind kind = FileIcons.KindOf(node.Name);
        System.Windows.Media.Color color = FileIcons.ColorOf(kind);
        return (FileIcons.GlyphOf(kind), Solid(color.R, color.G, color.B));
    }

    private static ToolTip Tip(string text) => new()
    {
        Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 480, Foreground = TextBrush, FontFamily = UiFont, FontSize = 12 },
        Background = HeaderBack,
        Foreground = TextBrush,
        BorderBrush = LineBrush,
        BorderThickness = new Thickness(1),
        Padding = new Thickness(8, 5, 8, 5),
    };

    private static Border ToolButton(string glyph, string tip, Action run)
    {
        var button = new Border
        {
            Width = 24,
            Height = 22,
            Margin = new Thickness(0, 0, 2, 0),
            Background = Back,
            BorderBrush = Back,
            BorderThickness = new Thickness(1),
            ToolTip = Tip(tip),
            Child = new TextBlock
            {
                Text = glyph,
                FontFamily = IconFont,
                FontSize = 13,
                Foreground = TextBrush,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        button.MouseEnter += (_, _) => { button.Background = HoverBack; button.BorderBrush = LineBrush; };
        button.MouseLeave += (_, _) => { button.Background = Back; button.BorderBrush = Back; };
        button.MouseLeftButtonDown += (_, e) => { button.Background = SelectionBack; e.Handled = true; };
        button.MouseLeftButtonUp += (_, e) =>
        {
            button.Background = button.IsMouseOver ? HoverBack : Back;
            run();
            e.Handled = true;
        };
        return button;
    }

    private void Paint(Row row)
    {
        bool chosen = selection.Contains(row.Node.FullPath);
        row.Element.Background = chosen ? SelectionBack : row.Hovered ? HoverBack : Back;
    }

    // ---- selection and actions ----

    /// <summary>Gets whether a row is chosen (UI Automation reads it).</summary>
    internal bool IsChosen(string fullPath) => selection.Contains(fullPath);

    /// <summary>Chooses a row the way a click does (only it), or adds it to the chosen ones (UI Automation's SelectionItem pattern).</summary>
    internal void ChooseFromAutomation(string fullPath, bool add)
    {
        if (rows.FirstOrDefault(r => PathComparer.Equals(r.Node.FullPath, fullPath)) is not { } row) return;
        if (add)
        {
            selection.Add(row.Node.FullPath);
            selectedPath = row.Node.FullPath;
            foreach (Row r in rows) Paint(r);
        }
        else
        {
            Select(row);
        }
    }

    /// <summary>Takes a row out of the chosen ones (UI Automation).</summary>
    internal void UnchooseFromAutomation(string fullPath)
    {
        selection.Remove(fullPath);
        foreach (Row r in rows) Paint(r);
    }

    /// <summary>Opens a file or opens and closes a folder, as a double click does (UI Automation's Invoke pattern).</summary>
    internal void ActivateFromAutomation(string fullPath)
    {
        if (Find(fullPath) is { } node) Activate(node);
    }

    private void SetSelection(IEnumerable<string> paths)
    {
        selection.Clear();
        foreach (string p in paths) selection.Add(p);
        foreach (Row r in rows) Paint(r);
    }

    private void Select(Row row)
    {
        selectedPath = row.Node.FullPath;
        anchorPath = row.Node.FullPath;
        SetSelection([row.Node.FullPath]);
        row.Element.BringIntoView();
    }

    // Ctrl+click: this row in or out of the chosen ones
    private void ToggleChosen(Row row)
    {
        if (!selection.Remove(row.Node.FullPath)) selection.Add(row.Node.FullPath);
        selectedPath = row.Node.FullPath;
        anchorPath = row.Node.FullPath;
        foreach (Row r in rows) Paint(r);
    }

    // Shift+click or Shift+arrow: every row from the anchor to this one
    private void Extend(Row row)
    {
        int to = rows.IndexOf(row);
        int from = anchorPath is null ? -1 : rows.FindIndex(r => PathComparer.Equals(r.Node.FullPath, anchorPath));
        if (from < 0 || to < 0)
        {
            Select(row);
            return;
        }

        selectedPath = row.Node.FullPath;
        SetSelection(rows.Skip(Math.Min(from, to)).Take(Math.Abs(to - from) + 1).Select(r => r.Node.FullPath));
        row.Element.BringIntoView();
    }

    // a press on the empty space and a drag: the rows the rectangle touches are chosen (with Ctrl added to what was chosen)
    private void WireRectangle()
    {
        HashSet<string> before = new(PathComparer);
        host.PreviewMouseLeftButtonDown += (_, _) =>
        {
            before.Clear();
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) before.UnionWith(selection);
        };
        host.MouseMove += (_, e) =>
        {
            if (bandStart is not { } start || e.LeftButton != MouseButtonState.Pressed) return;
            Point now = e.GetPosition(overlay);
            Rect box = new(start, now);
            Canvas.SetLeft(band, box.X);
            Canvas.SetTop(band, box.Y);
            band.Width = box.Width;
            band.Height = box.Height;
            band.Visibility = Visibility.Visible;
            HashSet<string> chosen = new(before, PathComparer);
            foreach (Row r in rows)
            {
                if (r.Node.IsRoot || !r.Element.IsVisible) continue;
                Rect bounds = r.Element.TransformToVisual(overlay).TransformBounds(new Rect(r.Element.RenderSize));
                if (bounds.IntersectsWith(box)) chosen.Add(r.Node.FullPath);
            }

            SetSelection(chosen);
        };
        host.MouseLeftButtonUp += (_, _) => EndRectangle();
        host.LostMouseCapture += (_, _) => EndRectangle();
    }

    private void EndRectangle()
    {
        if (bandStart is null) return;
        bandStart = null;
        band.Visibility = Visibility.Collapsed;
        if (host.IsMouseCaptured) host.ReleaseMouseCapture();
        selectedPath = SelectedPaths.FirstOrDefault() ?? selectedPath;
        anchorPath = selectedPath;
    }

    private void SelectAt(int index)
    {
        if (rows.Count == 0) return;
        Select(rows[Math.Clamp(index, 0, rows.Count - 1)]);
    }

    private int SelectedIndex() =>
        selectedPath is null ? -1 : rows.FindIndex(r => PathComparer.Equals(r.Node.FullPath, selectedPath));

    private void Toggle(Node node)
    {
        if (Searching || !(node.IsFolder ? node.Children.Count > 0 : node.Expandable)) return;
        if (!expanded.Remove(node.FullPath)) expanded.Add(node.FullPath);
        Rebuild();
    }

    private void Activate(Node node)
    {
        if (node.IsOutline && node.Block.Length > 0) GoToBlock(node);
        else if (node.IsFolder || node.Expandable) Toggle(node);
        else Open(node);
    }

    private void Preview(Node node)
    {
        if (node.IsOutline) { if (node.Block.Length > 0) GoToBlock(node); return; }
        if (root is null || node.IsFolder || node.IsRoot || !IsUnder(node.FullPath, root)) return;
        PreviewRequested?.Invoke(node.FullPath);
    }

    // the arrow keys walk through the sounds: each plays as after a click (issue 63); another file only gets chosen
    private void HearSelected()
    {
        if (StudioBehaviour.Of("sound.play") != "window" && SelectedIndex() is >= 0 and int at && rows[at].Node is { IsOutline: false, IsFolder: false } node
            && Playback.SoundFiles.IsSound(node.FullPath)) Preview(node);
    }

    private void Open(Node node)
    {
        if (root is null || node.IsFolder || !IsUnder(node.FullPath, root)) return;
        OpenRequested?.Invoke(node.FullPath);
    }

    private void CollapseAll()
    {
        expanded.Clear();
        if (root is not null) expanded.Add(root);
        Rebuild();
    }

    private static bool IsMidi(string path) =>
        Path.GetExtension(path).Equals(".mid", StringComparison.OrdinalIgnoreCase) || Path.GetExtension(path).Equals(".midi", StringComparison.OrdinalIgnoreCase);

    private void OnListKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.System && e.SystemKey == Key.Up && (Keyboard.Modifiers & ModifierKeys.Alt) != 0)
        {
            if (Run("up")) e.Handled = true;
            return;
        }

        int at = SelectedIndex();
        Row? current = at >= 0 ? rows[at] : null;
        int page = Math.Max(1, (int)(scroller.ViewportHeight / RowHeight) - 1);
        bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        switch (e.Key)
        {
            case Key.Down when shift && at >= 0 && at + 1 < rows.Count:
                Extend(rows[at + 1]);
                break;
            case Key.Up when shift && at > 0:
                Extend(rows[at - 1]);
                break;
            case Key.Down:
                SelectAt(at < 0 ? 0 : at + 1);
                HearSelected();
                break;
            case Key.Up:
                SelectAt(at < 0 ? 0 : at - 1);
                HearSelected();
                break;
            case Key.A when (Keyboard.Modifiers & ModifierKeys.Control) != 0:
                SetSelection(rows.Where(r => !r.Node.IsRoot).Select(r => r.Node.FullPath));
                break;
            case Key.F2:
                if (!Run("rename")) return;
                break;
            case Key.Delete:
                if (!Run("delete")) return;
                break;
            case Key.PageDown:
                SelectAt(at < 0 ? 0 : at + page);
                break;
            case Key.PageUp:
                SelectAt(at < 0 ? 0 : at - page);
                break;
            case Key.Home:
                SelectAt(0);
                break;
            case Key.End:
                SelectAt(rows.Count - 1);
                break;
            case Key.Enter:
                if (current is null) return;
                Activate(current.Node);
                break;
            case Key.Left:
                if (current is null) return;
                if (IsOpen(current.Node) && (current.Node.Children.Count > 0 || current.Node.Expandable) && !Searching) Toggle(current.Node);
                else if (current.Node.Parent is { } parent) SelectAt(rows.FindIndex(r => r.Node == parent));
                break;
            case Key.Right:
                if (current is null || !(current.Node.IsFolder ? current.Node.Children.Count > 0 : current.Node.Expandable)) return;
                if (!IsOpen(current.Node)) Toggle(current.Node);
                else SelectAt(at + 1);
                break;
            case Key.Apps:
                if (current is null) return;
                OpenMenu(current.Node, current.Element);
                break;
            case Key.F10 when (Keyboard.Modifiers & ModifierKeys.Shift) != 0:
            case Key.System when e.SystemKey == Key.F10 && (Keyboard.Modifiers & ModifierKeys.Shift) != 0:
                if (current is null) return;
                OpenMenu(current.Node, current.Element);
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private void OnSearchKey(object sender, KeyEventArgs e)
    {
        Row? first = rows.FirstOrDefault(r => !r.Node.IsFolder);
        switch (e.Key)
        {
            case Key.Down:
                host.Focus();
                if (Searching && first is not null) Select(first);
                else SelectAt(Math.Max(0, SelectedIndex()));
                break;
            case Key.Enter:
                if (!Searching || first is null) return;
                Select(first);
                Open(first.Node);
                break;
            case Key.Escape:
                if (search.Text.Length == 0) return;
                search.Clear();
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    // ---- context menu ----

    private void OpenMenu(Node node, UIElement? at)
    {
        if (node.IsOutline) return;   // a block of a song is not a file: no file menu
        menuTemplate ??= MakeMenuTemplate();
        itemTemplate ??= MakeItemTemplate();
        submenuTemplate ??= MakeSubmenuTemplate();
        var menu = new ContextMenu
        {
            Template = menuTemplate,
            PlacementTarget = at ?? this,
            Placement = at is null ? PlacementMode.MousePoint : PlacementMode.Bottom,
            Foreground = TextBrush,
            FontFamily = UiFont,
            FontSize = 12,
            HasDropShadow = true,
        };
        int chosen = SelectedPaths.Count;
        if (chosen > 1 && selection.Contains(node.FullPath))
        {
            // several rows chosen: what can be done to all of them
            menu.Items.Add(Item($"Move {chosen} items to folder…", "", () => Run("move")));
            menu.Items.Add(Item($"Delete {chosen} items", "Del", () => Run("delete")));
            menu.IsOpen = true;
            return;
        }

        if (node.IsFolder)
        {
            MenuItem add = new() { Header = "Add", Template = submenuTemplate, Foreground = TextBrush };
            add.Items.Add(Item("New song…", "", () => NewSongRequested?.Invoke(node.FullPath)));
            add.Items.Add(Item("New folder…", "", () => NewItemRequested?.Invoke(node.FullPath, "folder")));
            foreach (Ample.Storage.Projects.NewFileKind kind in Ample.Storage.Projects.NewFileKinds.All.Where(k => k.Id is not ("song" or "folder")))
            {
                string id = kind.Id;
                add.Items.Add(Item(kind.Label + "…", "", () => NewItemRequested?.Invoke(node.FullPath, id)));
            }

            menu.Items.Add(add);
            menu.Items.Add(Item("Upload files…", "", () => UploadRequested?.Invoke(node.FullPath)));
            menu.Items.Add(Item("Record audio here…", "", () => RecordRequested?.Invoke(node.FullPath)));
            menu.Items.Add(Item("Open folder in File Explorer", "", () => StartExplorer(node.FullPath, select: false)));
            menu.Items.Add(Item("Refresh", RefreshKeys, Refresh));
        }
        else
        {
            menu.Items.Add(Item("Open", "Enter", () => Open(node)));
            if (Playback.SoundFiles.IsSound(node.FullPath))
            {
                // in the AMPLE workflow Play opens the preview window, as it always did; where a click plays in the strip, Play does that too and the window has its own item
                bool strip = StudioBehaviour.Of("sound.play") != "window";
                menu.Items.Add(Item("Play", "", () => { if (strip) Preview(node); else PlayRequested?.Invoke(node.FullPath); }));
                if (strip) menu.Items.Add(Item("Open preview", "Double click", () => PlayRequested?.Invoke(node.FullPath)));
            }

            menu.Items.Add(Item("Use in song", "", () => UseInSongRequested?.Invoke(node.FullPath)));
            if (PointTargets?.Invoke(node.FullPath) is { Count: > 0 } targets)
            {
                // G4: an existing block of the open song points its parameter at the file (one change, Undo takes it back)
                MenuItem point = new() { Header = "Point a block at it", Template = submenuTemplate, Foreground = TextBrush };
                foreach ((string label, Action run) in targets) point.Items.Add(Item(label, "", run));
                menu.Items.Add(point);
            }

            menu.Items.Add(Item("Show where used", "", () => WhereUsedRequested?.Invoke(node.FullPath)));
            if (IsMidi(node.FullPath)) menu.Items.Add(Item("MIDI file details", "", () => MidiDetailsRequested?.Invoke(node.FullPath)));
            menu.Items.Add(Item("Reveal in File Explorer", "", () => StartExplorer(node.FullPath, select: true)));
        }

        if (!node.IsRoot)
        {
            menu.Items.Add(new Separator { Background = MenuEdge });
            menu.Items.Add(Item("Rename…", "F2", () => RenameRequested?.Invoke(node.FullPath)));
            menu.Items.Add(Item("Duplicate", "", () => DuplicateRequested?.Invoke(node.FullPath)));
            menu.Items.Add(Item("Move to folder…", "", () => MoveRequested?.Invoke([node.FullPath], null)));
            menu.Items.Add(Item("Delete", "Del", () => DeleteRequested?.Invoke([node.FullPath])));
            menu.Items.Add(new Separator { Background = MenuEdge });
            menu.Items.Add(Item("Copy name", "", () => CopyText(node.Name)));
            menu.Items.Add(Item("Copy path in the project", "", () => CopyText(RelativeText(node.FullPath))));
        }

        menu.Items.Add(Item("Copy full path", "", () => CopyText(node.FullPath)));
        menu.IsOpen = true;
    }

    private static MenuItem Item(string header, string gesture, Action run)
    {
        MenuItem item = new() { Header = header, InputGestureText = gesture, Template = itemTemplate, Foreground = TextBrush };
        item.Click += (_, _) => run();
        return item;
    }

    /// <summary>Starts the Windows File Explorer of this machine on a path of the project, with each argument given apart (no shell, no joined text).</summary>
    private void StartExplorer(string path, bool select)
    {
        if (root is null || !IsUnder(path, root)) return;
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (windows.Length == 0) return;
        var start = new ProcessStartInfo(Path.Combine(windows, "explorer.exe")) { UseShellExecute = false };
        if (select)
        {
            start.ArgumentList.Add("/select,");
            start.ArgumentList.Add(path);
        }
        else
        {
            start.ArgumentList.Add(path);
        }

        try
        {
            using Process? process = Process.Start(start);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            // Nothing to do: File Explorer could not be started.
        }
    }

    private static void CopyText(string text)
    {
        try
        {
            Clipboard.SetText(text);
        }
        catch (ExternalException)
        {
            // The clipboard is held by another program; the copy is skipped.
        }
    }

    private static ControlTemplate MakeMenuTemplate()
    {
        FrameworkElementFactory border = new(typeof(Border));
        border.SetValue(Border.BackgroundProperty, MenuBack);
        border.SetValue(Border.BorderBrushProperty, MenuEdge);
        border.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        border.SetValue(Border.PaddingProperty, new Thickness(2));
        border.AppendChild(new FrameworkElementFactory(typeof(ItemsPresenter)));
        ControlTemplate template = new(typeof(ContextMenu)) { VisualTree = border };
        template.Seal();
        return template;
    }

    private static ControlTemplate MakeItemTemplate()
    {
        FrameworkElementFactory border = new(typeof(Border));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        border.SetValue(Border.PaddingProperty, new Thickness(12, 5, 12, 5));
        border.SetValue(FrameworkElement.MinWidthProperty, 180.0);
        FrameworkElementFactory dock = new(typeof(DockPanel));
        FrameworkElementFactory gesture = new(typeof(TextBlock));
        gesture.SetValue(DockPanel.DockProperty, Dock.Right);
        gesture.SetValue(TextBlock.TextProperty, new TemplateBindingExtension(MenuItem.InputGestureTextProperty));
        gesture.SetValue(TextBlock.ForegroundProperty, Muted);
        gesture.SetValue(FrameworkElement.MarginProperty, new Thickness(24, 0, 0, 0));
        FrameworkElementFactory header = new(typeof(ContentPresenter));
        header.SetValue(ContentPresenter.ContentSourceProperty, "Header");
        header.SetValue(ContentPresenter.RecognizesAccessKeyProperty, true);
        dock.AppendChild(gesture);
        dock.AppendChild(header);
        border.AppendChild(dock);
        ControlTemplate template = new(typeof(MenuItem)) { VisualTree = border };
        template.Triggers.Add(new Trigger { Property = MenuItem.IsHighlightedProperty, Value = true, Setters = { new Setter(Control.BackgroundProperty, HoverBack) } });
        template.Seal();
        return template;
    }

    /// <summary>A menu item with a submenu: the same row as <see cref="MakeItemTemplate"/> with a "▸", and a dark popup on its right.</summary>
    private static ControlTemplate MakeSubmenuTemplate()
    {
        FrameworkElementFactory grid = new(typeof(Grid));
        FrameworkElementFactory border = new(typeof(Border));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        border.SetValue(Border.PaddingProperty, new Thickness(12, 5, 12, 5));
        border.SetValue(FrameworkElement.MinWidthProperty, 180.0);
        FrameworkElementFactory dock = new(typeof(DockPanel));
        FrameworkElementFactory arrow = new(typeof(TextBlock));
        arrow.SetValue(DockPanel.DockProperty, Dock.Right);
        arrow.SetValue(TextBlock.TextProperty, "▸");
        arrow.SetValue(TextBlock.ForegroundProperty, Muted);
        arrow.SetValue(FrameworkElement.MarginProperty, new Thickness(24, 0, 0, 0));
        FrameworkElementFactory header = new(typeof(ContentPresenter));
        header.SetValue(ContentPresenter.ContentSourceProperty, "Header");
        header.SetValue(ContentPresenter.RecognizesAccessKeyProperty, true);
        dock.AppendChild(arrow);
        dock.AppendChild(header);
        border.AppendChild(dock);

        FrameworkElementFactory popup = new(typeof(Popup));
        popup.SetValue(Popup.PlacementProperty, PlacementMode.Right);
        popup.SetValue(Popup.IsOpenProperty, new TemplateBindingExtension(MenuItem.IsSubmenuOpenProperty));
        popup.SetValue(Popup.AllowsTransparencyProperty, true);
        popup.SetValue(Popup.PopupAnimationProperty, PopupAnimation.None);
        popup.SetValue(UIElement.FocusableProperty, false);
        FrameworkElementFactory panel = new(typeof(Border));
        panel.SetValue(Border.BackgroundProperty, MenuBack);
        panel.SetValue(Border.BorderBrushProperty, MenuEdge);
        panel.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        panel.SetValue(Border.PaddingProperty, new Thickness(2));
        panel.AppendChild(new FrameworkElementFactory(typeof(ItemsPresenter)));
        popup.AppendChild(panel);

        grid.AppendChild(border);
        grid.AppendChild(popup);
        ControlTemplate template = new(typeof(MenuItem)) { VisualTree = grid };
        template.Triggers.Add(new Trigger { Property = MenuItem.IsHighlightedProperty, Value = true, Setters = { new Setter(Control.BackgroundProperty, HoverBack) } });
        template.Seal();
        return template;
    }

    private static Brush SolidArgb(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(StudioTheme.Argb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    private static Brush Solid(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(StudioTheme.Rgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private sealed class Node(string fullPath, string name, bool isFolder, bool isRoot, Node? parent)
    {
        public string FullPath { get; } = fullPath;

        public string Name { get; } = name;

        public bool IsFolder { get; } = isFolder;

        public bool IsRoot { get; } = isRoot;

        public Node? Parent { get; } = parent;

        public int Depth { get; } = parent is null ? 0 : parent.Depth + 1;

        public List<Node> Children { get; } = [];

        /// <summary>Gets whether this is a row of a song outline (a group or a block), not a file.</summary>
        public bool IsOutline { get; init; }

        /// <summary>Gets the block a row of the outline names, or empty for a group.</summary>
        public string Block { get; init; } = string.Empty;

        /// <summary>Gets the song file a row of the outline belongs to.</summary>
        public string Song { get; init; } = string.Empty;

        /// <summary>Gets whether the row can open: a song file or a group of the outline.</summary>
        public bool Expandable => IsOutline ? Block.Length == 0 : !IsFolder && !IsRoot && FullPath.EndsWith(".amplet", StringComparison.OrdinalIgnoreCase);
    }

    private sealed class Row(Node node, Border element)
    {
        public Node Node { get; } = node;

        public Border Element { get; } = element;

        public TextBlock Arrow => (TextBlock)((Grid)Element.Child).Children[0];

        public bool Hovered { get; set; }
    }
}
