using System.Globalization;

namespace Ample.Stairway;

/// <summary>
/// The rest of the step editor's model (plan/native-studio-gaps.md F7, the twin of the web's <c>web/lib/stepseq-model.js</c>): the velocity of a step, the length of a
/// voice, a pattern that says exactly a named one, the voice map and the choke rules of a drums block, and the voices of the built-in sound.
/// </summary>
public static partial class StepPatterns
{
    /// <summary>The voices of the built-in drum sound (the names of the engine, as the web's BUILTIN_KIT).</summary>
    public static readonly IReadOnlyList<string> BuiltInVoices = ["kick", "snare", "hat", "openhat", "clap", "rim", "tom", "lowtom", "hightom", "crash"];

    /// <summary>The velocity of a cell from 0 (rest) to 9: a ghost o is 4, a hit x 7, an accent X 9, a digit itself.</summary>
    /// <param name="cell">The cell.</param>
    public static int VelocityOf(char cell) => cell switch
    {
        >= '1' and <= '9' => cell - '0',
        'o' => 4,
        'x' => 7,
        'X' => 9,
        _ => 0,
    };

    /// <summary>A grid with one step set to a velocity from 0 (a rest) to 9.</summary>
    /// <param name="steps">The grid.</param>
    /// <param name="index">The step.</param>
    /// <param name="level">The velocity (0 a rest).</param>
    /// <param name="width">The steps of the grid.</param>
    public static string WithVelocity(string steps, int index, int level, int width)
    {
        char[] cells = Full(steps, width).ToCharArray();
        if (index < 0 || index >= width) return new string(cells);
        cells[index] = level <= 0 ? '.' : (char)('0' + Math.Min(9, level));
        return new string(cells);
    }

    /// <summary>A voice with a new length (1 to the width): the grid keeps its first cells and repeats them, as the engine plays a shorter grid.</summary>
    /// <param name="voice">The voice.</param>
    /// <param name="length">The new length.</param>
    /// <param name="width">The steps of the grid.</param>
    public static DrumVoice WithLength(DrumVoice voice, int length, int width)
    {
        ArgumentNullException.ThrowIfNull(voice);
        int n = Math.Clamp(length, 1, Math.Max(1, width));
        return voice with { Length = n, Steps = Full(voice.Steps[..Math.Min(n, voice.Steps.Length)], width) };
    }

    /// <summary>The name of a named pattern when the voices say exactly that (only with a grid of 16 steps, the width of the names), else null.</summary>
    /// <param name="voices">The voices.</param>
    /// <param name="width">The steps of the grid.</param>
    public static string? NameOf(IReadOnlyList<DrumVoice> voices, int width)
    {
        ArgumentNullException.ThrowIfNull(voices);
        if (width != 16) return null;
        string text = FormatDrums(voices.Select(v => v with { Steps = Full(v.Steps[..Math.Min(v.Length, v.Steps.Length)], width), Length = width }));
        foreach (KeyValuePair<string, string> named in Named)
        {
            if (named.Value == text) return named.Key;
        }

        return null;
    }

    /// <summary>The voices a pattern uses that the kit does not have.</summary>
    /// <param name="voices">The voices.</param>
    /// <param name="files">The voices of the kit (lower case names without .wav).</param>
    public static IReadOnlyList<string> MissingVoices(IEnumerable<DrumVoice> voices, IEnumerable<string> files)
    {
        HashSet<string> have = new(files ?? [], StringComparer.Ordinal);
        return [.. (voices ?? []).Select(v => v.Name).Where(n => !have.Contains(n))];
    }

    /// <summary>Reads the <c>map</c> of a drums block ("voice:folder/sample;…", no extension) into the voice (lower case) and its target.</summary>
    /// <param name="text">The text of the map parameter.</param>
    public static IReadOnlyDictionary<string, string> ParseVoiceMap(string? text)
    {
        Dictionary<string, string> map = new(StringComparer.Ordinal);
        foreach (string rule in (text ?? string.Empty).Trim().Trim('"').Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int colon = rule.IndexOf(':', StringComparison.Ordinal);
            string voice = (colon < 0 ? rule : rule[..colon]).Trim().ToLowerInvariant();
            map[voice] = colon < 0 ? rule.Trim() : rule[(colon + 1)..].Trim();
        }

        return map;
    }

