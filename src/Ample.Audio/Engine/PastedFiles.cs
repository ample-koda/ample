using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>The files that a pasted text names, asked of the project that gets it (plan/block-clipboard/PLAN.md).</summary>
public static class PastedFiles
{
    /// <summary>What a project says about a path in a text from outside: only whether it stays inside and whether something is there. The file is not opened.</summary>
    /// <param name="project">The folder of the project.</param>
    /// <param name="path">The path as the text writes it.</param>
    /// <param name="set">Whether it names a folder of samples, which can also be a pack of this computer.</param>
    /// <returns>The state.</returns>
    public static BlockFileState StateOf(string project, string path, bool set)
    {
        try
        {
            string full = EngineFiles.Resolve(project, path);
            return set || File.Exists(full) || Directory.Exists(full) ? BlockFileState.There : BlockFileState.Missing;
        }
        catch (Exception ex) when (ex is AmpleException or ArgumentException or IOException or NotSupportedException or UnauthorizedAccessException)
        {
            return BlockFileState.Refused;
        }
    }
}
