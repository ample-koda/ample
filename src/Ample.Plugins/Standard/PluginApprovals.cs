using System.Text.Json;
using Ample.Core.Abstractions;

namespace Ample.Plugins.Standard;

/// <summary>One approved plugin file: its format, its hash, and what was known when the person approved it.</summary>
/// <param name="Format">clap, vst3, legacy or standard.</param>
/// <param name="Hash">The SHA-256 of the file (of the folder for a plugin of the Standard), as hex.</param>
/// <param name="Name">The file name or the plugin name, for the list.</param>
/// <param name="Approved">When the person approved it.</param>
public sealed record PluginApproval(string Format, string Hash, string Name, DateTimeOffset Approved);

/// <summary>
/// The plugin files this computer may run, by hash. A plugin is native code of another maker: a file is started (or scanned, which loads it) only after the
/// person approved that exact file once; another hash under the same name asks again. The list is of the machine, never of a project, and is created
/// for the user alone.
/// </summary>
public sealed class PluginApprovals
{
    private const long MaxBytes = 1024 * 1024;
    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true };
    private static readonly AsyncLocal<PluginApprovals?> Local = new();
    private static readonly Lazy<PluginApprovals> Machine = new(() => new PluginApprovals(DefaultFile));
    private readonly string file;
    private readonly bool everything;
    private readonly object gate = new();

    /// <summary>Initializes a new instance of the <see cref="PluginApprovals"/> class.</summary>
    /// <param name="file">The list file.</param>
    /// <param name="everything">True: every file counts as approved (for tests only, see <see cref="AllowAllHere"/>).</param>
    public PluginApprovals(string file, bool everything = false)
    {
        ArgumentException.ThrowIfNullOrEmpty(file);
        this.file = file;
        this.everything = everything;
    }

    /// <summary>Gets the list of this computer, or the one a test put in place for its own flow.</summary>
    public static PluginApprovals Current => Local.Value ?? Machine.Value;

    /// <summary>Gets the file of this computer: next to the plugin folders of the user.</summary>
    /// <remarks>AMPLE_PLUGIN_APPROVALS names another file, for a test run.</remarks>
    public static string DefaultFile => Environment.GetEnvironmentVariable("AMPLE_PLUGIN_APPROVALS") is { Length: > 0 } other
        ? Path.GetFullPath(other)
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ample", "plugin-approvals.json");

    /// <summary>Counts every plugin as approved in the code that runs from here (and in what it awaits). For tests of other things than the approval.</summary>
    /// <returns>Ends it when disposed.</returns>
    public static IDisposable AllowAllHere() => Use(new PluginApprovals("none", everything: true));

    /// <summary>Puts a list in place for the code that runs from here (a test with its own file).</summary>
    /// <param name="approvals">The list.</param>
    /// <returns>Puts the previous one back when disposed.</returns>
    public static IDisposable Use(PluginApprovals approvals)
    {
        ArgumentNullException.ThrowIfNull(approvals);
        PluginApprovals? before = Local.Value;
        Local.Value = approvals;
        return new Restore(() => Local.Value = before);
    }

    /// <summary>The hash of what would run: the file for a plugin of another maker, the folder for a plugin of the Standard. For the lists: a file of
    /// which the size and the time did not change is not read again (<see cref="ForeignPlugins.HashFile"/>).</summary>
    /// <param name="plugin">The plugin.</param>
    /// <returns>The hash as hex, or empty for a built-in instrument.</returns>
    public static string HashOf(InstalledPlugin plugin)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        if (plugin.BuiltIn) return string.Empty;
        return plugin.Foreign is { } f ? ForeignPlugins.HashFile(f.File) : StandardPlugins.Hash(plugin.Folder);
    }

    /// <summary>The format word of a plugin.</summary>
    /// <param name="plugin">The plugin.</param>
    /// <returns>clap, vst3, legacy, or standard.</returns>
    public static string FormatOf(InstalledPlugin plugin)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        return plugin.Foreign?.Format ?? "standard";
    }

    /// <summary>Gets a value indicating whether every file counts as approved (a test).</summary>
    internal bool Everything => everything;

    /// <summary>Whether this exact file was approved.</summary>
    /// <param name="format">The format word.</param>
    /// <param name="hash">The hash.</param>
    /// <returns>True when it was approved.</returns>
    public bool Allows(string format, string hash) =>
        everything || (hash.Length > 0 && Read().Any(a => a.Format == format && string.Equals(a.Hash, hash, StringComparison.OrdinalIgnoreCase)));

    /// <summary>Whether a plugin may run: a built-in one always, another one when its file was approved. It is what the lists show;
    /// a start asks <see cref="Hold"/>.</summary>
    /// <param name="plugin">The plugin.</param>
    /// <returns>True when it may run.</returns>
    public bool Allows(InstalledPlugin plugin)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        return plugin.BuiltIn || everything || Allows(FormatOf(plugin), HashOf(plugin));
    }

    /// <summary>
    /// Refuses a plugin that was not approved, by the bytes that are there now, and keeps the file of another maker as it is until the caller lets go (after the plugin
    /// is loaded).
    /// </summary>
    /// <param name="plugin">The plugin.</param>
    /// <returns>What to dispose once the plugin runs, or null when nothing is held.</returns>
    /// <exception cref="AmpleException">AMP5006: not approved; AMP5270: the file cannot be read.</exception>
    public IDisposable? Hold(InstalledPlugin plugin)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        if (plugin.BuiltIn || everything) return null;
        FileStream? held = null;
        try
        {
            string hash;
            if (plugin.Foreign is { } foreign) (held, hash) = ForeignPlugins.Hold(foreign.File);
            else hash = StandardPlugins.Hash(plugin.Folder);
            if (Allows(FormatOf(plugin), hash)) return held;
            held?.Dispose();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            held?.Dispose();
            throw new AmpleException("AMP5270", $"{plugin.Name} cannot be read: {ex.Message}", ex);
        }

        throw new AmpleException("AMP5006", $"{plugin.Name} is not approved on this computer: {Why(plugin)}");
    }

    /// <summary>What to tell the person about a plugin that is not approved.</summary>
    /// <param name="plugin">The plugin.</param>
    /// <returns>A sentence.</returns>
    public string Why(InstalledPlugin plugin)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        string hash = HashOf(plugin);
        bool changed = Read().Any(a => a.Format == FormatOf(plugin) && a.Name == Label(plugin));
        return (changed ? "the file is not the one that was approved (another hash). " : "it has not been approved yet. ") + "Approve it in the Studio.";
    }

    /// <summary>The name a plugin has in the list.</summary>
    /// <param name="plugin">The plugin.</param>
    /// <returns>The file name, or the plugin name.</returns>
    public static string Label(InstalledPlugin plugin)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        return plugin.Foreign is { } f ? Path.GetFileName(f.File) : plugin.Id;
    }

    /// <summary>Approves a file: the person has seen its name and hash.</summary>
    /// <param name="format">The format word.</param>
    /// <param name="hash">The hash.</param>
    /// <param name="name">The name for the list.</param>
    public void Approve(string format, string hash, string name)
    {
        if (hash.Length != 64 || !hash.All(Uri.IsHexDigit)) throw new AmpleException("AMP5006", "A plugin file is approved by its SHA-256 hash.");
        lock (gate)
        {
            List<PluginApproval> all = [.. Read().Where(a => !(a.Format == format && string.Equals(a.Hash, hash, StringComparison.OrdinalIgnoreCase)))];
            all.Add(new PluginApproval(format, hash.ToLowerInvariant(), name, DateTimeOffset.Now));
            Write(all);
        }
    }

    /// <summary>Approves a plugin as it is on disk now.</summary>
    /// <param name="plugin">The plugin.</param>
    public void Approve(InstalledPlugin plugin)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        Approve(FormatOf(plugin), HashOf(plugin), Label(plugin));
    }

    /// <summary>Takes an approval away, and ends what runs from that file: a block that plays it stops, and its next start is refused.</summary>
    /// <param name="format">The format word.</param>
    /// <param name="hash">The hash.</param>
    public void Revoke(string format, string hash)
    {
        lock (gate) Write([.. Read().Where(a => !(a.Format == format && string.Equals(a.Hash, hash, StringComparison.OrdinalIgnoreCase)))]);
        PluginProcess.EndUnapproved(this);
    }

    /// <summary>The approved files.</summary>
    /// <returns>The list; empty when there is none or the file cannot be read (nothing is approved then).</returns>
    public IReadOnlyList<PluginApproval> Read()
    {
        try
        {
            FileInfo info = new(file);
            if (!info.Exists || info.Length > MaxBytes) return [];
            return JsonSerializer.Deserialize<List<PluginApproval>>(File.ReadAllText(file)) is { } list
                ? [.. list.Where(a => a.Hash.Length == 64 && a.Format.Length is > 0 and <= 16)]
                : [];
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private void Write(List<PluginApproval> all)
    {
        string folder = Path.GetDirectoryName(Path.GetFullPath(file))!;
        Directory.CreateDirectory(folder);
        string temp = file + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        FileStreamOptions options = new() { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using (FileStream stream = new(temp, options))
        {
            JsonSerializer.Serialize(stream, all, Pretty);
        }

        Ample.Audio.IO.AtomicFile.MoveOver(temp, file);
    }

    private sealed class Restore(Action action) : IDisposable
    {
        public void Dispose() => action();
    }
}
