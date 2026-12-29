namespace Ample.Audio.IO;

/// <summary>
/// Plain file writes for the few places that are not project state: the marker file inside a catalog folder the user chose to
/// make writable, and the provenance file of an import (which already runs inside a journaled command). Everything that
/// changes a project goes through the command bus instead. A link in the place of the file is replaced, never written through (finding 221).
/// </summary>
internal static class RawFiles
{
    public static void WriteText(string path, string text) => AtomicFile.ReplaceText(path, text);

    public static Task WriteTextAsync(string path, string text, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        AtomicFile.ReplaceText(path, text);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Copies <paramref name="source"/> to <paramref name="path"/>, which must not exist: into a new temporary file under a name nobody can know, then a move that
    /// never replaces (a fixed "&lt;file&gt;.tmp" was overwritten or written through, issue #1841). The temporary file is removed when anything fails.
    /// </summary>
    /// <param name="source">The file to copy.</param>
    /// <param name="path">The new file (its folder must exist).</param>
    /// <param name="cancellationToken">Cancels the copy.</param>
    public static async ValueTask CopyNewAsync(string source, string path, CancellationToken cancellationToken)
    {
        string temp;
        using (FileStream into = AtomicFile.CreateTemp(path, out temp))
        {
            try
            {
                using FileStream from = File.OpenRead(source);
                await from.CopyToAsync(into, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                into.Dispose();
                AtomicFile.TryDelete(temp);
                throw;
            }
        }

        AtomicFile.MoveOrDelete(temp, path, overwrite: false);
    }
}
