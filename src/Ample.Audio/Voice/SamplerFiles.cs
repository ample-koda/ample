using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Audio.Voice;

/// <summary>The files a sampler 2.0 names in its sections (zone, release-sample, sfz), so a change in one of them is a new take.</summary>
public static class SamplerFiles
{
    /// <summary>The files as they are written in the sections: the WAVs, and the SFZ file (null: none, or one of a pack, which does not change). For a key that is made
    /// without the template; what the files hold is up to the caller.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The names.</returns>
    public static (IReadOnlyList<string> Wavs, string? Sfz) Names(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (block.Type != "sampler") return ([], null);
        string[] Of(params string[] kinds) =>
        [
            .. block.Sections.Where(s => kinds.Contains(s.Kind)).Select(s => SynthFiles.Plain(s.Parameters.LastOrDefault(p => p.Name == "file")))
                .Where(v => v.Length > 0).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal),
        ];
        string? sfz = Of("sfz").FirstOrDefault(v => !v.StartsWith("pack:", StringComparison.Ordinal));
        return (Of("zone", "release-sample"), sfz);
    }

    /// <summary>The files as (plan path, content hash): the WAV of each zone and of the release sample, and for an SFZ file the file itself
    /// with everything it pulls in (#include, default_path, samples).</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="block">The block.</param>
    /// <param name="templateSections">The sections of the sampler template.</param>
    /// <returns>The files that exist; none for another block or a section the reader refuses (the renderer says why).</returns>
    public static IReadOnlyList<(string Path, string Hash)> Of(string projectRoot, BlockNode block, IReadOnlyList<SectionSpec> templateSections)
    {
        ArgumentNullException.ThrowIfNull(projectRoot);
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(templateSections);
        if (block.Type != "sampler" || block.Sections.Count == 0) return [];
        List<(string Path, string Hash)> files = [];
        try
        {
            SamplerPatch patch = SynthPatchReader.ReadSampler(block.Name, block.Sections, templateSections, SampleMath.Legacy);   // legacy: only the names of the files are read
            foreach (string name in (patch.Zones ?? []).Select(z => z.File).Concat(patch.Release is { } release ? [release.File] : []).Distinct(StringComparer.Ordinal))
            {
                string full = EngineFiles.Resolve(projectRoot, name);
                if (File.Exists(full)) files.Add((name.Replace((char)92, '/'), "sha256:" + FileHashCache.Sha256Hex(full)));
            }

            if (patch.Sfz is { } sfz && !sfz.StartsWith("pack:", StringComparison.Ordinal)   // a pack file is found by the pack resolver, not listed here
                && EngineFiles.Resolve(projectRoot, sfz) is { } sfzPath && File.Exists(sfzPath))
            {
                string folder = sfz.Replace((char)92, '/');
                int slash = folder.LastIndexOf('/');
                string prefix = slash < 0 ? string.Empty : folder[..(slash + 1)];
                files.Add((folder, "sha256:" + FileHashCache.Sha256Hex(sfzPath)));
                foreach ((string relative, string hash) in Engine.Sfz.SfzReader.UsedFiles(sfzPath, EngineFiles.ReadRootOf(projectRoot), projectJail: true)) files.Add((prefix + relative, hash));
            }
        }
        catch (Exception ex) when (ex is AmpleException or IOException or InvalidDataException)
        {
            // the renderer reports a file or section it cannot read
        }

        return [.. files.Distinct()];
    }
}
