using System.Globalization;
using System.Text;

namespace Ample.Stairway;

/// <summary>A voice of a beat of the catalogue: its name, its steps and the modifiers after it (@l-6).</summary>
/// <param name="Voice">The voice (lower case).</param>
/// <param name="Steps">The steps.</param>
/// <param name="Mods">The modifiers.</param>
public sealed record BeatVoice(string Voice, string Steps, IReadOnlyList<string> Mods);

/// <summary>
/// The pure part of the beat wizard (plan/native-studio-gaps.md I10, the twin of <c>web/lib/beat-model.mjs</c>): a beat of the built-in catalogue
/// (<c>BeatsCatalog</c>) read as voices, put on the voices of a kit, whether it fits the tempo, and the drums block it becomes.
/// </summary>
public static class BeatModel
{
    private static readonly Dictionary<string, string[]> Aliases = new(StringComparer.Ordinal)
    {
        ["kick"] = ["kick", "bd", "bassdrum", "kickdrum"],
        ["snare"] = ["snare", "sd", "snaredrum"],
        ["clap"] = ["clap", "handclap", "claps", "snare"],
        ["rim"] = ["rim", "rimshot", "sidestick", "stick", "snare"],
        ["hat"] = ["hat", "hihat", "hh", "closedhat", "chh", "closed"],
        ["openhat"] = ["open", "openhat", "ohh", "oh", "hat"],
        ["open"] = ["open", "openhat", "ohh", "oh", "hat"],
        ["ride"] = ["ride", "cymbal", "crash", "hat"],
        ["crash"] = ["crash", "cymbal", "ride"],
        ["tom"] = ["tom", "lowtom", "floortom", "hightom", "kick"],
        ["shaker"] = ["shaker", "maraca", "hat"],
        ["cowbell"] = ["cowbell", "bell", "perc"],
        ["perc"] = ["perc", "percussion", "conga", "bongo"],
        ["tambourine"] = ["tambourine", "tamb", "shaker", "hat"],
    };

