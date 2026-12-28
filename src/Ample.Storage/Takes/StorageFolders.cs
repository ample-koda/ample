using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.Projects;

namespace Ample.Storage.Takes;

/// <summary>What the person decided, on this computer, about a folder outside the project that the project names.</summary>
public enum StorageFolderUse
{
    /// <summary>Nobody decided yet: the folder is not read and not written.</summary>
    Pending,

    /// <summary>The folder may be used as the project names it.</summary>
    Accept,

    /// <summary>Another folder of this computer is used in its place.</summary>
    Replace,

    /// <summary>The folder is not used: take data stays inside the project, and a clean-up archives nothing.</summary>
    Project,
}

/// <summary>A folder outside the project that its <c>.ample/storage.json</c> names.</summary>
/// <param name="Path">The folder as the project writes it.</param>
/// <param name="For">What it is for: <c>takes</c>, <c>archive</c>, <c>extra</c> (more room for takes), <c>moving</c> (a move that did not finish),
/// <see cref="StorageFolders.Own"/> (a link in the place of <c>.ample</c> or of something in it).</param>
/// <param name="Use">What the person decided.</param>
/// <param name="Target">The folder that is really used (accepted or replaced), or null.</param>
/// <param name="Network">Whether it is on another computer. It is never looked at before the person accepts it: Windows signs in there by looking.</param>
/// <param name="Exists">Whether the folder is on this computer; null for a network folder, which is not looked at.</param>
/// <param name="Refused">Why it can never be accepted as it is, or null.</param>
/// <param name="Leads">Where it really is when a link is on the way, or null. A link is read and not followed.</param>
public sealed record StorageFolder(
    string Path, IReadOnlyList<string> For, StorageFolderUse Use, string? Target, bool Network, bool? Exists, string? Refused, string? Leads = null)
{
    /// <summary>Gets <see cref="Leads"/> as it is shown to a person.</summary>
    public string? LeadsShown => Leads is null ? null : StorageFolders.Shown(Leads);

    /// <summary>Gets the path as it is shown to a person: characters that hide or reorder text are visible as <c>?</c>.</summary>
    public string Shown => StorageFolders.Shown(Path);
}

/// <summary>A decision about one folder.</summary>
/// <param name="Path">The folder as the project writes it.</param>
/// <param name="Use">The decision (not <see cref="StorageFolderUse.Pending"/>).</param>
/// <param name="Target">With <see cref="StorageFolderUse.Replace"/>: the folder to use.</param>
public sealed record StorageFolderChoice(string Path, StorageFolderUse Use, string? Target = null);

