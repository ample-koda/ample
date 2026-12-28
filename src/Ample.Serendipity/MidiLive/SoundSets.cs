using System.IO;
using Ample.Language;
using Ample.Storage.Projects;

namespace Ample.Serendipity.MidiLive;

/// <summary>An instrument of a song that is a sound set.</summary>
/// <param name="Name">Its name in that song.</param>
/// <param name="Type">Its type.</param>
/// <param name="Why">Why the keys cannot play it, or null when they can.</param>
public sealed record SetInstrument(string Name, string Type, string? Why = null);

/// <summary>
/// A song as a set of instruments for the keys (plan <c>plan/sound-sets/PLAN.md</c>): the song as it was when it was chosen. It is read and never written. Made off the
/// window's thread by <see cref="SoundSets.Load"/>.
/// </summary>
public sealed class SoundSet
{
    /// <summary>Initializes a new instance of the <see cref="SoundSet"/> class.</summary>
    /// <param name="path">The full path of the song.</param>
    /// <param name="root">The folder of its project.</param>
    /// <param name="text">The text of the song.</param>
    /// <param name="document">The song, read.</param>
    /// <param name="parse">Reads a text the way the song that is open does.</param>
    /// <param name="instruments">Its instruments.</param>
    /// <param name="otherProject">Whether the song is in another project than the one that is open.</param>
    public SoundSet(string path, string root, string text, AmpleDocument document, Func<string, AmpleDocument> parse, IReadOnlyList<SetInstrument> instruments, bool otherProject)
    {
        (Path, Root, Text, Document, Parse, Instruments, OtherProject) = (path, root, text, document, parse, instruments, otherProject);
    }

    /// <summary>Gets the full path of the song.</summary>
    public string Path { get; }

    /// <summary>Gets the name of the song as a person says it: the file name without its extension.</summary>
    public string Name => System.IO.Path.GetFileNameWithoutExtension(Path);

    /// <summary>Gets the folder of the project the song is in.</summary>
    public string Root { get; }

    /// <summary>Gets the text of the song.</summary>
    public string Text { get; }

    /// <summary>Gets the song.</summary>
    public AmpleDocument Document { get; }

    /// <summary>Gets what reads a text.</summary>
    public Func<string, AmpleDocument> Parse { get; }

    /// <summary>Gets the instruments, in the order of the song; the grey ones too.</summary>
    public IReadOnlyList<SetInstrument> Instruments { get; }

    /// <summary>Gets a value indicating whether the song is in another project than the one that is open.</summary>
    public bool OtherProject { get; }

    /// <summary>Gets the instruments the keys can play.</summary>
    public IReadOnlyList<SetInstrument> Playable => [.. Instruments.Where(i => i.Why is null)];

    /// <summary>Gets the set as it was loaded when this one has changed values, or null for a set as it was loaded.</summary>
    public SoundSet? Source { get; private init; }

    /// <summary>Gets what gives this sound's set with the values changed now (a take that is kept later has the values of that moment), or null.</summary>
    internal Func<SoundSet>? Latest { get; init; }

    /// <summary>The set with another text: the values of a sound changed. Nothing is written anywhere.</summary>
    /// <param name="text">The text.</param>
    /// <param name="document">The text, read.</param>
    /// <param name="latest">What gives the set with the values of a later moment, or null.</param>
    /// <returns>The set.</returns>
    internal SoundSet WithText(string text, AmpleDocument document, Func<SoundSet>? latest = null) =>
        new(Path, Root, text, document, Parse, Instruments, OtherProject) { Source = Source ?? this, Latest = latest ?? Latest };

    /// <summary>The song as the place a take brings an instrument from.</summary>
    /// <returns>The origin; it names a project only when that is another one than the one that is open.</returns>
    internal TakeOrigin AsOrigin()
    {
        SoundSet now = Latest?.Invoke() ?? this;
        return new TakeOrigin(now.Path, now.Text, now.Parse) { Root = now.OtherProject ? now.Root : null };
    }
}

