using System.IO;
using Ample.Audio.IO;
using Ample.Core.Abstractions;

namespace Ample.Serendipity;

/// <summary>The voices a drums block can play and where their sound is (plan/native-studio-gaps.md F7, the web's kit list of <c>web/app/stepseq.js</c>).</summary>
/// <param name="Voices">The voices offered (the WAV names of the kit folder, lower case, or the built-in sound's).</param>
/// <param name="BuiltIn">True when the kit is not a folder of the project with WAV files: the built-in sound plays the grid (no pan or tune).</param>
/// <param name="Listed">True when the voices are the files of the kit (then a voice of the pattern that is not among them is missing).</param>
public sealed record DrumKit(IReadOnlyList<string> Voices, bool BuiltIn, bool Listed);

/// <summary>Reads the kit folder of a drums block and plays one of its samples (Listen).</summary>
public static class DrumKitVoices
{
    /// <summary>The largest sample Listen reads (a drum hit is small; a bigger file is not read into memory).</summary>
    public const long MaxListenBytes = 32L * 1024 * 1024;

    /// <summary>The voices of a kit: the WAV files of its folder in the project, the built-in voices when the kit is no such folder.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="kit">The kit parameter as written.</param>
    public static DrumKit Of(string projectRoot, string? kit)
    {
        string folder = (kit ?? string.Empty).Trim().Trim('"').Trim();
        if (folder.StartsWith("pack:", StringComparison.Ordinal) || folder.EndsWith(".sfz", StringComparison.OrdinalIgnoreCase))
        {
            return new DrumKit(StepEditors.CommonVoices, false, false);   // an installed pack or an .sfz kit: its voices are not files of a folder
        }

        if (folder.Length == 0 || ResolveInside(projectRoot, folder) is not { } full || !Directory.Exists(full)) return new DrumKit(StepPatterns.BuiltInVoices, true, false);
        try
        {
            List<string> voices = [.. Directory.EnumerateFiles(full, "*.wav", SearchOption.TopDirectoryOnly)
                .Select(f => Path.GetFileNameWithoutExtension(f).ToLowerInvariant())
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
                .Take(256)];
            return voices.Count == 0 ? new DrumKit(StepPatterns.BuiltInVoices, true, false) : new DrumKit(voices, false, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new DrumKit(StepPatterns.BuiltInVoices, true, false);
        }
    }

    /// <summary>Reads the sample a voice plays (a project path from <see cref="StepPatterns.VoiceSamplePath"/>); null when it is not there, leaves the project or is too big.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="path">The project path of the WAV.</param>
    public static byte[]? ReadSample(string projectRoot, string path)
    {
        if (string.IsNullOrWhiteSpace(path) || ProjectPath.IsPrivate(path)) return null;
        if (ResolveInside(projectRoot, path) is not { } full) return null;
        try
        {
            FileInfo info = new(full);
            if (!info.Exists || info.Length > MaxListenBytes) return null;
            return File.ReadAllBytes(full);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // a path of the project, or null when it leaves the project (also through a link)
    private static string? ResolveInside(string projectRoot, string relative)
    {
        try
        {
            return ProjectPath.Resolve(new PhysicalFileSystem(), projectRoot, relative);
        }
        catch (Exception ex) when (ex is ArgumentException or UnauthorizedAccessException or IOException or NotSupportedException or AmpleException)
        {
            return null;
        }
    }
}
