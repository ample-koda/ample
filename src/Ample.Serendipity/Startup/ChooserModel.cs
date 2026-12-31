namespace Ample.Serendipity.Startup;

/// <summary>What the person chose.</summary>
internal enum ChoiceKind
{
    /// <summary>A project that is there.</summary>
    Open,

    /// <summary>A new project; its name is asked next.</summary>
    New,

    /// <summary>The project with a first song, made when it is not there.</summary>
    FirstSong,

    /// <summary>Nothing.</summary>
    None,
}

/// <summary>The answer of the chooser.</summary>
/// <param name="Kind">What was chosen.</param>
/// <param name="Folder">The project, for <see cref="ChoiceKind.Open"/>.</param>
internal sealed record ProjectChoice(ChoiceKind Kind, string Folder = "");

/// <summary>Whether the folder of a recent project is there.</summary>
internal enum FolderState
{
    /// <summary>It is looked up; a network folder can take long.</summary>
    Looking,

    /// <summary>It is there.</summary>
    There,

    /// <summary>It is gone.</summary>
    Gone,
}

/// <summary>A recent project.</summary>
/// <param name="Folder">Its folder.</param>
/// <param name="When">When it was opened last, in words; empty when it is not known.</param>
internal sealed record RecentRow(string Folder, string When)
{
    /// <summary>Gets the name: that of the folder.</summary>
    internal string Name => UserFolderText.NameOf(Folder);

    /// <summary>Gets or sets whether the folder is there.</summary>
    internal FolderState State { get; set; }

    /// <summary>Gets the line under the name.</summary>
    internal string Line => State switch
    {
        FolderState.Gone => "Folder not found: " + UserFolderText.Shown(Folder),
        FolderState.Looking => "Looking for the folder: " + UserFolderText.Shown(Folder),
        _ => UserFolderText.Shown(Folder),
    };

    /// <summary>Gets the whole row in words.</summary>
    internal string Spoken => string.Join(", ", new[] { Name, When, Line }.Where(t => t.Length > 0));
}

/// <summary>The list of the chooser: which row is chosen and what may be opened.</summary>
/// <param name="recent">The recent projects, newest first.</param>
/// <param name="reopen">The setting "Always reopen the last project".</param>
internal sealed class ChooserModel(IEnumerable<RecentRow> recent, bool reopen)
{
    private readonly List<RecentRow> rows = [.. recent];

    /// <summary>Gets the rows.</summary>
    internal IReadOnlyList<RecentRow> Rows => rows;

    /// <summary>Gets a value indicating whether the last project always opens.</summary>
    internal bool Reopen { get; } = reopen;

    /// <summary>Gets the number of the chosen row; -1 without rows.</summary>
    internal int At { get; private set; } = 0;

    /// <summary>Gets the chosen row, or null.</summary>
    internal RecentRow? Chosen => At >= 0 && At < rows.Count ? rows[At] : null;

    /// <summary>Gets the project that Enter opens, or null: only a folder that is there.</summary>
    internal ProjectChoice? Opens => Chosen is { State: FolderState.There } row ? new(ChoiceKind.Open, row.Folder) : null;

    /// <summary>Makes the list from the settings.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="now">Now, in the time of this place.</param>
    /// <returns>The list; every folder is still to be looked up.</returns>
    internal static ChooserModel From(StudioSettings settings, DateTime now) =>
        new(settings.RecentProjects.Select(f => new RecentRow(f, OpenedText.Of(settings.Start.OpenedAt(f), now))), settings.Documents.ReopenLast);

    /// <summary>Chooses a row; past an end it stays on the last one.</summary>
    /// <param name="to">The number of the row.</param>
    internal void Choose(int to) => At = rows.Count == 0 ? -1 : Math.Clamp(to, 0, rows.Count - 1);

    /// <summary>Takes a project that is gone off the list.</summary>
    /// <param name="row">The row.</param>
    /// <returns>True when it went; a project that is there stays.</returns>
    internal bool Remove(RecentRow row)
    {
        if (row.State != FolderState.Gone || !rows.Remove(row)) return false;
        Choose(At);
        return true;
    }
}
