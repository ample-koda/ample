using System.IO;

namespace Ample.Serendipity;

/// <summary>
/// Moving a file that was just written. A virus scanner or the search indexer of Windows can hold a new file for a moment ("used by another process"), so the move of a
/// written temporary file over the real one is tried a few times with a short pause before it counts as failed. Found on the owner's PC (2026-11-25): the settings could not be saved.
/// </summary>
public static class SafeFile
{
    /// <summary>
    /// Replaces a file with UTF-8 text (no byte order mark): a temporary file of <see cref="Ample.Audio.IO.AtomicFile.WriteTemp"/> (a random name, created
    /// exclusively, so a link at a fixed temporary name is never written through, issue #2546), then <see cref="MoveOver"/>. The temporary file is removed on failure.
    /// </summary>
    /// <param name="path">The file (its folder must exist).</param>
    /// <param name="text">The text.</param>
    public static void Replace(string path, string text) => MoveTemp(Ample.Audio.IO.AtomicFile.WriteTempText(path, text), path);

    /// <summary>Replaces a file with bytes, as <see cref="Replace(string, string)"/> does with text.</summary>
    /// <param name="path">The file (its folder must exist).</param>
    /// <param name="data">The bytes.</param>
    public static void Replace(string path, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        MoveTemp(Ample.Audio.IO.AtomicFile.WriteTemp(path, data), path);
    }

    private static void MoveTemp(string temp, string path)
    {
        try
        {
            MoveOver(temp, path);
        }
        catch
        {
            Ample.Audio.IO.AtomicFile.TryDelete(temp);
            throw;
        }
    }

    /// <summary>The number of tries.</summary>
    public const int Tries = 6;

    /// <summary>Moves a file over another, trying again a few times while another process holds it (at most about half a second in all).</summary>
    /// <param name="from">The file to move.</param>
    /// <param name="to">Where it goes (replaced when it is there).</param>
    /// <param name="pause">Waits between two tries (a test passes its own).</param>
    /// <exception cref="IOException">The last try failed.</exception>
    public static void MoveOver(string from, string to, Action<int>? pause = null)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(from, to, overwrite: true);
                return;
            }
            catch (IOException) when (attempt < Tries && File.Exists(from))
            {
                (pause ?? (ms => Thread.Sleep(ms)))(attempt * 30);   // 30, 60, 90, 120, 150 ms: the scanner lets go quickly
            }
        }
    }
}
