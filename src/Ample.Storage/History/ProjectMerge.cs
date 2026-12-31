using Ample.Language;

namespace Ample.Storage.History;

/// <summary>The three states of a merge, as they were read.</summary>
/// <param name="From">The branch that is merged.</param>
/// <param name="FromHead">Its newest checkpoint.</param>
/// <param name="To">The open branch, which gets the result.</param>
/// <param name="ToHead">Its newest checkpoint.</param>
/// <param name="Start">The files where the two parted, or null when they have no checkpoint in common.</param>
/// <param name="Mine">The files of the open branch as they are on the disk.</param>
/// <param name="Theirs">The files of the other branch.</param>
/// <param name="Nothing">Whether the open branch has every checkpoint of the other one already.</param>
public sealed record MergeSides(
    string From,
    string FromHead,
    string To,
    string ToHead,
    IReadOnlyDictionary<string, string>? Start,
    IReadOnlyDictionary<string, string> Mine,
    IReadOnlyDictionary<string, string> Theirs,
    bool Nothing)
{
    /// <summary>
    /// Gets a value indicating whether the two branches parted at more than one checkpoint (each took an older state of the other): there is no single start
    /// then, <see cref="Start"/> is null, and everything in which the two differ is shown, as a choice or as something that comes along.
    /// </summary>
    public bool SeveralStarts { get; init; }
}

/// <summary>Something that both branches changed: a part of a song, or a whole file.</summary>
/// <param name="Path">The project path.</param>
/// <param name="Key">The part of the song, or null for the whole file.</param>
/// <param name="What">What the person reads.</param>
/// <param name="Mine">Its text on the open branch, or null when it was removed there.</param>
/// <param name="Theirs">Its text on the other branch, or null when it was removed there.</param>
public sealed record MergeChoice(string Path, string? Key, string What, string? Mine, string? Theirs);

/// <summary>Something that comes along from the other branch.</summary>
/// <param name="Path">The project path.</param>
/// <param name="What">The part of the song, or the path of a whole file.</param>
/// <param name="Change">"added", "changed" or "removed".</param>
public sealed record MergeArrival(string Path, string What, string Change);

/// <summary>A merge of two branches before anything is written: what comes along, and what the person chooses. A song is merged part by part, every other file as a whole.</summary>
public sealed class ProjectMerge
{
    private readonly Dictionary<string, SongMerge> songs = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, string> None = [];
    private readonly Func<string, IReadOnlyDictionary<string, string>, AmpleDocument> parse;

    private ProjectMerge(MergeSides sides, Func<string, IReadOnlyDictionary<string, string>, AmpleDocument> parse)
    {
        Sides = sides;
        this.parse = parse;
        List<MergeChoice> choices = [];
        List<MergeArrival> arrivals = [];
        foreach (string path in sides.Mine.Keys.Union(sides.Theirs.Keys).Order(StringComparer.Ordinal))
        {
            string? start = sides.Start?.GetValueOrDefault(path), mine = sides.Mine.GetValueOrDefault(path), theirs = sides.Theirs.GetValueOrDefault(path);
            if (mine == theirs || (sides.Start is not null && start == theirs) || (start is null && theirs is null)) continue;
            if (path.EndsWith(".amplet", StringComparison.OrdinalIgnoreCase) && mine is not null && theirs is not null
                && SongMerge.Of(start is null ? null : parse(start, sides.Start ?? None), parse(mine, sides.Mine), parse(theirs, sides.Theirs)) is { } song)
            {
                songs[path] = song;
                IEnumerable<SongMergePart> parts = song.OrderOfPlacesOnly ? song.Parts : song.Parts.Append(song.Order);
                choices.AddRange(parts.Where(p => p.State == SongMergeState.Choice).Select(p => new MergeChoice(path, p.Key, p.What, p.Mine, p.Theirs)));
                arrivals.AddRange(parts.Where(p => p.State == SongMergeState.Comes && !p.IsPlace).Select(p => new MergeArrival(path, p.What, Change(p.Mine, p.Theirs))));
            }
            else if ((sides.Start is not null && start == mine) || (start is null && mine is null))
            {
                arrivals.Add(new MergeArrival(path, path, Change(mine, theirs)));
            }
            else
            {
                choices.Add(new MergeChoice(path, null, path, mine, theirs));
            }
        }

        Choices = choices;
        Arrivals = arrivals;
    }