/// <summary>What came of reading a song as a set: the set, or why not.</summary>
/// <param name="Set">The set, or null.</param>
/// <param name="Problem">A short reason when there is no set.</param>
public sealed record SetLoad(SoundSet? Set, string? Problem);

/// <summary>A song in the list of sets.</summary>
/// <param name="Path">The full path.</param>
/// <param name="Group">The group of the list it is in (<see cref="SoundSets.GroupLast"/> and the others).</param>
/// <param name="Block">The instrument that was used, for a row of the last used.</param>
/// <param name="Missing">Whether the file is not there any more.</param>
public sealed record SetEntry(string Path, string Group, string? Block = null, bool Missing = false)
{
    /// <summary>Gets the name of the song.</summary>
    public string Name => System.IO.Path.GetFileNameWithoutExtension(Path);

    /// <summary>Gets the words of the row.</summary>
    public string Text => Block is null ? Name : $"{Name} - {Block}";
}

/// <summary>Finding, listing and reading the songs that can be a set. Every limit of the plan (rule 7) is here.</summary>
public static class SoundSets
{
    /// <summary>The group of the instruments that were played last.</summary>
    public const string GroupLast = "Last used";

    /// <summary>The group of the favourite songs.</summary>
    public const string GroupFavourites = "Favourites";

    /// <summary>The group of the songs that are open.</summary>
    public const string GroupOpen = "Open";

    /// <summary>The group of the other songs of the project.</summary>
    public const string GroupProject = "This project";

    /// <summary>The most songs of one project that are listed.</summary>
    public const int MostSongs = 500;

    /// <summary>The most folders of a project that are looked into, and how deep.</summary>
    public const int MostFolders = 200;

    /// <summary>How deep a project is looked into.</summary>
    public const int MostDepth = 4;

    /// <summary>The most instruments of a set that are listed.</summary>
    public const int MostInstruments = 200;

    /// <summary>The most favourites, and the most songs in the last used.</summary>
    public const int MostFavourites = 50, MostLast = 8;

    /// <summary>The most characters of a path that is kept.</summary>
    public const int MostPath = 400;

    /// <summary>The song file extension.</summary>
    public const string Extension = ".amplet";

