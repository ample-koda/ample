using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Engine.Segments;

/// <summary>
/// The sample files the segment keys of a song name by content: a sampler's or an import-audio's file, the WAV files and settings of a sample set or kit, a
/// SoundFont and a convolution's impulse response. Found exactly as the keys find them (the engine's own resolvers: inside the project or an installed pack).
/// </summary>
public static class SampleFileList
{
    /// <summary>The most files one list holds; what is beyond it is hashed when it is played.</summary>
    public const int MaxFiles = 20_000;

    /// <summary>
    /// The sample files and folders that blocks of a song name and that are not there, as the song writes them or from the project folder, never a path of the
    /// machine. Sound packs are <see cref="Library.PackNeeds"/>' part; a path the project refuses is left to Build, which says why.
    /// </summary>
    /// <param name="doc">The song, expanded.</param>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="token">Stops it.</param>
    /// <returns>Each block with a file it misses, at most <see cref="MaxMissing"/>.</returns>
    public static IReadOnlyList<(string Block, string File)> Missing(AmpleDocument doc, string projectRoot, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(projectRoot);
        List<(string Block, string File)> missing = [];
        foreach (BlockNode block in doc.Blocks)
        {
            token.ThrowIfCancellationRequested();
            if (block.Skipped || block.Flags.Contains("disabled") || missing.Count >= MaxMissing) continue;
            string? Written(string name) => block.Parameters.FirstOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') is { Length: > 0 } value
                && !value.StartsWith("pack:", StringComparison.Ordinal) ? value : null;
            bool There(string value)
            {
                try
                {
                    string full = EngineFiles.Resolve(projectRoot, value);
                    return File.Exists(full) || Directory.Exists(full);
                }
                catch (Exception e) when (e is Ample.Core.Abstractions.AmpleException or IOException or ArgumentException)
                {
                    return true;
                }
            }

            if (block.Type is "sampler" or "import-audio" or "ambience" or "convolution" or "vocoder"
                && !(block.Type == "convolution" && block.Parameters.Any(p => p.Name == "ir" && p.Value.Trim() != "file"))
                && Written("file") is { } file && !There(file))
            {
                missing.Add((block.Name, file));
            }

            foreach (string name in SampleSet.Parameters)
            {
                if (Written(name) is { } folder && folder.Contains('/', StringComparison.Ordinal) && !DrumKitSources.IsSynth(folder)
                    && folder != DrumKits.Rusty && !There(folder))
                {
                    missing.Add((block.Name, folder));
                }
            }
        }

        return missing;
    }

    /// <summary>The most missing files one answer names.</summary>
    public const int MaxMissing = 200;

    /// <summary>The files of a song, added to a set.</summary>
    /// <param name="doc">The song, expanded.</param>
    /// <param name="spec">The language.</param>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="into">Where the full paths are added.</param>
    /// <param name="token">Stops it.</param>
    public static void Add(AmpleDocument doc, SpecData spec, string projectRoot, ISet<string> into, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(into);
        string Take(string path)
        {
            if (into.Count < MaxFiles && File.Exists(path)) into.Add(Path.GetFullPath(path));
            return string.Empty;
        }

        foreach (BlockNode block in doc.Blocks)
        {
            token.ThrowIfCancellationRequested();
            if (block.Skipped || into.Count >= MaxFiles) continue;
            try
            {
                if (StreamingInstruments.Types.Contains(block.Type))
                {
                    StreamingInstruments.SampleFilesIdentity(block, projectRoot, Take, listOnly: true);
                    if (spec.Templates.TryGetValue(block.Type, out TemplateSpec? template)) StreamingInstruments.SoundFontIdentity(block, template, projectRoot, Take);
                }
                else if (block.Type is "convolution" or "vocoder" && ImportAudioRenderer.FileOf(projectRoot, block) is { } impulse)
                {
                    Take(impulse);
                }
            }
            catch (Exception e) when (e is NotSupportedException or Ample.Core.Abstractions.AmpleException or IOException or UnauthorizedAccessException or ArgumentException)
            {
                // a block that cannot be played says why when it is played
            }
        }
    }
}
