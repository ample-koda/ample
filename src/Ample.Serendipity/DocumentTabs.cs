namespace Ample.Serendipity;

/// <summary>Where the person is in an open file: the caret, the scroll of its text and the view that is shown. A reopened tab comes back there.</summary>
/// <param name="Caret">The caret as a character offset (0-based).</param>
/// <param name="Top">The vertical scroll of the text, in pixels.</param>
/// <param name="Left">The horizontal scroll of the text, in pixels.</param>
/// <param name="View">The view of the document (a song: 0 Blocks, 1 Source, ...; a sequence: 0 the sequencer, 1 the text).</param>
public readonly record struct DocumentPlace(int Caret, double Top, double Left, int View)
{
    /// <summary>Holds the values inside their limits (a place from the settings file may be anything).</summary>
    /// <returns>The place with sane values.</returns>
    public DocumentPlace Clean() => new(Math.Max(0, Caret), Finite(Top), Finite(Left), Math.Clamp(View, 0, 16));

    private static double Finite(double value) => double.IsFinite(value) ? Math.Clamp(value, 0, 10_000_000) : 0;
}

/// <summary>
/// The files that were closed last, newest first, with their place (H2, Ctrl+Shift+T as in Visual Studio and the browsers). A file is kept once (closing it again moves it up),
/// and at most <see cref="Capacity"/> are kept. Pure: the window pushes on a close and pops on the command.
/// </summary>
public sealed class ClosedDocuments
{
    /// <summary>The most closed files that are kept.</summary>
    public const int Capacity = 25;

    private readonly List<(string Path, DocumentPlace Place)> closed = [];

    /// <summary>Gets how many closed files are kept.</summary>
    public int Count => closed.Count;

    /// <summary>Notes that a file was closed.</summary>
    /// <param name="fullPath">The full path of the file.</param>
    /// <param name="place">Where the person was in it.</param>
    public void Push(string fullPath, DocumentPlace place)
    {
        ArgumentException.ThrowIfNullOrEmpty(fullPath);
        closed.RemoveAll(c => string.Equals(c.Path, fullPath, StringComparison.OrdinalIgnoreCase));
        closed.Insert(0, (fullPath, place));
        if (closed.Count > Capacity) closed.RemoveRange(Capacity, closed.Count - Capacity);
    }

    /// <summary>Takes the file that was closed last and is not open now (files that are open again are dropped on the way).</summary>
    /// <param name="isOpen">Whether a file is open now.</param>
    /// <param name="entry">The file and its place.</param>
    /// <returns>False when no closed file is left.</returns>
    public bool TryPop(Func<string, bool> isOpen, out (string Path, DocumentPlace Place) entry)
    {
        ArgumentNullException.ThrowIfNull(isOpen);
        while (closed.Count > 0)
        {
            entry = closed[0];
            closed.RemoveAt(0);
            if (!isOpen(entry.Path)) return true;
        }

        entry = default;
        return false;
    }

    /// <summary>Forgets every closed file (another project was opened).</summary>
    public void Clear() => closed.Clear();
}

/// <summary>
/// The order in which the open files had the focus, newest first (H3: the list of open files shows the one used last first, as the Visual Studio window list does).
/// </summary>
public sealed class ActivationOrder
{
    private readonly List<string> order = [];

    /// <summary>Gets the paths, the one that had the focus last first.</summary>
    public IReadOnlyList<string> Paths => order;

    /// <summary>Notes that a file got the focus.</summary>
    /// <param name="fullPath">The full path.</param>
    public void Touch(string fullPath)
    {
        order.RemoveAll(p => string.Equals(p, fullPath, StringComparison.OrdinalIgnoreCase));
        order.Insert(0, fullPath);
    }

    /// <summary>Forgets a file (it was closed).</summary>
    /// <param name="fullPath">The full path.</param>
    public void Forget(string fullPath) => order.RemoveAll(p => string.Equals(p, fullPath, StringComparison.OrdinalIgnoreCase));

    /// <summary>Orders the open files: with nothing typed the one used last first, else the best match first (the file switcher's rule).</summary>
    /// <param name="open">The project-relative paths of the open files, in tab order.</param>
    /// <param name="query">What was typed.</param>
    /// <param name="relativeOrder">The project-relative paths in the order of <see cref="Paths"/>.</param>
    /// <returns>The paths to show.</returns>
    public static IReadOnlyList<string> Rank(IReadOnlyList<string> open, string? query, IReadOnlyList<string> relativeOrder)
    {
        ArgumentNullException.ThrowIfNull(open);
        ArgumentNullException.ThrowIfNull(relativeOrder);
        if (string.IsNullOrWhiteSpace(query))
        {
            // the used ones first, newest first, then the others in tab order (FileSwitcher.Rank would sort those by name)
            List<string> head = [.. relativeOrder.Where(open.Contains).Distinct(StringComparer.Ordinal)];
            return [.. head.Concat(open.Where(p => !head.Contains(p, StringComparer.Ordinal)))];
        }

        return FileSwitcher.Rank(open, query, relativeOrder, limit: Math.Max(1, open.Count));
    }
}

/// <summary>One tab that was open when the Studio closed (H4): its project-relative path ('/'), where the person was in it, and whether it had the focus.</summary>
public sealed class OpenTabState
{
    /// <summary>Gets or sets the project-relative path ('/').</summary>
    public string Path { get; set; } = string.Empty;

    /// <summary>Gets or sets the caret (a character offset).</summary>
    public int Caret { get; set; }