    /// <summary>Whether a path may be a set: a full path of a song file, of a length that is kept.</summary>
    /// <param name="path">The path.</param>
    /// <returns>True when it may.</returns>
    public static bool IsSongPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > MostPath || path.IndexOf('\0', StringComparison.Ordinal) >= 0) return false;
        try
        {
            return Path.IsPathFullyQualified(path) && string.Equals(Path.GetExtension(path), Extension, StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    /// <summary>The project a song is in: the first folder above it with a project file.</summary>
    /// <param name="full">The full path of the song.</param>
    /// <returns>The folder and the path of the song in it, or null when the song is in no project.</returns>
    public static (string Root, string Relative)? Locate(string full)
    {
        if (!IsSongPath(full)) return null;
        try
        {
            string path = Path.GetFullPath(full);
            for (DirectoryInfo? dir = new FileInfo(path).Directory; dir is not null; dir = dir.Parent)
            {
                if (!File.Exists(Path.Combine(dir.FullName, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile))) continue;
                return (dir.FullName, Path.GetRelativePath(dir.FullName, path).Replace(Path.DirectorySeparatorChar, '/'));
            }
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // a path that cannot be read as one is no song
        }

        return null;
    }

    /// <summary>The songs of a project, by name. Folders that are links, and the private folder of the project, are not looked into; the number and the depth are limited.</summary>
    /// <param name="root">The project folder.</param>
    /// <returns>The full paths.</returns>
    public static IReadOnlyList<string> SongsOf(string root)
    {
        List<string> found = [];
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return found;
        Queue<(string Folder, int Depth)> todo = new([(Path.GetFullPath(root), 0)]);
        int folders = 0;
        while (todo.Count > 0 && found.Count < MostSongs && folders++ < MostFolders)
        {
            (string folder, int depth) = todo.Dequeue();
            try
            {
                foreach (string file in Directory.EnumerateFiles(folder, "*" + Extension))
                {
                    if (found.Count >= MostSongs) break;
                    if (new FileInfo(file).Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                    found.Add(file);
                }

                if (depth >= MostDepth) continue;
                foreach (string sub in Directory.EnumerateDirectories(folder))
                {
                    string name = Path.GetFileName(sub);
                    if (name.StartsWith('.') || new DirectoryInfo(sub).Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                    todo.Enqueue((sub, depth + 1));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // a folder that cannot be read has no songs here
            }
        }

        found.Sort(StringComparer.OrdinalIgnoreCase);
        return found;
    }

    /// <summary>Reads a song as a set. Reads the file: not on the window's thread.</summary>
    /// <param name="full">The full path of the song.</param>
    /// <param name="ownRoot">The folder of the project that is open, or an empty text.</param>
    /// <param name="parse">Reads a text the way the open song does.</param>
    /// <param name="openText">The text of the song when it is open and may have changes that are not saved, or null to read the file.</param>
    /// <param name="why">Why a block cannot be played, or null; asked per block, with the folder of the project of the song.</param>
    /// <returns>The set, or why not; never an exception.</returns>
    public static SetLoad Load(string full, string ownRoot, Func<string, AmpleDocument> parse, string? openText = null, Func<BlockNode, string, string?>? why = null)
    {
        ArgumentNullException.ThrowIfNull(parse);
        if (!IsSongPath(full)) return new SetLoad(null, "Not a song");
        if (Locate(full) is not { } place) return new SetLoad(null, "Not in a project");
        try
        {
            string? text = openText ?? ProjectFileAccess.ReadText(place.Root, place.Relative);   // outside the project, a link, too big: null
            if (text is null) return new SetLoad(null, "Cannot be read");
            if (text.Length == 0) return new SetLoad(null, "Not found");
            AmpleDocument doc = parse(text);
            bool other = !SamePath(place.Root, ownRoot);
            List<SetInstrument> list = [];
            foreach (BlockNode block in LiveSounds.InstrumentsOf(doc).Take(MostInstruments))
            {
                string? reason = other && block.Type == "plugin-instrument" ? "Plugin of another project: open that song to play it" : why?.Invoke(block, place.Root);
                list.Add(new SetInstrument(block.Name, block.Type, reason));
            }

            return new SetLoad(new SoundSet(Path.GetFullPath(full), place.Root, text, doc, parse, list, other), null);
        }
#pragma warning disable CA1031 // one song that cannot be read is a grey row, never a stop
        catch (Exception ex)
#pragma warning restore CA1031
        {
            return new SetLoad(null, ex is IOException or UnauthorizedAccessException ? "Cannot be read" : "Cannot be opened");
        }
    }

    /// <summary>Whether two folders are the same one.</summary>
    /// <param name="a">One path.</param>
    /// <param name="b">The other.</param>
    /// <returns>True when they are.</returns>
    public static bool SamePath(string a, string b)
    {
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
        try
        {
            return string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    /// <summary>The rows of the list: last used, favourites, open songs, and the other songs of the project. The song that is open for playing is no set.</summary>
    /// <param name="last">What was used last: the song and the instrument.</param>
    /// <param name="favourites">The favourite songs.</param>
    /// <param name="open">The songs that are open.</param>
    /// <param name="project">The songs of the project.</param>
    /// <param name="own">The song the keys play in, or null.</param>
    /// <param name="exists">Tells whether a file is there.</param>
    /// <returns>The rows; a song is in a group once.</returns>
    public static IReadOnlyList<SetEntry> Rows(
        IEnumerable<(string Path, string Block)> last, IEnumerable<string> favourites, IEnumerable<string> open, IEnumerable<string> project, string? own, Func<string, bool> exists)
    {
        ArgumentNullException.ThrowIfNull(exists);
        List<SetEntry> rows = [];
        foreach ((string path, string block) in (last ?? []).Take(MostLast)) rows.Add(new SetEntry(path, GroupLast, block, !exists(path)));
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        foreach (string path in (favourites ?? []).Take(MostFavourites)) if (seen.Add(path)) rows.Add(new SetEntry(path, GroupFavourites, null, !exists(path)));
        seen.Clear();
        if (own is not null) seen.Add(own);
        foreach (string path in open ?? []) if (seen.Add(path)) rows.Add(new SetEntry(path, GroupOpen));
        foreach (string path in (project ?? []).Take(MostSongs)) if (seen.Add(path)) rows.Add(new SetEntry(path, GroupProject));
        return rows;
    }

    /// <summary>The rows that fit a search: every word of it is in the name of the song, or in the name or the type of one of its instruments.</summary>
    /// <param name="rows">The rows.</param>
    /// <param name="query">What was typed; nothing keeps every row.</param>
    /// <param name="instrumentsOf">The instruments of a song that are known, or null for a song that was not read yet.</param>
    /// <returns>The rows.</returns>
    public static IReadOnlyList<SetEntry> Search(IReadOnlyList<SetEntry> rows, string? query, Func<string, IReadOnlyList<SetInstrument>?> instrumentsOf)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(instrumentsOf);
        string[] words = (query ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0) return rows;
        return [.. rows.Where(r => words.All(w => Fits(r, w, instrumentsOf(r.Path))))];
    }

    private static bool Fits(SetEntry row, string word, IReadOnlyList<SetInstrument>? instruments) =>
        row.Name.Contains(word, StringComparison.OrdinalIgnoreCase) || (row.Block?.Contains(word, StringComparison.OrdinalIgnoreCase) ?? false)
        || (instruments?.Any(i => i.Name.Contains(word, StringComparison.OrdinalIgnoreCase) || i.Type.Contains(word, StringComparison.OrdinalIgnoreCase)) ?? false);
}

/// <summary>
/// What is known of the instruments of the songs in the list, so a search can find an instrument or a type. Filled off the window's thread, a limited number of songs a time;
/// a song that changed on the disk is read again.
/// </summary>
public sealed class SetIndex
{
    /// <summary>The most songs that are read for the index in one go.</summary>
    public const int MostRead = 100;

    private readonly Dictionary<string, (long Stamp, IReadOnlyList<SetInstrument> Instruments)> known = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The instruments of a song that were read, or null when it was not read.</summary>
    /// <param name="path">The full path.</param>
    /// <returns>The instruments.</returns>
    public IReadOnlyList<SetInstrument>? Get(string path)
    {
        lock (known) return known.TryGetValue(path, out (long Stamp, IReadOnlyList<SetInstrument> Instruments) one) ? one.Instruments : null;
    }

    /// <summary>Reads the songs that are not known (or changed), one after the other. Any thread but the window's.</summary>
    /// <param name="paths">The songs.</param>
    /// <param name="ownRoot">The folder of the project that is open.</param>
    /// <param name="parse">Reads a text.</param>
    /// <param name="token">Stops it.</param>
    /// <param name="one">Called after each song that was read.</param>
    /// <returns>How many songs were read.</returns>
    public int Fill(IEnumerable<string> paths, string ownRoot, Func<string, AmpleDocument> parse, CancellationToken token, Action? one = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        int read = 0;
        foreach (string path in paths)
        {
            if (token.IsCancellationRequested || read >= MostRead) break;
            long stamp = StampOf(path);
            lock (known)
            {
                if (known.TryGetValue(path, out (long Stamp, IReadOnlyList<SetInstrument> Instruments) was) && was.Stamp == stamp) continue;
            }

            SetLoad loaded = SoundSets.Load(path, ownRoot, parse);
            lock (known) known[path] = (stamp, loaded.Set?.Instruments ?? []);
            read++;
            one?.Invoke();
        }

        return read;
    }

    private static long StampOf(string path)
    {
        try
        {
            FileInfo info = new(path);
            return info.Exists ? info.Length ^ info.LastWriteTimeUtc.Ticks : 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return 0;
        }
    }
}
