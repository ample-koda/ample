using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// Z89: a block whose sample folder is not found builds and plays the built-in sound without a word. The Studio says so in the problem list, by the same lookup
/// the build uses (<see cref="SampleSet.FolderOf(string?, string?, BlockNode)"/>).
/// </summary>
public static class SampleSetWarnings
{
    private static readonly string[] Types = ["drums", "guitar", "bass", "piano"];

    /// <summary>Gives a warning for each block that names a sample folder the build will not find.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="projectRoot">The project folder.</param>
    /// <returns>The warnings.</returns>
    public static IReadOnlyList<Diagnostic> For(AmpleDocument doc, string projectRoot)
    {
        ArgumentNullException.ThrowIfNull(doc);
        List<Diagnostic> found = [];
        foreach (BlockNode block in doc.Blocks.Where(b => !b.Skipped && Types.Contains(b.Type) && b.Type != "drums"))   // a missing drum kit is AMP1129 (DrumPreflight)
        {
            Parameter? named = block.Parameters.FirstOrDefault(p => SampleSet.Parameters.Contains(p.Name) && IsFolder(p.Value));
            if (named is null || SampleSet.FolderOf(projectRoot, null, block) is not null) continue;
            string folder = named.Value.Trim().Trim('"');
            found.Add(new Diagnostic(
                "AMP5350", Severity.Warning, block.Line + 1, 1, 1,
                $"Block \"{block.Name}\": the sample folder \"{folder}\" is not found; the built-in sound plays instead.",
                "Check the path, put WAV files in the folder, or install the pack it names.", null, null));
        }

        return found;
    }

    // a value with a slash names a folder; "kit/tape" is the built-in kit, and an expression is not a path
    private static bool IsFolder(string value)
    {
        string bare = value.Trim().Trim('"');
        return bare.Contains('/', StringComparison.Ordinal) && !bare.Contains('(', StringComparison.Ordinal) && bare != "kit/tape";
    }
}
