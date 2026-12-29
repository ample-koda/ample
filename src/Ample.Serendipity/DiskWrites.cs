using System.IO;

namespace Ample.Serendipity;

/// <summary>
/// What the Studio itself wrote to the files of the project. A build saves the song, and the song can change again before that save is done: then it is never clean, and the
/// look at the files (M13) took the text of that save for the work of another program. Any thread.
/// </summary>
public sealed class DiskWrites
{
    private readonly Lock gate = new();
    private readonly Dictionary<string, int> busy = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> written = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Notes that a file is being written: until the end nobody can say what is in it.</summary>
    /// <param name="path">The file.</param>
    public void Begin(string path)
    {
        string full = Path.GetFullPath(path);
        lock (gate) busy[full] = busy.GetValueOrDefault(full) + 1;
    }

    /// <summary>Notes that the writing ended.</summary>
    /// <param name="path">The file.</param>
    /// <param name="text">What is in the file now, or null when it was not written.</param>
    public void End(string path, string? text)
    {
        string full = Path.GetFullPath(path);
        lock (gate)
        {
            if (busy.GetValueOrDefault(full) > 1) busy[full]--;
            else busy.Remove(full);
            if (text is not null) written[full] = text;
        }
    }

    /// <summary>Whether a file is being written now.</summary>
    /// <param name="path">The file.</param>
    /// <returns>True while it is.</returns>
    public bool Writing(string path)
    {
        string full = Path.GetFullPath(path);
        lock (gate) return busy.ContainsKey(full);
    }

    /// <summary>Gives the text that was written last, once: from then on the asker knows it.</summary>
    /// <param name="path">The file.</param>
    /// <returns>The text, or null when nothing was written since the last time.</returns>
    public string? Take(string path)
    {
        string full = Path.GetFullPath(path);
        lock (gate) return written.Remove(full, out string? text) ? text : null;
    }
}
