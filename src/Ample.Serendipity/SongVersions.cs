using System.Globalization;
using System.Text.RegularExpressions;

namespace Ample.Serendipity;

/// <summary>
/// The names of songs that get one by themselves: the next version of a song (song_2, song_3 ...), as on the web (web/lib/next-version.mjs; spec-tests/nectar/next-version.json
/// holds both), and a new song that has no name yet (untitled-1, untitled-2 ...).
/// </summary>
public static partial class SongVersions
{
    /// <summary>What the name of a song without a name begins with.</summary>
    public const string Unnamed = "untitled-";

    [GeneratedRegex(@"^(.+)_(\d{1,6})\z", RegexOptions.CultureInvariant)]
    private static partial Regex Numbered();

    /// <summary>Gives the name of a new version. It goes on from the highest version that is there, so one that was deleted in the middle does not come back under a later song.</summary>
    /// <param name="name">The name of the song without its extension.</param>
    /// <param name="taken">The names beside it, without the extension.</param>
    /// <returns>The name.</returns>
    public static string Next(string name, IEnumerable<string> taken)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(taken);
        Match number = Numbered().Match(name);
        int own = number.Success ? int.Parse(number.Groups[2].ValueSpan, CultureInfo.InvariantCulture) : 1;   // at most six digits
        string stem = own >= 2 ? number.Groups[1].Value : name;
        int highest = own >= 2 ? own : 1;
        foreach (string other in taken)
        {
            if (!other.StartsWith(stem + "_", StringComparison.OrdinalIgnoreCase)) continue;
            string tail = other[(stem.Length + 1)..];
            if (tail.Length is > 0 and <= 6 && tail.All(char.IsAsciiDigit)) highest = Math.Max(highest, int.Parse(tail, CultureInfo.InvariantCulture));
        }

        return stem + "_" + (highest + 1).ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Gives the first free name of a song that has none yet.</summary>
    /// <param name="exists">Whether a name (without the extension) is taken.</param>
    /// <returns>The name.</returns>
    public static string FreeUnnamed(Func<string, bool> exists)
    {
        ArgumentNullException.ThrowIfNull(exists);
        for (int i = 1; ; i++)
        {
            string name = Unnamed + i.ToString(CultureInfo.InvariantCulture);
            if (!exists(name)) return name;
        }
    }
}

/// <summary>A song that was made at once and has no name of its own yet: the first save asks for one.</summary>
public sealed class UnnamedSong
{
    /// <summary>Gets or sets the full path of the file.</summary>
    public string Path { get; set; } = string.Empty;

    /// <summary>Gets or sets the hash of the text it was made with: a song that still has it was never changed.</summary>
    public string Hash { get; set; } = string.Empty;
}