    private double top;

    /// <summary>Gets or sets the vertical scroll of the text; a value that is not a finite number is 0 (JSON cannot hold it, and the settings file must save).</summary>
    public double Top
    {
        get => top;
        set => top = double.IsFinite(value) ? value : 0;
    }

    /// <summary>Gets or sets the horizontal scroll of the text.</summary>
    public double Left { get; set; }

    /// <summary>Gets or sets the view of the document.</summary>
    public int View { get; set; }

    /// <summary>Gets or sets whether this tab was the active one.</summary>
    public bool Active { get; set; }

    /// <summary>Gets the place as the document takes it.</summary>
    public DocumentPlace Place => new DocumentPlace(Caret, Top, Left, View).Clean();
}

/// <summary>
/// The settings of the open files (H1, H4): whether the Studio opens the last project with its tabs on start, whether a single click in the Solution Explorer shows a
/// preview tab, and the tabs that were open when it closed. The paths are text from a file: they are held to project-relative shapes here and resolved through
/// <c>ProjectPath.Resolve</c> when they are opened.
/// </summary>
public sealed class DocumentSettings
{
    /// <summary>The most tabs that are remembered.</summary>
    public const int MaxTabs = 40;

    /// <summary>Gets or sets whether the Studio opens the last project and its tabs on start (on by default).</summary>
    public bool ReopenLast { get; set; } = true;

    /// <summary>Gets or sets whether a single click on a file in the Solution Explorer opens it in a preview tab (as Visual Studio does).</summary>
    public bool PreviewTab { get; set; } = true;

    /// <summary>The value of <see cref="NewSongView"/> that opens a new song on the block board.</summary>
    public const string BlocksView = "blocks";

    /// <summary>The value of <see cref="NewSongView"/> that opens a new song on its code.</summary>
    public const string CodeView = "code";

    /// <summary>The value of <see cref="NewSongView"/> that opens a new song on its playlist.</summary>
    public const string PlaylistView = "playlist";

    /// <summary>The most songs without a name that are remembered.</summary>
    public const int MaxUnnamed = 100;

    /// <summary>Gets or sets the songs that were made at once and have no name of their own yet: the first save asks for it.</summary>
    public List<UnnamedSong> Unnamed { get; set; } = [];

    /// <summary>Gets or sets the view a new song opens in: <see cref="BlocksView"/> or <see cref="CodeView"/>. Songs that already exist open as they were left.</summary>
    public string NewSongView { get; set; } = BlocksView;

    /// <summary>Gets or sets the template the New song dialog starts with (<c>blank</c>, <c>loop</c>, <c>demo</c> or <c>full</c>).</summary>
    public string NewSongTemplate { get; set; } = Ample.Storage.Projects.SongTemplates.DefaultId;

    /// <summary>Gets the index of the view a new song opens in (as <c>SongDocument.ViewIndex</c>: 0 blocks, 1 code, 5 playlist).</summary>
    public int NewSongViewIndex => NewSongView switch { CodeView => 1, PlaylistView => 5, _ => 0 };

    /// <summary>Gets or sets the project that was open when the Studio closed (a full path), or empty.</summary>
    public string LastProject { get; set; } = string.Empty;

    /// <summary>Gets or sets the tabs that were open then, in tab order.</summary>
    public List<OpenTabState> LastTabs { get; set; } = [];

    /// <summary>Holds the values to safe shapes: a rooted project folder, relative paths without "..", a limited count.</summary>
    public void Normalize()
    {
        NewSongView = NewSongView is CodeView or PlaylistView ? NewSongView : BlocksView;
        Unnamed = [.. (Unnamed ?? []).Where(u => u is { Path: { Length: > 0 and < 1000 } path, Hash.Length: 64 } && System.IO.Path.IsPathFullyQualified(path)).TakeLast(MaxUnnamed)];
        NewSongTemplate = Ample.Storage.Projects.SongTemplates.Find(NewSongTemplate).Id;
        string project = LastProject ?? string.Empty;
        LastProject = project.Length is > 0 and < 1000 && project.IndexOfAny(System.IO.Path.GetInvalidPathChars()) < 0 && System.IO.Path.IsPathRooted(project)
            ? project
            : string.Empty;
        List<OpenTabState> clean = [];
        foreach (OpenTabState? tab in LastTabs ?? [])
        {
            if (tab is null || !IsRelativeShape(tab.Path)) continue;
            if (clean.Any(t => string.Equals(t.Path, tab.Path, StringComparison.OrdinalIgnoreCase))) continue;
            DocumentPlace place = tab.Place;
            clean.Add(new OpenTabState { Path = tab.Path, Caret = place.Caret, Top = place.Top, Left = place.Left, View = place.View, Active = tab.Active });
            if (clean.Count >= MaxTabs) break;
        }

        LastTabs = clean;
    }

    /// <summary>Whether a text looks like a project-relative path: not empty, not rooted, no drive, no "..". The real check is <c>ProjectPath.Resolve</c> at the open.</summary>
    /// <param name="path">The text.</param>
    /// <returns>True when it may be tried.</returns>
    public static bool IsRelativeShape(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > 400 || path.IndexOfAny(System.IO.Path.GetInvalidPathChars()) >= 0) return false;
        if (System.IO.Path.IsPathRooted(path) || path.Contains(':', StringComparison.Ordinal)) return false;
        return !path.Split('/', '\\').Any(part => part == "..");
    }
}
