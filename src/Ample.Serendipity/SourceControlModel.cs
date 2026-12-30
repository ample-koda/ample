namespace Ample.Serendipity;

/// <summary>One changed file as the Source Control panel and the Project panel show it.</summary>
/// <param name="Path">The project path.</param>
/// <param name="Kind">What happened to the file on the disk, or null when only the open document differs.</param>
/// <param name="Unsaved">Whether the file is open with changes that are not saved.</param>
public sealed record ChangeRow(string Path, WorkingChangeKind? Kind, bool Unsaved)
{
    /// <summary>Gets the letter of the change, as Visual Studio shows it: A (added), M (changed) or D (removed).</summary>
    public string Letter => Kind switch
    {
        WorkingChangeKind.Added => "A",
        WorkingChangeKind.Deleted => "D",
        _ => "M",
    };

    /// <summary>Gets the change in words.</summary>
    public string Said => (Kind switch
    {
        WorkingChangeKind.Added => "added",
        WorkingChangeKind.Deleted => "removed",
        WorkingChangeKind.Modified => "changed",
        _ => string.Empty,
    }, Unsaved) switch
    {
        ({ Length: > 0 } kind, true) => kind + ", not saved yet",
        ({ Length: > 0 } kind, false) => kind,
        _ => "not saved yet",
    };

    /// <summary>Gets what a screen reader says for the row.</summary>
    public string Title => $"{Path}, {Said}";

    /// <summary>Gets whether an older version of the file exists to compare with and to go back to.</summary>
    public bool HasOlder => Kind != WorkingChangeKind.Added;
}

/// <summary>What the Source Control panel shows of a project that has it on.</summary>
/// <param name="Branch">The branch that is open.</param>
/// <param name="Branches">The branches that can be switched to, the open one included.</param>
/// <param name="Changes">The changed files.</param>
/// <param name="Latest">The newest revisions of the branch, newest first.</param>
/// <param name="Features">What the source control system can do.</param>
/// <param name="Problem">What went wrong with the last read, or null.</param>
public sealed record SourceControlFacts(
    string Branch, IReadOnlyList<string> Branches, IReadOnlyList<ChangeRow> Changes, IReadOnlyList<OutlineNode> Latest, SourceControlFeatures Features, string? Problem = null)
{
    /// <summary>Whether the panel would show the same.</summary>
    /// <param name="other">The other facts.</param>
    /// <returns>True when nothing differs.</returns>
    public bool SameAs(SourceControlFacts? other) => other is not null && Branch == other.Branch && Features == other.Features && Problem == other.Problem
        && Branches.SequenceEqual(other.Branches) && Changes.SequenceEqual(other.Changes) && Latest.SequenceEqual(other.Latest);
}

/// <summary>The item of the status bar.</summary>
/// <param name="Text">What it shows.</param>
/// <param name="Tip">The explanation, also what a screen reader says.</param>
public sealed record SourceControlItem(string Text, string Tip);

/// <summary>The rules of the Source Control panel, the status bar, the menu and the marks, without a window.</summary>
public static class SourceControlModel
{
    /// <summary>The command that opens the panel.</summary>
    public const string PanelCommand = "source-control";

    /// <summary>The command that opens the wizard.</summary>
    public const string OnCommand = "source-control-on";

    /// <summary>The command that turns source control off.</summary>
    public const string OffCommand = "source-control-off";

    /// <summary>How many revisions the panel lists.</summary>
    public const int LatestCount = 6;

    // the commands of a project that has source control on, with what the system must be able to do for each
    private static readonly Dictionary<string, SourceControlFeatures> Commands = new(StringComparer.Ordinal)
    {
        [OffCommand] = SourceControlFeatures.None,
        ["branches"] = SourceControlFeatures.None,
        ["history-graph"] = SourceControlFeatures.None,
        ["compare"] = SourceControlFeatures.None,
        ["checkpoint"] = SourceControlFeatures.None,
        ["new-branch"] = SourceControlFeatures.None,
        ["tag-here"] = SourceControlFeatures.Tags,
        ["merge"] = SourceControlFeatures.Merge,
        ["promote"] = SourceControlFeatures.Promote,
        ["clean-history"] = SourceControlFeatures.CleanUp,
        ["look-only"] = SourceControlFeatures.LookOnly,
        ["exit-preview"] = SourceControlFeatures.LookOnly,
    };

    /// <summary>Whether a command belongs to source control, so that its state decides about it.</summary>
    /// <param name="id">The id of the command.</param>
    /// <returns>True for a command of source control.</returns>
    public static bool Owns(string? id) => id is PanelCommand or OnCommand || (id is not null && Commands.ContainsKey(id));

    /// <summary>Whether a command is offered (in the menu, the palette and with its keys).</summary>
    /// <param name="id">The id of the command.</param>
    /// <param name="state">The state of the open project, or null without one.</param>
    /// <returns>True when it is offered; a command that is not of source control always is.</returns>
    public static bool Offers(string? id, SourceControlState? state)
    {
        if (id is null || !Owns(id) || id == PanelCommand) return true;   // the panel says what is off, and how to turn it on
        bool on = state is { IsOn: true };
        if (id == OnCommand) return !on;
        return on && (state!.Features & Commands[id]) == Commands[id];
    }

