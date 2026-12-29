using System.IO;
using System.Windows.Threading;
using Ample.Audio.IO;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The blocks a changed project file makes out of date (H9, the web's <c>build-files</c>): every block with a parameter that names the file (or a folder the file
/// lies in, as a kit), and every block that reads one of those, directly or further down. The others keep their state: a replaced sample is not a new song.
/// </summary>
public static class StaleReaders
{
    /// <summary>The blocks that are out of date after some files changed.</summary>
    /// <param name="model">The song.</param>
    /// <param name="changed">The project paths of the changed files (forward slashes).</param>
    /// <returns>The block names, the readers first.</returns>
    public static IReadOnlyList<string> Of(AmpleDocument model, IReadOnlyCollection<string> changed)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(changed);
        if (changed.Count == 0) return [];
        List<string> paths = [.. changed.Select(Clean).Where(p => p.Length > 0)];
        List<string> found = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (BlockNode block in model.Blocks)
        {
            foreach (Parameter p in block.Parameters)
            {
                string value = Clean(p.Value);
                if (value.Length == 0 || !paths.Any(path => Names(value, path))) continue;
                if (seen.Add(block.Name)) found.Add(block.Name);
                break;
            }
        }

        // what reads a stale block is stale too (a mixer of a sampler, the master)
        for (int i = 0; i < found.Count; i++)
        {
            string from = found[i];
            foreach (BlockNode block in model.Blocks)
            {
                if (!seen.Contains(block.Name) && block.Dependencies().Any(d => d.Block == from) && seen.Add(block.Name)) found.Add(block.Name);
            }
        }

        return found;
    }

    // a value names the file itself, or a folder the file lies in
    private static bool Names(string value, string path) =>
        string.Equals(value, path, StringComparison.OrdinalIgnoreCase)
        || path.StartsWith(value.TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase);

    private static string Clean(string? text)
    {
        string t = (text ?? string.Empty).Trim().Trim('"').Trim().Replace('\\', '/');
        while (t.StartsWith("./", StringComparison.Ordinal)) t = t[2..];
        return t;
    }
}

/// <summary>
/// Watches the files of the open project that a song reads (H9): when a sample, a sound, a MIDI file or a SoundFont is written or replaced, the project paths are
/// gathered for a short moment (a copy writes a file in several steps) and given at once on the window's thread. The private folder (<c>.ample</c>, the take bank
/// and the black box) is not watched. A song and a sequence are: another song can read them. A song's own text is followed by its editor.
/// </summary>
public sealed class SampleWatcher : IDisposable
{
    private readonly string root;
    private readonly FileSystemWatcher? watcher;
    private readonly DispatcherTimer settle;
    private readonly HashSet<string> pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly object gate = new();

    /// <summary>Initializes a new instance of the <see cref="SampleWatcher"/> class.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="dispatcher">The window's dispatcher.</param>
    public SampleWatcher(string projectRoot, Dispatcher dispatcher)
    {
        root = Path.GetFullPath(projectRoot);
        settle = new DispatcherTimer(TimeSpan.FromMilliseconds(400), DispatcherPriority.Background, (_, _) => Flush(), dispatcher);
        settle.Stop();
        try
        {
            watcher = new FileSystemWatcher(root)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
                InternalBufferSize = 64 * 1024,
            };
            watcher.Changed += (_, e) => Note(e.FullPath);
            watcher.Created += (_, e) => Note(e.FullPath);
            watcher.Renamed += (_, e) => Note(e.FullPath);
            watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            watcher = null;   // no watching on this disk: the next build still reads the new file (the build hashes what it reads)
        }
    }

    /// <summary>Files that songs read changed: their project paths (on the window's thread).</summary>
    public event Action<IReadOnlyList<string>>? Changed;

    /// <summary>Whether a file is one a song reads and that is watched (a pure rule, for the tests).</summary>
    /// <param name="relative">Its project path.</param>
    /// <returns>True for a sound, MIDI, SoundFont, sequence, song or other file a block takes, and for a component, outside the private folder.</returns>
    public static bool Watches(string relative)
    {
        if (string.IsNullOrEmpty(relative) || ProjectPath.IsPrivate(relative)) return false;
        string ext = Path.GetExtension(relative).ToLowerInvariant();
        if (ext is ".amplec") return true;   // a component: no file of a block, and what a song plays all the same
        if (ext is ".ample" or ".tmp" or ".part" or AtomicFile.TempSuffix or "") return false;
        return FileKinds.KindOf(relative) is not null;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        settle.Stop();
        watcher?.Dispose();
    }

    // any thread: keep the path, start the settle timer on the window's thread
    private void Note(string full)
    {
        string relative = Path.GetRelativePath(root, full).Replace('\\', '/');
        if (relative.StartsWith("../", StringComparison.Ordinal) || Path.IsPathRooted(relative) || !Watches(relative)) return;
        lock (gate) pending.Add(relative);
        settle.Dispatcher.BeginInvoke(() =>
        {
            settle.Stop();
            settle.Start();
        });
    }

    private void Flush()
    {
        settle.Stop();
        string[] paths;
        lock (gate)
        {
            paths = [.. pending];
            pending.Clear();
        }

        if (paths.Length > 0) Changed?.Invoke(paths);
    }
}
