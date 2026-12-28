namespace Ample.VisualStudio.Remote;

/// <summary>
/// Which files go between a server and the local copy: the kinds an AMPLE project is made of, named one by one. Everything else stays where it is, because MSBuild and
/// Visual Studio read files by their name alone (<c>Directory.Build.targets</c> runs commands at the next build): a list of names to refuse is never complete.
/// </summary>
public static class SyncedFiles
{
    private static readonly HashSet<string> Kinds = new(System.StringComparer.OrdinalIgnoreCase)
    {
        // songs and what they are written with
        ".amplet", ".amplec", ".module", ".ampleseq", ".seq", ".ampletracker", ".ampledrum", ".lyr", ".lrc", ".amplelrc", ".chords", ".chordpro",
        // sound, notes and instruments
        ".wav", ".mp3", ".flac", ".ogg", ".m4a", ".aif", ".aiff", ".mid", ".midi", ".sf2", ".sf3", ".sfz",
        // modules of other trackers
        ".mod", ".nst", ".m15", ".stk", ".wow", ".s3m", ".xm", ".it", ".mptm",
        // notes, tables and pictures next to them
        ".txt", ".md", ".json", ".csv", ".tsv", ".png", ".jpg", ".jpeg", ".webp", ".gif", ".pdf",
    };

    // a licence or a read-me next to samples often has no ending
    private static readonly HashSet<string> Bare = new(System.StringComparer.OrdinalIgnoreCase) { "LICENSE", "LICENCE", "COPYING", "NOTICE", "README", "CREDITS", "AUTHORS" };

    // files with a kind of the list that a build tool or Visual Studio reads by itself
    private static readonly HashSet<string> OfTools = new(System.StringComparer.OrdinalIgnoreCase)
    {
        "global.json", "CMakeLists.txt", "CMakePresets.json", "CMakeUserPresets.json", "vcpkg.json",
    };

    private static readonly HashSet<string> Devices = new(System.StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>Whether a file belongs to an AMPLE project.</summary>
    /// <param name="relative">The path in the project, with '/'.</param>
    /// <returns>False for a kind of file AMPLE does not use, a hidden name at any depth, the short name of another file (NAME~1) and a device name.</returns>
    public static bool Takes(string relative)
    {
        string[] parts = relative.Split('/');
        if (parts.Any(p => p.Length == 0 || p[0] == '.' || IsShortName(p) || Devices.Contains(p.Split('.')[0].TrimEnd(' ')))) return false;
        string name = parts[parts.Length - 1];
        int dot = name.LastIndexOf('.');
        if (dot < 0) return Bare.Contains(name);
        return Kinds.Contains(name.Substring(dot)) && !OfTools.Contains(name) && !name.EndsWith(".vs.json", System.StringComparison.OrdinalIgnoreCase);
    }

    // Windows finds a file by its short name too: AMPLER~1 is .amplerm
    private static bool IsShortName(string part)
    {
        int tilde = part.IndexOf('~');
        while (tilde >= 0)
        {
            if (tilde + 1 < part.Length && part[tilde + 1] >= '0' && part[tilde + 1] <= '9') return true;
            tilde = part.IndexOf('~', tilde + 1);
        }

        return false;
    }
}
