using System.IO;
using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Engine.Tracker;
using Ample.Language;

namespace Ample.Serendipity.Tracker;

/// <summary>Makes the hosts of the tracker editor: a tracker file that is open as text, a module file, and a block of a song.</summary>
public static class TrackerHosts
{
    /// <summary>The host of an open <c>.ampletracker</c>.</summary>
    /// <param name="session">The project.</param>
    /// <param name="path">The path in the project.</param>
    /// <param name="text">The text that is open.</param>
    /// <param name="write">Puts a text in as one step of Undo, with what was done.</param>
    /// <param name="undo">Takes a step back.</param>
    /// <param name="redo">Does it again.</param>
    /// <param name="source">Shows the text at a line (0-based).</param>
    /// <returns>The host.</returns>
    public static TrackerHost OfFile(StudioSession session, string path, Func<string> text, Action<string, string> write, Action undo, Action redo, Action<int> source)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(write);
        string root = session.ProjectRoot;
        return new TrackerHost
        {
            Name = Path.GetFileName(path),
            ProjectRoot = root,
            Path = path,
            Spec = session.Spec,
            Koda = (about, question, changes) => session.AskKoda?.Invoke(about, question, changes),
            Text = text,
            Read = (now, token) => TrackerDocument.OfFile(now, path, Files(root), token),
            Write = (before, after, done) =>
            {
                if (!string.Equals(text(), before, StringComparison.Ordinal)) return false;
                write(after, done);
                return true;
            },
            Refused = () => session.ReadOnly ? StudioSession.LookOnlyRefusal : null,
            Undo = undo,
            Redo = redo,
            Node = _ => FileNode(session, path),
            ShowSource = source,
            Songs = SongsOf(session, () => [.. ProjectSongs(root)], async song => await File.ReadAllTextAsync(ProjectPathRules.Resolve(root, song))),
        };
    }

    /// <summary>The host of a module file: it is looked at and played, never written.</summary>
    /// <param name="session">The project.</param>
    /// <param name="path">The path in the project.</param>
    /// <param name="editable">Makes a text of it; null when that cannot be done from here.</param>
    /// <param name="outside">The bytes of a file that is not in the project, or null: then it is read from the project.</param>
    /// <returns>The host.</returns>
    public static TrackerHost OfModule(StudioSession session, string path, Func<Task>? editable, byte[]? outside = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        string root = session.ProjectRoot;
        BuildFiles files = outside is null ? Files(root) : BuildFiles.None with { ReadBytes = asked => asked == path ? outside : null };
        return new TrackerHost
        {
            Name = Path.GetFileName(path),
            ProjectRoot = root,
            Path = path,
            Spec = session.Spec,
            Koda = (about, question, changes) => session.AskKoda?.Invoke(about, question, changes),
            Text = () => string.Empty,
            Read = (_, token) => TrackerDocument.OfModule(path, files, token),
            Node = _ => FileNode(session, path),
            MakeEditable = editable,
        };
    }

    /// <summary>The host of a tracker block of a song: its <c>source</c>, or the file that it plays.</summary>
    /// <param name="song">The song.</param>
    /// <param name="block">The block.</param>
    /// <param name="play">Plays the song.</param>
    /// <returns>The host.</returns>
    public static TrackerHost OfBlock(SongDocument song, string block, Action play)
    {
        ArgumentNullException.ThrowIfNull(song);
        StudioSession session = song.Session;
        string root = session.ProjectRoot;
        BlockNode? Node(string text)
        {
            AmpleDocument doc = AmpleVersions.ForBuild(session.Parse(text));
            return doc.Blocks.FirstOrDefault(b => b.Name == block && b.Type == "tracker");
        }

        return new TrackerHost
        {
            Name = block,
            ProjectRoot = root,
            Path = session.RelativePath(song.Path),
            Block = block,
            Spec = session.Spec,
            Koda = (about, question, changes) => session.AskKoda?.Invoke(about, question, changes),
            Text = () => song.Text,
            Read = (text, token) =>
            {
                if (Node(text) is not { } node) return null;
                BuildFiles files = Files(root);
                if (TrackerDocument.OfBlock(text, node, files, token) is { } inside) return inside;
                string file = FileOf(node);
                return file.Length == 0 ? null : TrackerDocument.OfModule(file, files, token, text);
            },
            Write = (before, after, done) => song.WriteTracker(before, after, done),
            Refused = () => song.IsReadOnly ? StudioSession.LookOnlyRefusal : null,
            Undo = song.Undo,
            Redo = song.Redo,
            Node = Node,
            MakeEditable = () => song.MakeTrackerEditableAsync(block, inline: false),
            PlayInSong = play,
            SetBlock = (values, done) => song.SetParameters(block, values, done),
            ShowSource = line => song.GoToLine(line + 1, 1),
            Song = new TrackerSongActions(session.Parse, session.Spec),
            Songs = SongsOf(session, () => [session.RelativePath(song.Path)], _ => Task.FromResult(song.Text)),
        };
    }

    private static TrackerSongs SongsOf(StudioSession session, Func<IReadOnlyList<string>> names, Func<string, Task<string>> text) =>
        new(names, text, session.ParseForPlay, new TrackerSoundOfSong(session.ParseForPlay, session.Spec, session.BuildForSampleAsync));

    // the songs of a project, without what AMPLE keeps for itself; a link is not followed
    private static IEnumerable<string> ProjectSongs(string root)
    {
        EnumerationOptions all = new() { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System };
        return Directory.EnumerateFiles(root, "*.amplet", all)
            .Select(f => Path.GetRelativePath(root, f).Replace(Path.DirectorySeparatorChar, '/'))
            .Where(f => !ProjectPath.IsPrivate(f, anyDepth: true))
            .Order(StringComparer.OrdinalIgnoreCase)
            .Take(2000);
    }

    /// <summary>The file a tracker block plays, or an empty text.</summary>
    /// <param name="node">The block.</param>
    /// <returns>The path as the song has it, without quotes.</returns>
    public static string FileOf(BlockNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        return Comments.WithoutTrailing(node.Parameters.LastOrDefault(p => p.Name == "file")?.Value ?? string.Empty).Trim().Trim('"');
    }

    /// <summary>The name of an export: that of the file a block plays, as in the web editor, and otherwise that of the block or the open file.</summary>
    /// <param name="host">The host.</param>
    /// <param name="text">Its text.</param>
    /// <returns>The name.</returns>
    public static string ExportName(TrackerHost host, string text)
    {
        ArgumentNullException.ThrowIfNull(host);
        string file = host.Block is null || host.Node(text) is not { } node ? string.Empty : FileOf(node);
        return file.Length > 0 ? Path.GetFileNameWithoutExtension(file) : host.Name;
    }

    /// <summary>The files of a project, as a build reads them.</summary>
    /// <param name="root">The project folder.</param>
    /// <returns>The files.</returns>
    public static BuildFiles Files(string root) => BuildFiles.Of(root, StudioSession.FindAmpleRoot());

    // a file on its own plays as a plain block at the tempo of the module: made from text, so it has all that a block of a song has
    private static BlockNode? FileNode(StudioSession session, string path)
    {
        string song = $"composition \"module\" {{ {AmpleVersions.Stated}  tempo 125  master-seed 1 }}\n\ntracker module {{\n  file {FileKinds.FormatValue(path)}\n  missing silent\n}}\n";
        return Parser.Parse(song, session.Spec).Blocks.FirstOrDefault(b => b.Type == "tracker");
    }
}