    /// <summary>The changed files: what differs on the disk, and the open files with changes that are not saved.</summary>
    /// <param name="changes">The files on the disk that differ from the newest revision.</param>
    /// <param name="unsaved">The project paths of the open files with changes that are not saved.</param>
    /// <param name="justSaved">The files that were saved after the files on the disk were read: they stay in the list until the next read.</param>
    /// <returns>The rows, by path.</returns>
    public static IReadOnlyList<ChangeRow> Rows(IEnumerable<WorkingChange> changes, IEnumerable<string> unsaved, IEnumerable<string>? justSaved = null)
    {
        HashSet<string> open = new(unsaved ?? [], StringComparer.OrdinalIgnoreCase);
        List<ChangeRow> rows = [.. (changes ?? []).Select(c => new ChangeRow(c.Path, c.Kind, open.Remove(c.Path)))];
        rows.AddRange(open.Select(path => new ChangeRow(path, null, true)));
        HashSet<string> listed = new(rows.Select(r => r.Path), StringComparer.OrdinalIgnoreCase);
        rows.AddRange((justSaved ?? []).Where(listed.Add).Select(path => new ChangeRow(path, WorkingChangeKind.Modified, false)));
        return [.. rows.OrderBy(r => r.Path, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>The branches to switch to. The open one is always there, also while the history has no revision yet and so no branches.</summary>
    /// <param name="model">The history, or null without one.</param>
    /// <param name="current">The branch that is open.</param>
    /// <returns>The names.</returns>
    public static IReadOnlyList<string> BranchNames(HistoryModel? model, string current)
    {
        List<string> names = [.. (model?.Lines ?? []).Where(l => !l.Archived).Select(l => l.Name)];
        if (current.Length > 0 && !names.Contains(current, StringComparer.Ordinal)) names.Insert(0, current);
        return names;
    }

    /// <summary>The newest revisions of a branch, from its newest one back.</summary>
    /// <param name="model">The history.</param>
    /// <param name="branch">The branch.</param>
    /// <returns>At most <see cref="LatestCount"/> revisions, newest first.</returns>
    public static IReadOnlyList<OutlineNode> Latest(HistoryModel? model, string branch)
    {
        List<OutlineNode> found = [];
        for (OutlineNode? at = model?.Node(model.HeadOf(branch)); at is not null && found.Count < LatestCount; at = model!.Node(at.ParentId)) found.Add(at);
        return found;
    }

    /// <summary>What the status bar shows.</summary>
    /// <param name="state">The state of the open project, or null without one.</param>
    /// <param name="facts">What is known of it when it is on, or null while it is read.</param>
    /// <returns>The item, or null when there is nothing to show.</returns>
    public static SourceControlItem? Item(SourceControlState? state, SourceControlFacts? facts)
    {
        if (state is null || (!state.IsOn && !state.CanTurnOn)) return null;   // nothing to click: a project on a server has its history there
        if (!state.IsOn) return new("Add to source control", "Source control is off for this project. Click to turn it on.");
        if (facts is null) return new("Source control", "Source control is on. Its state is being read.");
        int count = facts.Changes.Count;
        string changed = count switch { 0 => "no changes", 1 => "1 changed file", _ => FormattableString.Invariant($"{count} changed files") };
        return new(count == 0 ? facts.Branch : FormattableString.Invariant($"{facts.Branch}  •  {count}"), $"Branch {facts.Branch}, {changed}. Click for the branches and the panel.");
    }

    /// <summary>Whether a checkpoint can be made: there is something new and it has a name.</summary>
    /// <param name="facts">What the panel shows.</param>
    /// <param name="message">The name that was typed.</param>
    /// <param name="chosen">How many files are chosen for it.</param>
    /// <returns>Why not, or null when it can.</returns>
    public static string? WhyNoCheckpoint(SourceControlFacts? facts, string? message, int chosen = int.MaxValue) => facts switch
    {
        null => "The changes are being read.",
        { Changes.Count: 0 } => "There are no changes since the newest checkpoint.",
        _ when chosen == 0 => "Choose at least one file.",
        _ when string.IsNullOrWhiteSpace(message) => "Write what changed first.",
        _ => null,
    };
}

/// <summary>
/// The quiet hint that source control exists comes at every opening of a project until the person clicks it away for that project, on this computer. The status bar and the
/// panel stay as the places to turn it on. The file is the person's own settings file.
/// </summary>
public sealed class SourceControlHintSettings
{
    private const int Most = 500;

    /// <summary>Gets or sets the folders of the projects whose hint was clicked away, or that had source control on once, the newest last.</summary>
    public List<string> Away { get; set; } = [];

    /// <summary>Tells whether the hint of a project stays away.</summary>
    /// <param name="projectRoot">The folder of the project.</param>
    /// <returns>True after <see cref="KeepAway"/>.</returns>
    public bool IsAway(string projectRoot) => Away.Contains(Key(projectRoot), StringComparer.OrdinalIgnoreCase);

    /// <summary>Keeps the hint of a project away from now on.</summary>
    /// <param name="projectRoot">The folder of the project.</param>
    /// <returns>True when that is new.</returns>
    public bool KeepAway(string projectRoot)
    {
        if (IsAway(projectRoot)) return false;
        Away.Add(Key(projectRoot));
        Normalize();
        return true;
    }

    /// <summary>Holds the list in its limits (the settings file can be edited by hand).</summary>
    public void Normalize()
    {
        Away = [.. (Away ?? []).Where(p => !string.IsNullOrWhiteSpace(p))];
        if (Away.Count > Most) Away.RemoveRange(0, Away.Count - Most);
    }

    private static string Key(string projectRoot) => System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(projectRoot));
}
