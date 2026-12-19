using System.Globalization;
using System.IO;
using Ample.Audio.Streaming;

namespace Ample.Serendipity.Playback;

/// <summary>
/// The measures of the SoundFont twins of a project kept on disk (<see cref="TwinMeasures.Persist"/>): a twin of a gm block learns its level by a dry pass
/// of its whole take (4 to 10 s per block on Transcendence), and without this file every start of the Studio ran it again at the first Play in Pulse.
/// One line per take: its key (a SHA-256 of everything the take is made from, the font included), the divisor of the level and the two end fades.
/// </summary>
internal sealed class TwinMeasureFile
{
    /// <summary>The file in the project's private folder.</summary>
    public const string Name = "twin-measures.tsv";

    private const int MaxKept = 4096;   // a file that grows past this starts again (the next Play measures what it needs)
    private readonly string path;
    private readonly object gate = new();
    private Dictionary<string, TwinMeasure>? known;

    /// <summary>Initializes a new instance of the <see cref="TwinMeasureFile"/> class.</summary>
    /// <param name="path">The file.</param>
    public TwinMeasureFile(string path) => this.path = path;

    /// <summary>The measure kept for a take key, or null.</summary>
    /// <param name="key">The key.</param>
    /// <returns>The measure, or null.</returns>
    public TwinMeasure? Read(string key)
    {
        lock (gate)
        {
            return Known().TryGetValue(key, out TwinMeasure m) ? m : null;
        }
    }

    /// <summary>Keeps the measure of a take key (a failure to write only means the next start measures it again).</summary>
    /// <param name="key">The key.</param>
    /// <param name="measure">The measure.</param>
    public void Write(string key, TwinMeasure measure)
    {
        if (!IsKey(key)) return;
        lock (gate)
        {
            Dictionary<string, TwinMeasure> all = Known();
            all[key] = measure;
            try
            {
                if (all.Count > MaxKept)
                {
                    all.Clear();
                    all[key] = measure;
                    File.WriteAllText(path, Line(key, measure));
                }
                else
                {
                    File.AppendAllText(path, Line(key, measure));
                }
            }
            catch (IOException)
            {
                // kept in memory; the file is written again with the next measure
            }
            catch (UnauthorizedAccessException)
            {
                // a read-only project: the measures live as long as the session
            }
        }
    }

    /// <summary>Reads a file's lines into measures; a line that is not a key, a whole number and two flags is skipped.</summary>
    /// <param name="lines">The lines.</param>
    /// <returns>The measures by key (a later line wins).</returns>
    internal static Dictionary<string, TwinMeasure> Parse(IEnumerable<string> lines)
    {
        Dictionary<string, TwinMeasure> found = new(StringComparer.Ordinal);
        foreach (string line in lines)
        {
            string[] parts = line.TrimEnd('\r', '\n').Split('\t');   // a line break (also CRLF, a file edited elsewhere) is not part of the last flag
            if (parts.Length != 4 || !IsKey(parts[0])) continue;
            if (!long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out long unity)) continue;
            if (Flag(parts[2]) is not { } left || Flag(parts[3]) is not { } right) continue;
            found[parts[0]] = new TwinMeasure(unity, left, right);
        }

        return found;
    }

    /// <summary>The line of one measure.</summary>
    /// <param name="key">The key.</param>
    /// <param name="m">The measure.</param>
    /// <returns>The line with its line break.</returns>
    internal static string Line(string key, TwinMeasure m) =>
        string.Create(CultureInfo.InvariantCulture, $"{key}\t{m.Unity}\t{(m.FadeLeft ? 1 : 0)}\t{(m.FadeRight ? 1 : 0)}\n");

    // a key is what TwinMeasures.KeyOf makes: 64 upper-case hex digits
    private static bool IsKey(string key)
    {
        if (key.Length != 64) return false;
        foreach (char c in key)
        {
            if (c is not ((>= '0' and <= '9') or (>= 'A' and <= 'F'))) return false;
        }

        return true;
    }

    private static bool? Flag(string text) => text switch
    {
        "1" => true,
        "0" => false,
        _ => null,
    };

    private Dictionary<string, TwinMeasure> Known()
    {
        if (known is not null) return known;
        try
        {
            known = File.Exists(path) ? Parse(File.ReadLines(path)) : new(StringComparer.Ordinal);
        }
        catch (IOException)
        {
            known = new(StringComparer.Ordinal);
        }
        catch (UnauthorizedAccessException)
        {
            known = new(StringComparer.Ordinal);
        }

        return known;
    }
}
