namespace Ample.Serendipity;

/// <summary>The file a sequence that was kept in the song is written to (plan NT10); the text of the song itself is changed by <see cref="Ample.Language.EmbeddedSequence"/>.</summary>
public static class SequenceExtract
{
    /// <summary>The file a sequence is extracted to when the person does not choose one: <c>sequences/</c> and the name of the block.</summary>
    /// <param name="block">The block name.</param>
    /// <returns>The project path.</returns>
    public static string DefaultPath(string block) => "sequences/" + block + ".ampleseq";

    /// <summary>
    /// Whether a path may be the file of an extracted sequence: relative, not private, ending in <c>.ampleseq</c> or <c>.seq</c>, as the web sequencer asks it
    /// (it trims leading slashes first). The project check itself (links, escaping) is <c>ProjectPath.Resolve</c> where the file is written.
    /// </summary>
    /// <param name="path">The path as typed or made.</param>
    /// <returns>True when it is acceptable.</returns>
    public static bool IsSequencePath(string path) =>
        !string.IsNullOrWhiteSpace(path) && !System.IO.Path.IsPathRooted(path)
        && (path.EndsWith(".ampleseq", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".seq", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Gives a path that does not exist yet: the path itself, or the same with <c>-2</c>, <c>-3</c> ... before the extension.
    /// Never an existing file, so an extract never overwrites one.
    /// </summary>
    /// <param name="path">The wanted path.</param>
    /// <param name="exists">Tells whether a path is taken.</param>
    /// <returns>A free path, or null when the first 99 are taken.</returns>
    public static string? FreeName(string path, Func<string, bool> exists) => Ample.Audio.IO.NewProjectFile.FreeName(path, exists);

    /// <summary>
    /// Writes the text of an extracted sequence to a NEW file of the project: the wanted path, or the first free one (<see cref="FreeName"/>). The path is resolved with
    /// <c>ProjectPath.Resolve</c> before and after the folder is made (a link that leads out of the project is refused), the private folder is refused, the text goes to a temporary
    /// file first, and an existing file is never replaced.
    /// </summary>
    /// <param name="root">The folder of the project.</param>
    /// <param name="wanted">The wanted project path.</param>
    /// <param name="text">The text of the sequence.</param>
    /// <param name="error">Why nothing was written, or null.</param>
    /// <returns>The project path that was written, or null.</returns>
    public static string? WriteNewFile(string root, string wanted, string text, out string? error) =>
        Ample.Audio.IO.NewProjectFile.Write(root, wanted, text, IsSequencePath, out error);
}
