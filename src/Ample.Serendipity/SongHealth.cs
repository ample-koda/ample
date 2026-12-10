using System.IO;
using Ample.Audio.IO;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The health of the open song (plan M1, in Help &gt; Doctor next to the project): its errors and warnings, and every file a block names that is not
/// in the project (a sample, an audio file, a SoundFont, a MIDI file, a sequence). A value counts as a file when it is a path with one of
/// <see cref="FileExtensions"/>; it is resolved inside the project with links refused, and a path that leaves the project counts as missing.
/// </summary>
public static class SongHealth
{
    /// <summary>The endings of the values that name a file.</summary>
    public static readonly IReadOnlySet<string> FileExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".wav", ".mp3", ".flac", ".ogg", ".aif", ".aiff", ".sf2", ".sf3", ".sfz", ".mid", ".midi", ".ampleseq", ".lyr",
    };

    /// <summary>The most missing files listed one by one.</summary>
    public const int MostListed = 8;

    /// <summary>The files a song names: (block, parameter, path as written), in order.</summary>
    /// <param name="doc">The parsed song.</param>
    /// <returns>The references.</returns>
    public static IReadOnlyList<(string Block, string Parameter, string Path)> FilesOf(AmpleDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        List<(string, string, string)> found = [];
        foreach (BlockNode b in doc.Blocks.Where(b => !b.Skipped))
        {
            foreach (Parameter p in b.Parameters)
            {
                string value = p.Value.Trim().Trim('"').Trim();
                if (value.Length is 0 or > 400 || value.Contains("://", StringComparison.Ordinal) || value.StartsWith("pack:", StringComparison.Ordinal)) continue;
                if (FileExtensions.Contains(Path.GetExtension(value))) found.Add((b.Name, p.Name, value));
            }
        }

        return found;
    }

    /// <summary>The checks of a song.</summary>
    /// <param name="songName">The song's file name.</param>
    /// <param name="doc">The parsed song.</param>
    /// <param name="exists">Whether a written path is a file of the project (resolved inside it).</param>
    /// <returns>One line for the diagnostics and one for the files.</returns>
    public static IReadOnlyList<DoctorCheck> Checks(string songName, AmpleDocument doc, Func<string, bool> exists)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(exists);
        int errors = doc.Diagnostics.Count(d => d.Severity == Severity.Error);
        int warnings = doc.Diagnostics.Count(d => d.Severity == Severity.Warning);
        Diagnostic? first = doc.Diagnostics.FirstOrDefault(d => d.Severity == Severity.Error) ?? doc.Diagnostics.FirstOrDefault(d => d.Severity == Severity.Warning);
        DoctorCheck said = errors + warnings == 0
            ? new DoctorCheck($"Song {songName}", DoctorState.Ok, "no errors or warnings", string.Empty)
            : new DoctorCheck(
                $"Song {songName}",
                errors > 0 ? DoctorState.Missing : DoctorState.Warn,
                $"{errors} error(s), {warnings} warning(s)",
                first is null ? string.Empty : $"First: line {first.Line + 1}, {first.Code}: {first.Message}");
        List<(string Block, string Parameter, string Path)> missing = [.. FilesOf(doc).Where(f => !exists(f.Path))];
        int total = FilesOf(doc).Count;
        DoctorCheck files = missing.Count == 0
            ? new DoctorCheck("Files the song names", DoctorState.Ok, total == 0 ? "the song names no files" : $"all {total} found", string.Empty)
            : new DoctorCheck(
                "Files the song names",
                DoctorState.Missing,
                $"{missing.Count} of {total} missing",
                string.Join("; ", missing.Take(MostListed).Select(m => $"{m.Block}.{m.Parameter}: {m.Path}"))
                    + (missing.Count > MostListed ? $"; and {missing.Count - MostListed} more" : string.Empty));
        return [said, files];
    }

    /// <summary>Whether a written path is a file of the project (resolved inside it with links refused) or of a pack folder; anything that leaves them is not.</summary>
    /// <param name="projectRoot">The project.</param>
    /// <param name="written">The path as written.</param>
    /// <returns>True when the file is there.</returns>
    public static bool InProject(string projectRoot, string written)
    {
        try
        {
            if (File.Exists(Ample.Audio.IO.ProjectPath.Resolve(new Ample.Audio.IO.PhysicalFileSystem(), projectRoot, written))) return true;
            // a file a block finds in the pack folders (a SoundFont, a pack sample) is there too
            return AmpleHome.LookupPackFile(AmpleHome.DefaultPath(), null, projectRoot, written).Path is not null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or Ample.Core.Abstractions.AmpleException)
        {
            return false;
        }
    }
}