    /// <summary>Gets what was read.</summary>
    public MergeSides Sides { get; }

    /// <summary>Gets what both branches changed.</summary>
    public IReadOnlyList<MergeChoice> Choices { get; }

    /// <summary>Gets what comes along.</summary>
    public IReadOnlyList<MergeArrival> Arrivals { get; }

    /// <summary>Gets whether the open branch has everything already: nothing comes along and there is nothing to choose.</summary>
    public bool ChangesNothing =>
        Sides.Nothing || (Choices.Count == 0 && Files(new HashSet<MergeChoice>()) is { } files && files.Count == Sides.Mine.Count && files.All(f => Sides.Mine.GetValueOrDefault(f.Key) == f.Value));

    /// <summary>Works out a merge; nothing is written.</summary>
    /// <param name="sides">The three states.</param>
    /// <param name="parse">Reads a song, given its text and the files of the state it is of (the components that it imports are read from those).</param>
    /// <returns>The merge.</returns>
    public static ProjectMerge Of(MergeSides sides, Func<string, IReadOnlyDictionary<string, string>, AmpleDocument> parse)
    {
        ArgumentNullException.ThrowIfNull(sides);
        ArgumentNullException.ThrowIfNull(parse);
        return new ProjectMerge(sides, parse);
    }

    /// <summary>The files of the open branch after the merge.</summary>
    /// <param name="theirs">The choices for which the other branch is taken; for the rest the open branch stays.</param>
    /// <returns>Every file.</returns>
    public IReadOnlyDictionary<string, string> Files(IReadOnlySet<MergeChoice> theirs)
    {
        ArgumentNullException.ThrowIfNull(theirs);
        Dictionary<string, string> files = new(Sides.Mine, StringComparer.Ordinal);
        foreach ((string path, SongMerge song) in songs)
        {
            HashSet<string> taken = [.. theirs.Where(c => c.Path == path && c.Key is not null).Select(c => c.Key!)];
            if (taken.Count > 0 || song.Parts.Append(song.Order).Any(p => p.State == SongMergeState.Comes)) files[path] = song.Text(taken.Contains);
        }

        foreach (string path in Arrivals.Where(a => !songs.ContainsKey(a.Path)).Select(a => a.Path).Concat(theirs.Where(c => c.Key is null).Select(c => c.Path)))
        {
            if (Sides.Theirs.TryGetValue(path, out string? text)) files[path] = text;
            else files.Remove(path);
        }

        return files;
    }

    /// <summary>
    /// The errors that a song has after the merge and in neither branch: a block that reads one that is gone, or an import of a file that the other branch removed.
    /// </summary>
    /// <param name="files">The files after the merge.</param>
    /// <returns>One line for each, with its file.</returns>
    public IReadOnlyList<string> NewErrors(IReadOnlyDictionary<string, string> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        List<string> found = [];
        foreach (string path in files.Keys.Where(IsSong).Order(StringComparer.Ordinal))
        {
            if (Reads(path, files, Sides.Mine) || Reads(path, files, Sides.Theirs)) continue;   // it is as it was on one of the branches
            HashSet<string> known = [.. Errors(path, Sides.Mine), .. Errors(path, Sides.Theirs)];
            found.AddRange(Errors(path, files).Where(e => !known.Contains(e)).Select(e => path + ": " + e));
        }

        return found;
    }

    // whether a song and every file that it could import are the same in both
    private static bool Reads(string song, IReadOnlyDictionary<string, string> a, IReadOnlyDictionary<string, string> b) =>
        a.GetValueOrDefault(song) == b.GetValueOrDefault(song)
        && a.Keys.Union(b.Keys).Where(f => !IsSong(f)).All(f => a.GetValueOrDefault(f) == b.GetValueOrDefault(f));

    private static bool IsSong(string path) => path.EndsWith(".amplet", StringComparison.OrdinalIgnoreCase);

    private IEnumerable<string> Errors(string path, IReadOnlyDictionary<string, string> files) => !files.TryGetValue(path, out string? text) ? []
        : parse(text, files).Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Message).Distinct();

    private static string Change(string? mine, string? theirs) => mine is null ? "added" : theirs is null ? "removed" : "changed";
}