/// <summary>
/// The folders outside a project that its storage options name (security finding SA-05). A project can come from someone else, so such a folder counts only
/// after the person decided on this computer: use it, use another folder in its place, or keep everything inside the project. Until then AMPLE does not read, write
/// or even look there. The decisions are kept in the AMPLE folder of the user, never in a project.
/// </summary>
public static class StorageFolders
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private static readonly Lock Gate = new();
    private static readonly ConcurrentDictionary<string, (Stamp Stamp, Dictionary<string, Decision> Decisions)> Kept = new(StringComparer.Ordinal);
    private static int writes;   // two writes within one tick of the file clock have the same time

    private readonly record struct Stamp(DateTime Written, long Size, int Writes);

    private static readonly ConcurrentDictionary<string, Dictionary<string, Dictionary<string, Decision>>> Known = new(StringComparer.Ordinal);   // never changed once in here

    internal sealed record Decision(StorageFolderUse Use, string? Target);

    private static StringComparer PathOrder => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>Gets the file that holds the decisions of this computer.</summary>
    /// <remarks>AMPLE_STORAGE_FOLDERS names another file, for a test run.</remarks>
    public static string DefaultStore => Environment.GetEnvironmentVariable("AMPLE_STORAGE_FOLDERS") is { Length: > 0 } other
        ? Path.GetFullPath(other)
        : Path.Combine(AmpleHome.DefaultPath(), "accepted-storage-folders.json");

    /// <summary>The folders outside the project that it names, with what was decided about each.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <returns>The folders; empty when everything stays inside the project.</returns>
    public static IReadOnlyList<StorageFolder> List(string projectRoot)
    {
        Dictionary<string, Decision> decisions = Read(projectRoot);
        List<StorageFolder> folders = [];
        foreach (IGrouping<string, (string Path, string For)> g in Outside(projectRoot, decisions).GroupBy(x => x.Path, PathOrder))
        {
            Decision? made = Made(decisions, projectRoot, g.Key);
            string? end = EndOf(projectRoot, g.Key);
            bool network = IsNetwork(g.Key) || (end is not null && IsNetwork(end));
            bool? exists = network ? null : end is not null && Directory.Exists(end);
            string? leads = end is not null && !PathOrder.Equals(end, Path.TrimEndingDirectorySeparator(Full(projectRoot, g.Key))) ? end : null;
            folders.Add(new StorageFolder(
                g.Key, [.. g.Select(x => x.For).Distinct()], made?.Use ?? StorageFolderUse.Pending, made?.Target, network, exists, Refusal(projectRoot, g.Key), leads));
        }

        return folders;
    }

    /// <summary>Whether the project names a folder outside it that nobody decided about on this computer. Looks at no such folder.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <returns>True when a question is open.</returns>
    public static bool HasPending(string projectRoot)
    {
        Dictionary<string, Decision> decisions = Read(projectRoot);
        List<(string Path, string For)> outside = Outside(projectRoot, decisions);
        return outside.Any(x => Made(decisions, projectRoot, x.Path) is null);
    }

    /// <summary>
    /// Refuses an act that removes or moves take data while a folder is undecided: takes that lie there look lost, and an archive folder that does not
    /// count yet would turn "archive" into "delete".
    /// </summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <exception cref="AmpleException">AMP5613 when a question is open.</exception>
    public static void EnsureDecided(string projectRoot)
    {
        if (!HasPending(projectRoot)) return;
        throw new AmpleException("AMP5613", "This project names folders outside it for its takes, and nobody decided about them on this computer yet. "
            + "Nothing was moved or removed. Decide in the Studio (Storage), or with: ample storage folders");
    }

    /// <summary>
    /// Refuses a project whose own <c>.ample</c>, or a folder or the database in it, is a link that leads out of the project, until the person said yes to that place
    /// on this computer (security finding 185): a received project would else let AMPLE read and write wherever the link leads. Called before anything there is read or made.
    /// </summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="deep">Also the folders in <c>data</c>, <c>takes</c> and <c>blackbox</c>; false for a caller that comes by for every read.</param>
    /// <exception cref="AmpleException">AMP5613 with the link, where it leads and what to do.</exception>
    public static void EnsureOwn(string projectRoot, bool deep = true)
    {
        if (OwnLinks(projectRoot, null, deep).FirstOrDefault() is null) return;   // almost every project: no link, and no decision to read
        Dictionary<string, Decision> decisions = Read(projectRoot);
        foreach (string link in OwnLinks(projectRoot, decisions, deep))
        {
            if (IsAccepted(decisions, projectRoot, link)) continue;
            string where = EndOf(projectRoot, link) is { } end ? "a link to " + Shown(end) : "a link that cannot be followed";
            throw new AmpleException("AMP5613", $"{Shown(link)} of this project is {where}, and nobody accepted that place on this computer. Nothing was read or written there. "
                + $"Did you make the link yourself? Then run: ample storage folders --project \"{Shown(Path.GetFullPath(projectRoot))}\" --accept {Shown(link)} "
                + "Otherwise remove the link: the project came with it.");
        }
    }

    /// <summary>Whether <see cref="EnsureOwn"/> would refuse the project now.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <returns>True when a link of the project waits for an answer.</returns>
    public static bool HasOwnToAccept(string projectRoot)
    {
        Dictionary<string, Decision> decisions = Read(projectRoot);
        return OwnLinks(projectRoot, decisions, deep: true).Any(l => !IsAccepted(decisions, projectRoot, l));
    }

    /// <summary>Keeps the decisions of the person about folders the project names. All are checked before the first is kept.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="choices">The decisions.</param>
    /// <exception cref="AmpleException">AMP5613 when the project does not name a folder (any more), AMP5603 when a folder cannot be used.</exception>
    public static void Decide(string projectRoot, IReadOnlyList<StorageFolderChoice> choices)
    {
        ArgumentNullException.ThrowIfNull(choices);
        List<(string Path, string For)> outside = Outside(projectRoot, Read(projectRoot));
        HashSet<string> named = new(outside.Select(x => x.Path), PathOrder), own = new(outside.Where(x => x.For == Own).Select(x => x.Path), PathOrder);
        Dictionary<string, Decision> made = new(PathOrder);
        foreach (StorageFolderChoice choice in choices)
        {
            if (!named.Contains(choice.Path))
            {
                throw new AmpleException("AMP5613", $"The project does not name the folder {Shown(choice.Path)} (any more): read the folders again.");
            }

            if (own.Contains(choice.Path) && choice.Use == StorageFolderUse.Replace)
            {
                throw new AmpleException("AMP5603", $"{Shown(choice.Path)} is a link of the project itself: use it, or remove the link. Nothing was changed.");
            }

            made[choice.Path] = Checked(projectRoot, choice);
        }

        foreach (Decision d in made.Values.Where(d => d.Use == StorageFolderUse.Replace)) Create(d.Target!);
        Write(projectRoot, made);
    }

    /// <summary>
    /// Counts the folders that new settings add as decided: the person set them here, on this computer. A folder the project already named
    /// is no part of it, so saving another option never accepts it, also when the text comes back a little different (<see cref="IsSame"/>): then what was
    /// decided goes along, and an open question stays open.
    /// </summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="before">The settings in the project now.</param>
    /// <param name="after">The settings that are about to be written.</param>
    internal static void AcceptNew(string projectRoot, StorageSettings before, StorageSettings after)
    {
        HashSet<string> known = new(Named(before).Select(x => x.Path), PathOrder);
        Dictionary<string, Decision> decided = Read(projectRoot), made = new(PathOrder);
        foreach ((string path, _) in Named(after).Where(x => !known.Contains(x.Path) && IsOutside(projectRoot, x.Path)))
        {
            if (known.FirstOrDefault(k => IsSame(k, path)) is { } old)
            {
                if (Made(decided, projectRoot, old) is { } d) made[path] = d;
                continue;
            }

            made[path] = Checked(projectRoot, new StorageFolderChoice(path, StorageFolderUse.Accept));
        }

        if (made.Count > 0) Write(projectRoot, made);
    }

    /// <summary>
    /// Whether two texts name one folder but for what a text field or a page changes on the way: space, line breaks and hidden characters at the ends, a
    /// slash at the end, and on Windows the kind of slash and the case. Looks at the text only.
    /// </summary>
    /// <param name="a">A path, or null.</param>
    /// <param name="b">Another path, or null.</param>
    /// <returns>True when they are one folder.</returns>
    public static bool IsSame(string? a, string? b) => PathOrder.Equals(Bare(a), Bare(b));

    private static string Bare(string? path)
    {
        string text = path ?? string.Empty;
        int from = 0, to = text.Length;
        while (from < to && Hidden(text[from])) from++;
        while (to > from && (Hidden(text[to - 1]) || (to - from > 1 && (text[to - 1] == '/' || (text[to - 1] == '\\' && OperatingSystem.IsWindows()))))) to--;
        text = text[from..to];
        return OperatingSystem.IsWindows() ? text.Replace('/', '\\') : text;

        static bool Hidden(char c) =>
            char.IsWhiteSpace(c) || char.IsControl(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format;
    }

    /// <summary>Accepts one folder that the person named in this act (a move, an option), also when it was decided otherwise before.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="folder">The folder, or null for none.</param>
    public static void AcceptNamed(string projectRoot, string? folder)
    {
        if (string.IsNullOrEmpty(folder) || !IsOutside(projectRoot, folder)) return;
        Write(projectRoot, new Dictionary<string, Decision>(PathOrder) { [folder] = Checked(projectRoot, new StorageFolderChoice(folder, StorageFolderUse.Accept)) });
    }

    /// <summary>The settings that count on this computer: a folder nobody decided about is left out, a replaced one is the folder of the person.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="raw">The settings as the project has them.</param>
    /// <returns>The settings to use.</returns>
    internal static StorageSettings Apply(string projectRoot, StorageSettings raw)
    {
        if (raw.DataPath is null && raw.ArchivePath is null && raw.MovingFrom.Count == 0 && raw.ExtraRoots.Count == 0) return raw;
        string store = DefaultStore, key = store + "|" + Key(projectRoot);
        FileInfo file = new(store);
        Stamp stamp = file.Exists ? new(file.LastWriteTimeUtc, file.Length, Volatile.Read(ref writes)) : new(default, 0, Volatile.Read(ref writes));
        // only the file is remembered, never the outcome: a folder can become a link at any moment, and then the answer about it holds no more
        Dictionary<string, Decision> decisions;
        if (Kept.TryGetValue(key, out var hit) && hit.Stamp == stamp)
        {
            decisions = hit.Decisions;
        }
        else
        {
            decisions = Read(store, projectRoot, out bool read);
            if (read) Kept[key] = (stamp, decisions);   // never changed once in here
        }

        string? Used(string? path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            if (!IsOutside(projectRoot, path)) return Full(projectRoot, path);
            return Made(decisions, projectRoot, path) is { Use: StorageFolderUse.Accept or StorageFolderUse.Replace } d ? d.Target : null;
        }

        return raw with
        {
            DataPath = Used(raw.DataPath),
            ArchivePath = Used(raw.ArchivePath),
            MovingFrom = [.. raw.MovingFrom.Select(Used).OfType<string>()],
            ExtraRoots = [.. raw.ExtraRoots.Select(r => (Folder: Used(r.Path), r.CapGb)).Where(x => x.Folder is not null).Select(x => new DataRoot(x.Folder!, x.CapGb))],
        };
    }

    /// <summary>Whether a path names another computer (<c>\\server\share</c>), or can do so: every device spelling (<c>\\?\</c>, <c>\??\</c>) counts.</summary>
    /// <param name="path">The path.</param>
    /// <returns>True for a path that begins with two slashes of either kind, or with a device spelling.</returns>
    public static bool IsNetwork(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return SystemFolders.IsDevice(path) || (path.Length > 1 && path[0] is '\\' or '/' && path[1] is '\\' or '/');
    }

    /// <summary>Whether a path is of another kind of computer: a drive letter on Linux or macOS, a path without a drive on Windows.</summary>
    /// <param name="path">The path.</param>
    /// <returns>True when it cannot mean a folder here.</returns>
    public static bool IsForeign(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return OperatingSystem.IsWindows()
            ? Path.IsPathRooted(path) && !Path.IsPathFullyQualified(path)
            : (path.Length > 1 && char.IsAsciiLetter(path[0]) && path[1] == ':') || path.StartsWith(@"\\", StringComparison.Ordinal);
    }

    private static IEnumerable<(string Path, string For)> Named(StorageSettings s)
    {
        if (s.DataPath is { Length: > 0 } data) yield return (data, "takes");
        if (s.ArchivePath is { Length: > 0 } archive) yield return (archive, "archive");
        foreach (DataRoot extra in s.ExtraRoots) yield return (extra.Path, "extra");
        foreach (string from in s.MovingFrom) yield return (from, "moving");
    }

    /// <summary>What a <see cref="StorageFolder"/> is for when it is a link in the place of <c>.ample</c> or of something in it.</summary>
    public const string Own = "own";

    private static readonly string[] OwnDatabase = ["history.db", "history.db-wal", "history.db-shm"];
    private static readonly string[] OwnDeep = ["data", "takes", "blackbox"];

    // every place outside the project that it leads to: its own links first. While .ample itself waits for an answer its options are not read, for they lie behind the link
    private static List<(string Path, string For)> Outside(string projectRoot, Dictionary<string, Decision> decisions)
    {
        List<(string Path, string For)> found = [.. OwnLinks(projectRoot, decisions, deep: true).Select(l => (l, Own))];
        if (found.Any(x => x.Path == ProjectLayout.AmpleFolder && !IsAccepted(decisions, projectRoot, x.Path))) return found;
        HashSet<string> own = new(found.Select(x => Full(projectRoot, x.Path)), PathOrder);
        found.AddRange(Named(StorageSettings.LoadProject(projectRoot)).Where(x => IsOutside(projectRoot, x.Path) && !(OwnPath(projectRoot, x.Path) is { } full && own.Contains(full))));
        return found;
    }

    private static string? OwnPath(string projectRoot, string path) => IsNetwork(path) || IsForeign(path) || path.Contains('\0') ? null : Path.TrimEndingDirectorySeparator(Full(projectRoot, path));

    private static bool IsAccepted(Dictionary<string, Decision> decisions, string projectRoot, string link) =>
        Made(decisions, projectRoot, link) is { Use: StorageFolderUse.Accept };

    // .ample, what lies in it and the folders of its large folders, as far as they are links that lead out of the project (and out of an accepted .ample). A link is read, never followed:
    // what is behind one is only looked at when it was accepted (no decisions: it is not)
    private static IEnumerable<string> OwnLinks(string projectRoot, Dictionary<string, Decision>? decisions, bool deep)
    {
        string root = Path.GetFullPath(projectRoot), folder = Path.Combine(root, ProjectLayout.AmpleFolder);
        List<string> homes = [ProjectPath.Physical(root)];
        bool LeadsOut(string link) => EndOf(root, link) is not { } end || !homes.Any(h => PathOrder.Equals(h, end) || ProjectPath.IsInside(h, end));
        if (new DirectoryInfo(folder).LinkTarget is not null && LeadsOut(ProjectLayout.AmpleFolder))
        {
            yield return ProjectLayout.AmpleFolder;
            if (decisions is null || !IsAccepted(decisions, projectRoot, ProjectLayout.AmpleFolder)) yield break;
            homes.Add(EndOf(root, ProjectLayout.AmpleFolder)!);
        }

        if (!Directory.Exists(folder)) yield break;
        foreach (FileSystemInfo entry in Entries(folder))
        {
            string name = ProjectLayout.AmpleFolder + "/" + entry.Name;
            if (entry.LinkTarget is not null)
            {
                // a small file is replaced or refused where it is written (PrivateFile); the database is opened by SQLite, which follows a link
                bool watched = entry.Attributes.HasFlag(FileAttributes.Directory) || OwnDatabase.Contains(entry.Name, StringComparer.OrdinalIgnoreCase) || IsFolder(root, name);
                if (watched && LeadsOut(name)) yield return name;
                continue;   // what is behind a link belongs to the place that was accepted
            }

            if (!deep || !OwnDeep.Contains(entry.Name, StringComparer.OrdinalIgnoreCase)) continue;
            foreach (FileSystemInfo inner in Entries(entry.FullName).Where(e => e.LinkTarget is not null && LeadsOut(name + "/" + e.Name))) yield return name + "/" + inner.Name;
        }
    }

    // a link whose end says nothing about its kind (a folder that is not there yet, another computer): only a file that is really there is a file
    private static bool IsFolder(string root, string link) => EndOf(root, link) is not { } end || IsNetwork(end) || !File.Exists(end);

    private static IEnumerable<FileSystemInfo> Entries(string folder)
    {
        try
        {
            return [.. new DirectoryInfo(folder).EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = FileAttributes.None, IgnoreInaccessible = true })];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];   // a folder that cannot be read cannot be opened as a project either
        }
    }

    // text first: a network path is never handed to the file system
    private static bool IsOutside(string projectRoot, string path)
    {
        if (IsNetwork(path) || IsForeign(path)) return true;
        try
        {
            string root = Path.GetFullPath(projectRoot), full = Path.GetFullPath(path, root);
            if (!ProjectPath.IsInside(root, full)) return true;
            string relative = Path.GetRelativePath(root, full);
            if (relative == Path.Combine(ProjectLayout.AmpleFolder, "data")) return false;   // the project's own take folder, used whatever the options say
            if (EndOf(projectRoot, path) is not { } end || !ProjectPath.IsInside(ProjectPath.Physical(root), end)) return true;   // first: this follows nothing
            if (relative != ".") ProjectPath.Resolve(new PhysicalFileSystem(), root, relative);   // a link inside the project that leads out of it
            return false;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException or AmpleException)
        {
            return true;
        }
    }

    private static string Full(string projectRoot, string path) => Path.GetFullPath(path, Path.GetFullPath(projectRoot));

    // the decision about a folder. A yes holds for the place the person saw, and so does a folder given in its place: when a link leads somewhere else now, nobody
    // decided about that
    private static Decision? Made(Dictionary<string, Decision> decisions, string projectRoot, string path) => decisions.GetValueOrDefault(path) switch
    {
        { Use: StorageFolderUse.Accept } d => d.Target is not null && PathOrder.Equals(d.Target, EndOf(projectRoot, path)) ? d : null,
        { Use: StorageFolderUse.Replace } d => d.Target is not null && PathOrder.Equals(d.Target, EndOf(projectRoot, d.Target)) ? d : null,
        var other => other,
    };

    /// <summary>
    /// Where a folder really is, or null when that cannot be told (a path of another kind of computer, a loop of links). Each link on the way is read, never
    /// opened: <see cref="ProjectPath.Physical"/> looks at every part, and looking at a share signs in there. A link to another computer ends the walk.
    /// </summary>
    private static string? EndOf(string projectRoot, string path)
    {
        if (SystemFolders.IsDevice(path)) return path;
        if (IsForeign(path) || path.Contains('\0')) return null;
        try
        {
            string full = Path.TrimEndingDirectorySeparator(Full(projectRoot, path));
            if (IsNetwork(path)) return full;
            string start = Path.GetPathRoot(full) ?? string.Empty, current = start;
            List<string> parts = [.. Parts(full[start.Length..])];
            for (int links = 0; parts.Count > 0;)
            {
                string next = Path.Combine(current, Path.GetFileName(parts[0]));   // a single name, never a path
                parts.RemoveAt(0);
                string? target = new DirectoryInfo(next).LinkTarget ?? new FileInfo(next).LinkTarget;
                if (target is null)
                {
                    current = next;
                    continue;
                }

                if (++links > 40) return null;
                string to = SystemFolders.IsDevice(target) ? target : Path.GetFullPath(target, current), root = Path.GetPathRoot(to) ?? string.Empty;
                if (IsNetwork(to) && !PathOrder.Equals(root, start)) return Path.TrimEndingDirectorySeparator(Path.Combine([to, .. parts.Select(p => Path.GetFileName(p))]));
                parts.InsertRange(0, Parts(to[root.Length..]));
                current = root;
            }

            return Path.TrimEndingDirectorySeparator(current);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    private static string[] Parts(string path) =>
        path.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);

    private static string? Refusal(string projectRoot, string path)
    {
        if (SystemFolders.IsDevice(path)) return SystemFolders.Refusal(path);
        if (IsForeign(path)) return "is a path of another kind of computer";
        if (path.Any(char.IsControl)) return "has characters that are not allowed";
        try
        {
            string full = Full(projectRoot, path);
            if (ProjectPath.IsInside(Path.Combine(Path.GetFullPath(projectRoot), ProjectLayout.AmpleFolder), full) && EndOf(projectRoot, path) is { } own && !PathOrder.Equals(own, full))
            {
                // a link of the project itself: it may lead to the .ample of another copy of the project, as somebody makes it for a second worktree
                return IsShare(own) || SystemFolders.Refusal(own) is not { } bad ? null : $"leads through a link to {Shown(own)}, which {bad}";
            }

            if (RefusalOf(full) is { } why) return why;
            if (EndOf(projectRoot, path) is not { } end) return "leads through links that cannot be followed";
            return RefusalOf(end) is { } there ? $"leads through a link to {Shown(end)}, which {there}" : null;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException)
        {
            return "is not a path";
        }
    }

    private static string? RefusalOf(string full) =>
        ProjectPath.IsPrivate(full.Replace('\\', '/').TrimStart('/'), anyDepth: true) ? "is in a private .ample folder"
        : IsShare(full) ? null
        : SystemFolders.Refusal(full);

    /// <summary>
    /// Whether a path is a whole share of another computer. Windows calls that the root of a drive. The shares that are a whole drive (C$) or its Windows
    /// folder (ADMIN$) do not count as one.
    /// </summary>
    private static bool IsShare(string full) =>
        OperatingSystem.IsWindows() && ShareOf(full) is [_, { } share]
        && !share.Equals("ADMIN$", StringComparison.OrdinalIgnoreCase) && !(share.Length == 2 && char.IsAsciiLetter(share[0]) && share[1] == '$');

    // the parts after the slashes of a network path, or null for another path
    private static string[]? ShareOf(string full)
    {
        string text = full.Replace('/', '\\');
        return text.StartsWith(@"\\", StringComparison.Ordinal) && text.Length > 2 && text[2] is not ('?' or '.')
            ? text[2..].Split('\\', StringSplitOptions.RemoveEmptyEntries)
            : null;
    }

    private static Decision Checked(string projectRoot, StorageFolderChoice choice)
    {
        switch (choice.Use)
        {
            case StorageFolderUse.Project:
                return new Decision(StorageFolderUse.Project, null);
            case StorageFolderUse.Accept:
                Refuse(projectRoot, choice.Path);
                return new Decision(StorageFolderUse.Accept, EndOf(projectRoot, choice.Path));   // the place itself, so a link that changes later changes nothing
            case StorageFolderUse.Replace:
                string target = choice.Target?.Trim() ?? string.Empty;
                if (!Path.IsPathFullyQualified(target)) throw new AmpleException("AMP5603", $"Give the whole path of the folder to use in place of {Shown(choice.Path)}.");
                Refuse(projectRoot, target);
                return new Decision(StorageFolderUse.Replace, EndOf(projectRoot, target));
            default:
                throw new AmpleException("AMP5613", $"Say what to do with the folder {Shown(choice.Path)}.");
        }
    }

    private static void Refuse(string projectRoot, string path)
    {
        if (Refusal(projectRoot, path) is { } why) throw new AmpleException("AMP5603", $"The folder {Shown(path)} {why}. Nothing was changed.");
    }

    private static void Create(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new AmpleException("AMP5603", $"The folder {Shown(folder)} cannot be used: {ex.Message}");
        }
    }

    /// <summary>A path of a project as a person may read it: no control or direction characters, so it cannot look like another path or fake a line.</summary>
    /// <param name="path">The path.</param>
    /// <returns>The text, at most 300 characters.</returns>
    public static string Shown(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return new([.. path.Select(c => char.IsControl(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format ? '?' : c).Take(300)]);
    }

    private static string Key(string projectRoot)
    {
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(projectRoot));
        return OperatingSystem.IsWindows() ? full.ToUpperInvariant() : full;
    }

    private static Dictionary<string, Decision> Read(string projectRoot) => Read(DefaultStore, projectRoot, out _);

    /// <summary>The decisions of one project. When another program holds the file: what was known last, else nothing, and then nothing is accepted.</summary>
    /// <param name="store">The file with the decisions.</param>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="read">Whether the file was read; what comes from a file that is held must not be kept.</param>
    /// <returns>The decisions.</returns>
    internal static Dictionary<string, Decision> Read(string store, string projectRoot, out bool read)
    {
        Dictionary<string, Dictionary<string, Decision>> all;
        try
        {
            Known[store] = all = ReadAll(store);
            read = true;
        }
        catch (JsonException)
        {
            all = [];   // a damaged store accepts nothing
            read = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            all = Known.GetValueOrDefault(store) ?? [];
            read = false;
        }

        return all.GetValueOrDefault(Key(projectRoot)) is { } own ? new Dictionary<string, Decision>(own, PathOrder) : new(PathOrder);
    }

    // a store that is damaged or cannot be opened throws, for it is not empty
    private static Dictionary<string, Dictionary<string, Decision>> ReadAll(string store)
    {
        if (!File.Exists(store)) return [];
        return JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, Decision>>>(AtomicFile.ReadShared(store), Options) ?? [];
    }

    private static void Write(string projectRoot, Dictionary<string, Decision> made) => Write(DefaultStore, projectRoot, made);

    /// <summary>Adds decisions of one project to the file. Fails when the file is held or damaged: writing without having read it would drop those of every other project.</summary>
    /// <param name="store">The file with the decisions.</param>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="made">The new decisions.</param>
    internal static void Write(string store, string projectRoot, Dictionary<string, Decision> made)
    {
        lock (Gate)
        {
            Dictionary<string, Dictionary<string, Decision>> all;
            try
            {
                all = ReadAll(store);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new AmpleException("AMP5613", "The decisions about folders on this computer are in use by another program. Nothing was changed. Try again.", ex);
            }
            catch (JsonException ex)
            {
                throw new AmpleException("AMP5613", $"The file with the decisions about folders on this computer is damaged. Nothing was changed. Repair or remove {store}.", ex);
            }

            Dictionary<string, Decision> own = new(all.GetValueOrDefault(Key(projectRoot)) ?? [], PathOrder);
            foreach ((string path, Decision d) in made) own[path] = d;
            all[Key(projectRoot)] = own;
            Directory.CreateDirectory(Path.GetDirectoryName(store)!);
            AtomicFile.ReplaceText(store, JsonSerializer.Serialize(all, Options) + "\n");
            Known[store] = all;
            Interlocked.Increment(ref writes);
        }
    }
}