    /// <summary>"kick:x...x... @l-6 hat:..x." as voices; a word that starts with @ belongs to the voice before it; the first other word ends the grid.</summary>
    /// <param name="text">The grid.</param>
    public static IReadOnlyList<BeatVoice> ParseGrid(string? text)
    {
        List<(string Voice, string Steps, List<string> Mods)> output = [];
        foreach (string word in (text ?? string.Empty).Split([' ', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries))
        {
            int colon = word.IndexOf(':', StringComparison.Ordinal);
            if (colon > 0 && char.IsAsciiLetter(word[0]) && word[..colon].All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-'))
            {
                output.Add((word[..colon].ToLowerInvariant(), word[(colon + 1)..], []));
            }
            else if (word.StartsWith('@') && output.Count > 0)
            {
                output[^1].Mods.Add(word);
            }
            else
            {
                break;
            }
        }

        return [.. output.Select(o => new BeatVoice(o.Voice, o.Steps, o.Mods))];
    }

    /// <summary>The grid a fill of the catalogue says ("snare:xxxx on the last bar" is the grid before the words), or no voices when the fill is only words.</summary>
    /// <param name="text">The fill.</param>
    public static IReadOnlyList<BeatVoice> FillGridOf(string? text) => ParseGrid(text);

    /// <summary>For each voice of a beat the voice of the kit that plays it: the same name first, then a likely alternative; null when nothing fits.</summary>
    /// <param name="beatVoices">The voices of the beat.</param>
    /// <param name="kitVoices">The voices of the kit.</param>
    public static IReadOnlyDictionary<string, string?> MapVoices(IEnumerable<string> beatVoices, IEnumerable<string> kitVoices)
    {
        Dictionary<string, string> kit = new(StringComparer.Ordinal);
        foreach (string v in kitVoices ?? []) kit.TryAdd(v.ToLowerInvariant(), v);
        Dictionary<string, string?> result = new(StringComparer.Ordinal);
        foreach (string voice in beatVoices ?? [])
        {
            string[] wanted = Aliases.TryGetValue(voice, out string[]? a) ? a : [voice];
            result[voice] = null;
            foreach (string name in wanted.Prepend(voice))
            {
                if (kit.TryGetValue(name, out string? found))
                {
                    result[voice] = found;
                    break;
                }
            }
        }

        return result;
    }

    /// <summary>The grid on the voices of a kit: two voices that land on one are put together, a voice without a place is left out and listed.</summary>
    /// <param name="entries">The voices of the beat.</param>
    /// <param name="mapping">Where each goes.</param>
    public static (string Grid, IReadOnlyList<string> Skipped) GridOnKit(IEnumerable<BeatVoice> entries, IReadOnlyDictionary<string, string?> mapping)
    {
        ArgumentNullException.ThrowIfNull(mapping);
        List<(string Voice, string Steps, List<string> Mods)> byTarget = [];
        List<string> skipped = [];
        foreach (BeatVoice e in entries ?? [])
        {
            if (!mapping.TryGetValue(e.Voice, out string? target) || target is null)
            {
                skipped.Add(e.Voice);
                continue;
            }

            int at = byTarget.FindIndex(x => x.Voice == target);
            if (at < 0) byTarget.Add((target, e.Steps, [.. e.Mods]));
            else byTarget[at] = (target, OrSteps(byTarget[at].Steps, e.Steps), byTarget[at].Mods);
        }

        string grid = string.Join(' ', byTarget.Select(e => string.Join(' ', new[] { e.Voice + ":" + e.Steps }.Concat(e.Mods))));
        return (grid, skipped);
    }

    /// <summary>Whether a beat fits a tempo: in its range, a double or half time feel, or outside.</summary>
    /// <param name="bpm">The song's tempo.</param>
    /// <param name="min">The lowest tempo of the beat.</param>
    /// <param name="max">The highest.</param>
    public static (string Kind, string Text) TempoFit(double bpm, double min, double max)
    {
        string N(double v) => v.ToString(CultureInfo.InvariantCulture);
        if (bpm <= 0 || max <= 0) return ("unknown", string.Empty);
        if (bpm >= min && bpm <= max) return ("in range", $"{N(bpm)} bpm is in the range of this beat ({N(min)}-{N(max)}).");
        if (bpm * 2 >= min && bpm * 2 <= max) return ("double", $"At {N(bpm)} bpm this feels like double time: it fits at {N(bpm * 2)} bpm played with half the hits.");
        if (bpm / 2 >= min && bpm / 2 <= max) return ("half", $"At {N(bpm)} bpm this feels like half time: it fits at {N(bpm / 2)} bpm.");
        return ("outside", $"{N(bpm)} bpm is outside the range of this beat ({N(min)}-{N(max)}). It still plays, it just may not feel right.");
    }

    /// <summary>A block name from the id of a beat: letters, digits and - only.</summary>
    /// <param name="id">The id.</param>
    public static string BlockNameOf(string? id)
    {
        StringBuilder sb = new();
        bool dash = false;
        foreach (char c in (id ?? "beat").ToLowerInvariant())
        {
            if (c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-')
            {
                sb.Append(c);
                dash = false;
            }
            else if (!dash)
            {
                sb.Append('-');
                dash = true;
            }
        }

        string name = sb.ToString().Trim('-');
        return name.Length == 0 ? "beat" : name;
    }

    /// <summary>The source of the drums block a beat becomes: the kit, the groove and the fill as patterns, the song (the groove with the fill in the last bar), swing and humanize.</summary>
    /// <param name="name">The block name.</param>
    /// <param name="kit">The kit folder, or empty for the built-in sound.</param>
    /// <param name="grid">The groove on the kit.</param>
    /// <param name="fill">The fill on the kit, or empty.</param>
    /// <param name="bar">The first bar.</param>
    /// <param name="bars">The bars.</param>
    /// <param name="swing">Swing in percent.</param>
    /// <param name="humanize">Humanize in percent.</param>
    public static string DrumsSource(string name, string kit, string grid, string fill, int bar, int bars, int swing, int humanize)
    {
        int length = Math.Max(1, bars);
        string patterns = "groove=" + grid + (fill.Length > 0 ? " / fill=" + fill : string.Empty);
        string song = fill.Length > 0 && length > 1 ? $"groove*{length - 1} fill" : $"groove*{length}";
        StringBuilder sb = new();
        sb.Append(CultureInfo.InvariantCulture, $"drums {name} at {Math.Max(1, bar)} for {length} {{\n");
        if (kit.Length > 0) sb.Append("  kit ").Append(SpeechModel.Quote(kit)).Append('\n');
        sb.Append("  patterns ").Append(patterns).Append('\n');
        sb.Append("  song ").Append(song).Append('\n');
        if (swing > 0) sb.Append(CultureInfo.InvariantCulture, $"  swing {swing}\n");
        if (humanize > 0) sb.Append(CultureInfo.InvariantCulture, $"  humanize {humanize}\n");
        return sb.Append('}').ToString();
    }

    private static string OrSteps(string a, string b)
    {
        int n = Math.Max(a.Length, b.Length);
        char[] cells = new char[n];
        for (int i = 0; i < n; i++)
        {
            char x = i < a.Length ? a[i] : '.';
            cells[i] = x != '.' ? x : i < b.Length ? b[i] : '.';
        }

        return new string(cells);
    }
}
