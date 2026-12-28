using System.Collections.Concurrent;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>
/// Whether a <c>&lt;control&gt;</c> in an SFZ file of a block moves its keys (<see cref="SfzKeys"/>). It finds the files as the build does and asks the reader of the build itself, so what a
/// migration says is what is heard.
/// </summary>
public static class SfzOffsets
{
    /// <summary>
    /// Gives what a host that knows the project says about the SFZ files of a block (<see cref="SongFacts.SfzOffsets"/>). It reads every file once, so make a new one for every parse or migration.
    /// </summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="ampleRoot">The AMPLE folder (installed packs), or null.</param>
    /// <returns>True or false, or null when a file is missing or cannot be read.</returns>
    public static Func<BlockNode, bool?> Resolver(string projectRoot, string? ampleRoot = null)
    {
        ArgumentNullException.ThrowIfNull(projectRoot);
        ConcurrentDictionary<string, bool?> known = new(StringComparer.Ordinal);
        return block =>
        {
            ArgumentNullException.ThrowIfNull(block);
            bool unread = false;
            try
            {
                IReadOnlyList<string> files = SfzKeys.Files(block);
                if (block.Type == "sequencer")
                {
                    if (SequencerBends.TextOf(projectRoot, block) is not { } text) return null;
                    files = [.. SequenceFile.Parse(text).Channels.Select(c => c.Get("set")).Where(SampleSet.IsSfz)];
                }

                foreach (string file in files)
                {
                    if (known.GetOrAdd(file, f => Moves(projectRoot, ampleRoot, f)) is not { } moves) unread = true;
                    else if (moves) return true;
                }
            }
            catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException)
            {
                return null;
            }

            return unread ? null : false;
        };
    }

    private static bool? Moves(string projectRoot, string? ampleRoot, string file)
    {
        try
        {
            string full = SampleSet.ResolveFolder(projectRoot, ampleRoot, file);
            return File.Exists(full)
                ? Sfz.SfzReader.MovesKeys(full, SampleSet.JailRoot(projectRoot, ampleRoot, file), !file.StartsWith("pack:", StringComparison.Ordinal))
                : null;
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
