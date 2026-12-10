using System.IO;

namespace Ample.Serendipity;

/// <summary>
/// Moving a file that was just written. A virus scanner or the search indexer of Windows can hold a new file for a moment ("used by another process"), so the move of a
/// written temporary file over the real one is tried a few times with a short pause before it counts as failed. Found on the owner's PC (2026-11-25): the settings could not be saved.
/// </summary>
public static class SafeFile
{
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
