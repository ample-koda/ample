using System.IO;
using Ample.Audio.IO;

namespace Ample.Serendipity;

/// <summary>One sound file of the Sounds panel.</summary>
/// <param name="Name">What the row shows: the file name without its extension.</param>
/// <param name="Path">The full path.</param>
/// <param name="Group">The heads it lies under, from the outside in: "Project" or the name of a pack, then the folders.</param>
public sealed record ShelfSound(string Name, string Path, IReadOnlyList<string> Group);

/// <summary>The sounds that can be heard and dragged from the Sounds panel: the sound files of the project and the WAV files of the installed packs.</summary>
public static class SoundShelf
{
    /// <summary>The head of the project's own sounds.</summary>
    public const string Project = "Project";

    /// <summary>The most files that are listed of the project, and of one pack.</summary>
    public const int Most = 2000;

    private static readonly string[] Tiers = ["free", "licensed"];

    /// <summary>Reads the sounds; a folder that cannot be read is left out.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <returns>The project's sounds first, then the packs by name.</returns>
    public static IReadOnlyList<ShelfSound> Read(string projectRoot) =>
        Read(projectRoot, AmpleHome.PackFolders(AmpleHome.DefaultPath(), null, projectRoot));

    /// <summary>Reads the sounds with the pack folders given.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="packFolders">The folders that hold packs, the first one that has a pack wins.</param>
    /// <returns>The sounds.</returns>
    internal static IReadOnlyList<ShelfSound> Read(string projectRoot, IReadOnlyList<string> packFolders)
    {
        List<ShelfSound> sounds = [.. Under(projectRoot, Project, project: true)];
        SortedDictionary<string, string> packs = new(StringComparer.OrdinalIgnoreCase);
        foreach (string folder in packFolders)
        {
            foreach (string tier in Tiers)
            {
                string all = Path.Combine(folder, tier);
                try
                {
                    if (Directory.Exists(all)) foreach (string pack in Directory.EnumerateDirectories(all)) packs.TryAdd(Path.GetFileName(pack), pack);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // a folder that cannot be read has no packs to show
                }
            }
        }

        foreach ((string name, string pack) in packs) sounds.AddRange(Under(pack, name, project: false));
        return sounds;
    }

    /// <summary>The value a song writes for a file of an installed pack (<c>pack:free/tr-808/kit/kick.wav</c>), or null when it is in none.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="path">The full path.</param>
    /// <returns>The value.</returns>
    public static string? PackValue(string projectRoot, string path) => PackValue(AmpleHome.PackFolders(AmpleHome.DefaultPath(), null, projectRoot), path);

    /// <summary>As the one above, with the pack folders given.</summary>
    /// <param name="packFolders">The folders that hold packs.</param>
    /// <param name="path">The full path.</param>
    /// <returns>The value.</returns>
    internal static string? PackValue(IReadOnlyList<string> packFolders, string path)
    {
        if (!string.Equals(Path.GetExtension(path), ".wav", StringComparison.OrdinalIgnoreCase)) return null;
        foreach (string folder in packFolders)
        {
            // decided on the resolved path (a link that leads out is outside); a pack has a tier, a name and a file at least
            if (FileKinds.ProjectPath(folder, path) is not { } relative) continue;
            string[] parts = relative.Split('/');
            if (parts.Length >= 3 && Tiers.Contains(parts[0], StringComparer.Ordinal)) return "pack:" + relative;
        }

        return null;
    }

    /// <summary>The same value as a block that plays a file writes it: without the tier (<c>pack:tr-808/kit/kick.wav</c>).</summary>
    /// <param name="value">A value of <see cref="PackValue(string, string)"/>.</param>
    /// <returns>The value of a <c>file</c> setting.</returns>
    public static string FileValue(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        foreach (string tier in Tiers) if (value.StartsWith("pack:" + tier + "/", StringComparison.Ordinal)) return string.Concat("pack:", value.AsSpan(tier.Length + 6));
        return value;
    }

    /// <summary>Whether a sound matches the words of a search: every word is in its name or one of its heads.</summary>
    /// <param name="sound">The sound.</param>
    /// <param name="search">The search.</param>
    /// <returns>True when it does.</returns>
    public static bool Matches(ShelfSound sound, string? search)
    {
        ArgumentNullException.ThrowIfNull(sound);
        string all = string.Join('/', sound.Group.Append(sound.Name));
        return (search ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w => all.Contains(w, StringComparison.OrdinalIgnoreCase));
    }

    private static List<ShelfSound> Under(string root, string head, bool project)
    {
        List<ShelfSound> found = [];
        void Walk(string folder, IReadOnlyList<string> group, int depth)
        {
            try
            {
                foreach (string file in Directory.EnumerateFiles(folder).Where(Playback.SoundFiles.IsSound).Order(StringComparer.OrdinalIgnoreCase))
                {
                    if (found.Count >= Most) return;
                    found.Add(new ShelfSound(Path.GetFileNameWithoutExtension(file), file, group));
                }

                if (depth == 0) return;
                foreach (DirectoryInfo inner in new DirectoryInfo(folder).EnumerateDirectories().OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase))
                {
                    // a private folder and a link are not followed; the packs of a project come under their own names
                    if (inner.Name.StartsWith('.') || inner.LinkTarget is not null || (project && inner.Name is "audio-packs" or "bin" or "obj" or "node_modules")) continue;
                    Walk(inner.FullName, [.. group, inner.Name], depth - 1);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // left out
            }
        }

        Walk(root, [head], 6);
        return found;
    }
}
