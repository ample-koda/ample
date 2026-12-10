using System.IO;
using Ample.Audio.Engine;
using Ample.Audio.IO;

namespace Ample.Serendipity;

/// <summary>A sample set of the project: a folder with WAV files, their base names (layer and round-robin taken off), how many name a note, and the most layers and round robins.</summary>
/// <param name="Folder">The folder, a project path.</param>
/// <param name="Files">The base names (lower case).</param>
/// <param name="Notes">How many base names are notes (a pitched set).</param>
/// <param name="Layers">The most velocity layers of a name.</param>
/// <param name="RoundRobins">The most round robins of a layer.</param>
public sealed record SampleSetInfo(string Folder, IReadOnlyList<string> Files, int Notes, int Layers, int RoundRobins);

/// <summary>
/// The samples, sample sets and packs of a project (plan/native-studio-gaps.md I11, the server's <c>/api/samples</c> and <c>/api/packs/files</c>): the folders that hold
/// WAV files (three levels deep at most, never in .ample or a dot folder) and the WAV files of the installed audio packs as <c>pack:</c> values.
/// </summary>
public static class SampleLibrary
{
    /// <summary>The largest sample that is read to be heard.</summary>
    public const long MaxHearBytes = 32L * 1024 * 1024;

    /// <summary>The sample sets of a project, by folder.</summary>
    /// <param name="projectRoot">The project folder.</param>
    public static IReadOnlyList<SampleSetInfo> Sets(string projectRoot)
    {
        List<SampleSetInfo> sets = [];
        string root = Path.GetFullPath(projectRoot);
        IEnumerable<string> dirs;
        try
        {
            dirs = Directory.EnumerateDirectories(root, "*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2, IgnoreInaccessible = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return sets;
        }

        foreach (string dir in dirs.Order(StringComparer.Ordinal).Take(2000))
        {
            string rel = Path.GetRelativePath(root, dir).Replace('\\', '/');
            string[] parts = rel.Split('/');
            // security-ok: a relative path that comes from listing the project folder (no text from a song or a request)
            if (ProjectPath.IsPrivate(rel) || parts.Length > 3 || parts.Any(p => p.StartsWith('.'))) continue;
            if (new DirectoryInfo(dir).LinkTarget is not null) continue;   // a link may lead out of the project
            (string Base, int Layer, int RoundRobin)[] names;
            try
            {
                names = [.. Directory.EnumerateFiles(dir, "*.wav").Take(2000).Select(f => SampleName.Parse(Path.GetFileNameWithoutExtension(f)))];
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            if (names.Length == 0) continue;
            var voices = names.GroupBy(x => x.Base.ToLowerInvariant(), StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => (Name: g.Key, Layers: g.Select(x => x.Layer).Distinct().Count(), RoundRobins: g.GroupBy(x => x.Layer).Max(l => l.Count()))).ToArray();
            string[] files = [.. voices.Select(v => v.Name)];
            sets.Add(new SampleSetInfo(rel, files, files.Count(f => SampleSet.NoteOf(f) is not null), voices.Max(v => v.Layers), voices.Max(v => v.RoundRobins)));
        }

        return sets;
    }

    /// <summary>The WAV files of the installed audio packs as pack:&lt;pack&gt;/&lt;name&gt; values (at most 500).</summary>
    /// <param name="projectRoot">The project folder.</param>
    public static IReadOnlyList<string> PackFiles(string projectRoot)
    {
        SortedSet<string> found = new(StringComparer.Ordinal);
        foreach (string folder in AmpleHome.PackFolders(AmpleHome.DefaultPath(), null, projectRoot))
        {
            foreach (string tier in (string[])["free", "licensed"])
            {
                string tierFolder = Path.Combine(folder, tier);
                if (!Directory.Exists(tierFolder)) continue;
                try
                {
                    foreach (string file in Directory.EnumerateFiles(tierFolder, "*.wav", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true }))
                    {
                        string relative = Path.GetRelativePath(tierFolder, file).Replace(Path.DirectorySeparatorChar, '/');
                        if (relative.Contains('/', StringComparison.Ordinal) && found.Count < 500) found.Add("pack:" + relative[..^4]);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // a folder that cannot be read is left out
                }
            }
        }

        return [.. found];
    }

    /// <summary>The sound of a file of a set (a project path) or of a pack value, to hear it; null when it cannot be read.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="value">A project path of a WAV, or pack:&lt;pack&gt;/&lt;name&gt;.</param>
    public static byte[]? Read(string projectRoot, string value)
    {
        string v = (value ?? string.Empty).Trim().Trim('"');
        if (!v.StartsWith("pack:", StringComparison.Ordinal)) return DrumKitVoices.ReadSample(projectRoot, v);
        string relative = v["pack:".Length..] + ".wav";
        if (relative.Split('/', '\\').Any(p => p is ".." or ".") || Path.IsPathRooted(relative)) return null;
        foreach (string tier in (string[])["free", "licensed"])
        {
            PackLookup lookup;
            try
            {
                lookup = AmpleHome.LookupPackFile(AmpleHome.DefaultPath(), null, projectRoot, tier + "/" + relative);
            }
            catch (ArgumentException)
            {
                return null;
            }

            if (lookup.Path is not { } full) continue;
            try
            {
                FileInfo info = new(full);
                return info.Length > MaxHearBytes ? null : File.ReadAllBytes(full);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        return null;
    }
}