    /// <summary>
    /// The project path of the WAV that would play for a voice: a mapped entry wins over the kit; empty when no single file can be named (no kit, a <c>pack:</c> value,
    /// or an .sfz kit, which has no <c>voice.wav</c> to preview).
    /// </summary>
    /// <param name="voice">The voice.</param>
    /// <param name="map">The voice map.</param>
    /// <param name="kit">The kit folder.</param>
    public static string VoiceSamplePath(string voice, IReadOnlyDictionary<string, string> map, string? kit)
    {
        ArgumentNullException.ThrowIfNull(map);
        if (map.TryGetValue(voice, out string? mapped) && mapped.Length > 0) return mapped.StartsWith("pack:", StringComparison.Ordinal) ? string.Empty : mapped + ".wav";
        string folder = (kit ?? string.Empty).Trim().Trim('"');
        return folder.Length > 0 && !folder.StartsWith("pack:", StringComparison.Ordinal) && !folder.EndsWith(".sfz", StringComparison.OrdinalIgnoreCase)
            ? folder + "/" + voice + ".wav"
            : string.Empty;
    }

    /// <summary>Reads the <c>choke</c> of a drums block ("voice:closer,closer;…") into the voice (lower case) and the voices that cut it.</summary>
    /// <param name="text">The text of the choke parameter.</param>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> ParseChoke(string? text)
    {
        Dictionary<string, IReadOnlyList<string>> rules = new(StringComparer.Ordinal);
        foreach (string rule in (text ?? string.Empty).Trim().Trim('"').Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int colon = rule.IndexOf(':', StringComparison.Ordinal);
            string voice = (colon < 0 ? rule : rule[..colon]).Trim().ToLowerInvariant();
            string closers = colon < 0 ? string.Empty : rule[(colon + 1)..];
            rules[voice] = [.. closers.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(c => c.ToLowerInvariant())];
        }

        return rules;
    }

    /// <summary>Writes choke rules back: the voices in a fixed (ordinal) order, a voice without closers left out.</summary>
    /// <param name="rules">The rules.</param>
    public static string FormatChoke(IReadOnlyDictionary<string, IReadOnlyList<string>> rules) => string.Join(';', (rules ?? new Dictionary<string, IReadOnlyList<string>>())
        .Where(r => r.Value.Count > 0)
        .OrderBy(r => r.Key, StringComparer.Ordinal)
        .Select(r => r.Key + ":" + string.Join(',', r.Value)));

    /// <summary>The choke rules with the closers of one voice replaced (none: the rule goes).</summary>
    /// <param name="rules">The rules.</param>
    /// <param name="voice">The voice that is cut.</param>
    /// <param name="typed">The closers as typed, comma separated.</param>
    public static string WithChoke(IReadOnlyDictionary<string, IReadOnlyList<string>> rules, string voice, string? typed)
    {
        ArgumentNullException.ThrowIfNull(rules);
        Dictionary<string, IReadOnlyList<string>> next = new(rules, StringComparer.Ordinal);
        string[] closers = [.. (typed ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(c => c.ToLowerInvariant())];
        if (closers.Length > 0) next[voice] = closers;
        else next.Remove(voice);
        return FormatChoke(next);
    }

    /// <summary>A whole number typed into a voice field, kept inside its range; a text that is no number gives the fallback.</summary>
    /// <param name="typed">The text.</param>
    /// <param name="min">The lowest value.</param>
    /// <param name="max">The highest value.</param>
    /// <param name="fallback">The value for a text that is no number.</param>
    public static int Typed(string? typed, int min, int max, int fallback)
    {
        string text = (typed ?? string.Empty).Trim();
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) || !double.IsFinite(value)) return fallback;
        return (int)Math.Clamp(Math.Round(value), min, max);
    }
}
