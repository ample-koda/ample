using Ample.Language;

namespace Ample.Engine.Doctor;

/// <summary>
/// The health of the open song (plan M1, in Help &gt; Doctor next to the project): its errors and warnings, and every file a block names that is not
/// in the project (a sample, an audio file, a SoundFont, a MIDI file, a sequence). A value counts as a file when it is a path with one of
/// <see cref="FileExtensions"/>; <see cref="DoctorPaths.Exists"/> looks for it inside the project with links refused, and a path that leaves the project counts as missing.
/// </summary>
public static class SongHealth
{
    /// <summary>The endings of the values that name a file.</summary>
    public static readonly IReadOnlySet<string> FileExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".wav", ".mp3", ".flac", ".ogg", ".aif", ".aiff", ".sf2", ".sf3", ".sfz", ".mid", ".midi", ".ampleseq", ".lyr",
        ".mod", ".nst", ".m15", ".stk", ".wow", ".s3m", ".xm", ".it", ".mptm", ".ampletracker",
    };

    /// <summary>The most missing files listed one by one.</summary>
    public const int MostListed = 8;

    /// <summary>The most places of the song a check carries (each with its line).</summary>
    public const int MostItems = 200;

    /// <summary>The files a song names: (block, parameter, path as written, its line from 1), in order.</summary>
    /// <param name="doc">The parsed song.</param>
    /// <returns>The references.</returns>
    public static IReadOnlyList<(string Block, string Parameter, string Path, int Line)> FilesOf(AmpleDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        List<(string, string, string, int)> found = [];
        foreach (BlockNode b in doc.Blocks.Where(b => !b.Skipped))
        {
            foreach (Parameter p in b.Parameters)
            {
                string value = Comments.WithoutTrailing(p.Value.Trim()).Trim('"').Trim();   // a value keeps the comment at its end
                if (value.Length is 0 or > 400 || value.Contains("://", StringComparison.Ordinal) || value.StartsWith("pack:", StringComparison.Ordinal)) continue;
                if (FileExtensions.Contains(Path.GetExtension(value))) found.Add((b.Name, p.Name, value, p.Line + 1));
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
        Diagnostic[] ranked = [.. doc.Diagnostics.Where(d => d.Severity is Severity.Error or Severity.Warning).OrderBy(d => d.Severity == Severity.Error ? 0 : 1).ThenBy(d => d.Line)];
        DoctorCheck said = ranked.Length == 0
            ? new DoctorCheck($"Song {songName}", DoctorState.Ok, "no errors or warnings", string.Empty)
            : new DoctorCheck(
                $"Song {songName}",
                errors > 0 ? DoctorState.Missing : DoctorState.Warn,
                $"{errors} error(s), {warnings} warning(s)",
                $"First: line {ranked[0].Line}, {ranked[0].Code}: {ranked[0].Message}")
            {
                Items =
                [
                    .. ranked.Take(MostItems).Select(d => new DoctorItem(
                        d.Line, d.Severity == Severity.Error ? DoctorState.Missing : DoctorState.Warn, d.Code, d.Message)),
                ],
            };
        IReadOnlyList<(string Block, string Parameter, string Path, int Line)> named = FilesOf(doc);
        List<(string Block, string Parameter, string Path, int Line)> missing = [.. named.Where(f => !exists(f.Path))];
        DoctorCheck files = missing.Count == 0
            ? new DoctorCheck("Files the song names", DoctorState.Ok, named.Count == 0 ? "the song names no files" : $"all {named.Count} found", string.Empty)
            : new DoctorCheck(
                "Files the song names",
                DoctorState.Missing,
                $"{missing.Count} of {named.Count} missing",
                string.Join("; ", missing.Take(MostListed).Select(m => $"{m.Block}.{m.Parameter}: {m.Path}"))
                    + (missing.Count > MostListed ? $"; and {missing.Count - MostListed} more" : string.Empty))
            {
                Items = [.. missing.Take(MostItems).Select(m => new DoctorItem(m.Line, DoctorState.Missing, string.Empty, $"{m.Block}.{m.Parameter}: {m.Path}"))],
            };
        return [said, files];
    }
}
