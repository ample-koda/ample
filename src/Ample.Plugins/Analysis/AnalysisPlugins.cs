using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Ample.Audio.IO;
using Ample.Core.Abstractions;

namespace Ample.Plugins.Analysis;

/// <summary>
/// The installed analysis plugins a person can run on a take, and the approval that has to come first. A plugin comes only from the installed plugin folders of this
/// machine, never from a project. It runs for a project only after a person approved exactly this plugin for exactly this project: the approval is a hash of what
/// the plugin asks for and of every file in its folder, kept in the AMPLE folder of the user (<see cref="MachineSettings"/>), so an update or a changed file asks
/// again. A plugin that needs the network is never offered an approval.
/// </summary>
public static class AnalysisPlugins
{
    // the last whole read per plugin folder, for the lists only
    private static readonly ConcurrentDictionary<string, Read> Seen = new(StringComparer.Ordinal);

    private const int MaxFiles = 5000;
    private const long MaxBytes = 512L * 1024 * 1024;

    /// <summary>The analyses with one result about one take that a plugin can stand in for (transcription is a job of its own).</summary>
    public static IReadOnlyList<string> Kinds { get; } = [.. BuiltInAnalyzers.All.Select(a => a.Id)];

    /// <summary>Whether a plugin is an analysis plugin that offers an analysis.</summary>
    /// <param name="plugin">The manifest.</param>
    /// <param name="kind">The analysis.</param>
    /// <returns>True when it does.</returns>
    public static bool Offers(PluginManifest plugin, string kind)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        return plugin.Kind == "analysis" && Kinds.Contains(kind) && plugin.Analyses?.Contains(kind, StringComparer.Ordinal) == true;
    }

    /// <summary>The analysis plugins of this machine that offer at least one of <see cref="Kinds"/> and run on this system.</summary>
    /// <param name="ampleRoot">The AMPLE folder of this installation.</param>
    /// <returns>The plugins.</returns>
    public static IReadOnlyList<DiscoveredPlugin> Installed(string ampleRoot) =>
    [
        .. PluginHost.Discover(AudioTranscriptionJob.InstalledPluginFolders(ampleRoot)).Plugins
            .Where(p => p.Manifest.SupportsThisPlatform && Kinds.Any(k => Offers(p.Manifest, k))),
    ];

    /// <summary>
    /// The same request for a list on the screen: the files are read again only when the list of files, a size or a time changed. It says what to show, never that a
    /// plugin may start: that is <see cref="RequireApproved"/>, which reads every file.
    /// </summary>
    /// <param name="plugin">The plugin.</param>
    /// <returns>The request.</returns>
    /// <exception cref="AmpleException">AMP5344 when the folder holds a link or too much to check.</exception>
    public static MachineRequest Listed(DiscoveredPlugin plugin)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        string signature = Signature(plugin, FilesOf(plugin));
        return Seen.TryGetValue(plugin.Folder, out Read? read) && read.Signature == signature ? RequestOf(plugin, read.Fingerprint) : Request(plugin);
    }

    /// <summary>What a person approves: what the plugin starts and asks for, and the hash over that and every file of its folder.</summary>
    /// <param name="plugin">The plugin.</param>
    /// <returns>The request.</returns>
    /// <exception cref="AmpleException">AMP5344 when the folder holds a link or too much to check.</exception>
    public static MachineRequest Request(DiscoveredPlugin plugin)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        return RequestOf(plugin, Fingerprint(plugin));
    }

    /// <summary>How often the files of a plugin folder were read whole (for the tests).</summary>
    internal static int TimesRead(string folder) => Seen.TryGetValue(folder, out Read? read) ? read.Times : 0;

    private static MachineRequest RequestOf(DiscoveredPlugin plugin, string fingerprint)
    {
        PluginManifest m = plugin.Manifest;
        SortedDictionary<string, string> asks = new(StringComparer.Ordinal)
        {
            ["version"] = m.Version,
            ["starts"] = string.Join(' ', m.Args.Prepend(m.Command)),
            ["graphics card"] = m.Needs.Gpu ? "yes" : "no",
            ["network"] = m.Needs.Network ? "yes" : "no",
            ["secrets"] = m.Needs.Secrets.Count == 0 ? "none" : string.Join(", ", m.Needs.Secrets),
        };
        StringBuilder all = new("analysis\n" + m.Id);
        foreach ((string name, string value) in asks) all.Append('\n').Append(name).Append('=').Append(value);
        all.Append('\n').Append(fingerprint);
        // the plugin name of the approval is not a plugin id ('#'), so approving to run never approves the settings a project asks for, and the other way round
        return new MachineRequest(m.Id + "#analysis", asks, [], Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(all.ToString()))));
    }

    /// <summary>Checks that a plugin may run for a project now.</summary>
    /// <param name="projectRoot">The project.</param>
    /// <param name="plugin">The plugin.</param>
    /// <param name="approvals">The file of the approvals, or null for the one of this machine.</param>
    /// <returns>The approved request.</returns>
    /// <exception cref="AmpleException">AMP5340 when it needs the network, AMP5348 when it is not approved.</exception>
    public static MachineRequest RequireApproved(string projectRoot, DiscoveredPlugin plugin, string? approvals = null)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        if (plugin.Manifest.Needs.Network) throw new AmpleException("AMP5340", $"The analysis plugin '{plugin.Manifest.Id}' needs the network and is not allowed to run here.");
        MachineRequest request = Request(plugin);
        return MachineSettings.IsApproved(projectRoot, request, approvals)
            ? request
            : throw new AmpleException("AMP5348", $"The analysis plugin '{plugin.Manifest.Id}' is not approved for this project. Nothing was started.");
    }

    private static string Fingerprint(DiscoveredPlugin plugin)
    {
        IReadOnlyList<FileInfo> files = FilesOf(plugin);
        string signature = Signature(plugin, files);   // before the read: a change during it gives another signature the next time
        try
        {
            StringBuilder lines = new();
            long bytes = 0;
            foreach (FileInfo file in files)
            {
                using FileStream stream = file.OpenRead();
                bytes += stream.Length;
                if (bytes > MaxBytes) throw TooLarge(plugin);
                lines.Append(Path.GetRelativePath(plugin.Folder, file.FullName).Replace('\\', '/')).Append(':')
                    .Append(Convert.ToHexStringLower(SHA256.HashData(stream))).Append('\n');
            }

            string made = lines.ToString();
            Seen.AddOrUpdate(plugin.Folder, _ => new Read(signature, made, 1), (_, before) => new Read(signature, made, before.Times + 1));
            return made;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw Unreadable(plugin);
        }
    }

    // the files in a fixed order; a link or too much to check is refused here, for a list as well as for a start
    private static List<FileInfo> FilesOf(DiscoveredPlugin plugin)
    {
        try
        {
            if (LinkWalk.LeftOut(plugin.Folder).Count > 0) throw new AmpleException("AMP5344", $"The folder of the plugin '{plugin.Manifest.Id}' holds a link, so it cannot be checked.");
            List<FileInfo> files = [.. LinkWalk.Files(plugin.Folder).Take(MaxFiles + 1).Order(StringComparer.Ordinal).Select(f => new FileInfo(f))];
            return files.Count <= MaxFiles && files.Sum(f => f.Length) <= MaxBytes ? files : throw TooLarge(plugin);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw Unreadable(plugin);
        }
    }

    private static string Signature(DiscoveredPlugin plugin, IReadOnlyList<FileInfo> files) => string.Join(
        '\n', files.Select(f => $"{Path.GetRelativePath(plugin.Folder, f.FullName)}|{f.Length}|{f.LastWriteTimeUtc.Ticks}|{f.CreationTimeUtc.Ticks}"));

    private static AmpleException TooLarge(DiscoveredPlugin plugin) => new("AMP5344", $"The folder of the plugin '{plugin.Manifest.Id}' is too large to check.");

    private static AmpleException Unreadable(DiscoveredPlugin plugin) =>
        new("AMP5344", $"The files of the plugin '{plugin.Manifest.Id}' cannot be read, so it cannot be checked.");

    private sealed record Read(string Signature, string Fingerprint, int Times);
}
