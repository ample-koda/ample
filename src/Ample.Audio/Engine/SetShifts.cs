using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>
/// What a host that knows the project says about a <c>set</c> value (<see cref="SongFacts.SetShift"/>, <see cref="ParseOptions.SetShift"/>): the semitones the set sounds from
/// its note names, for a pack by its name and for a folder of the project by the fingerprint of its wav files (<see cref="SetTuning"/>). Reads no audio, only the hashes.
/// </summary>
public static class SetShifts
{
    /// <summary>Gives the resolver of a project: (set, version) to the shift of the set in the table of that version (the step from ample 2 asks ample 3's, the step from ample 3 both).</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="ampleRoot">The AMPLE folder (installed packs), or null.</param>
    public static Func<string, int, int> Resolver(string projectRoot, string? ampleRoot = null)
    {
        ArgumentNullException.ThrowIfNull(projectRoot);
        return (set, version) =>
        {
            string value = SetTuning.CleanSet(set);
            return SetTuning.ShiftOf(value, version, () => Fingerprint(projectRoot, ampleRoot, value));
        };
    }

    // the fingerprint of the wav files of a folder, from the hashes the loader keeps too; empty when the folder cannot be read (then it is no copy of a pack)
    private static string Fingerprint(string projectRoot, string? ampleRoot, string value)
    {
        try
        {
            string full = SampleSet.ResolveFolder(projectRoot, ampleRoot, value);
            return Directory.Exists(full)
                ? SetTuning.Fingerprint(EngineFiles.FilesIn(full, "*.wav").Select(f => (Path.GetFileNameWithoutExtension(f), "sha256:" + FileHashCache.Sha256Hex(f))))
                : string.Empty;
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException)
        {
            return string.Empty;
        }
    }
}
