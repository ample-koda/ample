using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>
/// How AMPLE 0.1.32 read a word that a choice parameter does not take (spec/old-choices.json, compiled in as OldChoicesData). An ample 2 song refuses such a word in every template
/// (AMP2104); an ample 1 song keeps the reading of 0.1.32 and its migration writes the choice it was read as. A template or a choice that came after 0.1.32 is
/// strict in both versions (it has no row). Twin: web/lib/old-choices.mjs.
/// </summary>
public static class OldChoices
{
    /// <summary>How 0.1.32 read an unknown word of one parameter.</summary>
    /// <param name="Options">The choices of the parameter now.</param>
    /// <param name="Else">The choice any other word was read as; null when 0.1.32 refused it (a build error then, AMP2104 now).</param>
    /// <param name="IgnoreCase">Whether 0.1.32 compared the word without case (LIN was lin).</param>
    /// <param name="Words">Other words 0.1.32 took for a choice (linear for lin), keyed in lower case when <paramref name="IgnoreCase"/>.</param>
    /// <param name="OldOptions">The choices of 0.1.32 when they were fewer (filter type peak was lowpass then); null when they are the same.</param>
    /// <param name="UnlessParameter">A parameter that 0.1.32 did not have: a block that writes it is newer and reads the choices of now (filter model).</param>
    /// <param name="Keep">Forms the renderer reads now as 0.1.32 did (a number of a vibrato): kept as written.</param>
    /// <param name="Patterns">Forms 0.1.32 read as a choice (distortion mode 1 is hard), in order.</param>
    /// <param name="Number">A number read as a choice: the first row whose limit is above the number (null: any number).</param>
    /// <param name="Quoted">The choice any quoted value was read as (0.1.32 compared the text with its quotes, so cut enabled "off" played on).</param>
    /// <param name="Fixed">The choice every value was read as, because 0.1.32 did not read the parameter at all (map enabled).</param>
    public sealed record Rule(
        IReadOnlyList<string> Options,
        string? Else,
        bool IgnoreCase,
        IReadOnlyDictionary<string, string> Words,
        IReadOnlyList<string>? OldOptions = null,
        string? UnlessParameter = null,
        Regex? Keep = null,
        IReadOnlyList<(Regex Form, string Choice)>? Patterns = null,
        IReadOnlyList<(double? Below, string Choice)>? Number = null,
        string? Quoted = null,
        string? Fixed = null);

    private static readonly Dictionary<(string Type, string Name), Rule> Rules = Load();

    /// <summary>The types with at least one row.</summary>
    public static readonly IReadOnlySet<string> Types = Rules.Keys.Select(k => k.Type).ToHashSet(StringComparer.Ordinal);

    /// <summary>All rows of the table.</summary>
    public static IEnumerable<(string Type, string Name, Rule Rule)> All => Rules.Select(r => (r.Key.Type, r.Key.Name, r.Value));

    /// <summary>The rule of one parameter; null when 0.1.32 did not have it as a choice.</summary>
    /// <param name="type">The block type.</param>
    /// <param name="name">The parameter.</param>
    /// <returns>The rule, or null.</returns>
    public static Rule? Of(string type, string name) => Rules.TryGetValue((type, name), out Rule? rule) ? rule : null;

    /// <summary>Whether a word that a choice does not take is refused in a song of this version.</summary>
    /// <param name="version">The ample version of the song.</param>
    /// <param name="type">The block type.</param>
    /// <param name="name">The parameter.</param>
    /// <returns>True when AMP2104 applies to every word.</returns>
    public static bool Strict(int version, string type, string name) => version >= 2 || !Rules.ContainsKey((type, name));

    /// <summary>
    /// Whether a word is a form the renderer reads in every version although its choice does not list it (<see cref="Rule.Keep"/>: autotune vibrato 50,
    /// tremolo sync 3/8, curve unit oct). No choice word means the same, so an ample 2 song takes it too and the migration leaves it as written (owner, V2).
    /// </summary>
    /// <param name="type">The block type.</param>
    /// <param name="name">The parameter.</param>
    /// <param name="word">The written word, without quotes.</param>
    public static bool Keeps(string type, string name, string word) => Of(type, name)?.Keep is { } keep && keep.IsMatch(word);

    /// <summary>The choice 0.1.32 read a written word as: the word itself when the choice takes it, null when 0.1.32 refused it or had no such choice.</summary>
    /// <param name="type">The block type.</param>
    /// <param name="name">The parameter.</param>
    /// <param name="word">The written word, without quotes.</param>
    /// <param name="block">The block, when a rule depends on its other lines (<see cref="Rule.UnlessParameter"/>).</param>
    /// <param name="quoted">Whether the value was written in quotes (<see cref="Rule.Quoted"/>).</param>
    /// <returns>The choice, or null.</returns>
    public static string? ReadAs(string type, string name, string word, BlockNode? block = null, bool quoted = false)
    {
        if (Of(type, name) is not { } rule) return null;
        if (rule.Fixed is { } always) return always;
        if (quoted && rule.Quoted is { } asQuoted) return asQuoted;
        bool newer = rule.UnlessParameter is { } other && block is not null && block.Parameters.Any(p => p.Name == other);
        IReadOnlyList<string> options = !newer && rule.OldOptions is { } old ? old : rule.Options;
        if (options.Contains(word, StringComparer.Ordinal)) return word;
        if (rule.Words.TryGetValue(rule.IgnoreCase ? word.ToLowerInvariant() : word, out string? mapped)) return mapped;
        if (rule.IgnoreCase && options.FirstOrDefault(o => string.Equals(o, word, StringComparison.OrdinalIgnoreCase)) is { } folded) return folded;
        if (rule.Keep is { } keep && keep.IsMatch(word)) return word;
        foreach ((Regex form, string choice) in rule.Patterns ?? []) if (form.IsMatch(word)) return choice;
        if (rule.Number is { } rows && double.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out double n))
        {
            foreach ((double? below, string choice) in rows) if (below is not double limit || n < limit) return choice;
        }

        return rule.Else;
    }

    private static Regex Pattern(string text) => new(text, RegexOptions.None, TimeSpan.FromSeconds(1));

    private static Dictionary<(string, string), Rule> Load()
    {
        using JsonDocument doc = JsonDocument.Parse(OldChoicesData.Json);
        Dictionary<(string, string), Rule> rules = [];
        foreach (JsonProperty type in doc.RootElement.GetProperty("types").EnumerateObject())
        {
            foreach (JsonProperty p in type.Value.EnumerateObject())
            {
                JsonElement r = p.Value;
                string? otherwise = r.TryGetProperty("else", out JsonElement e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
                bool ignoreCase = r.TryGetProperty("ignoreCase", out JsonElement ic) && ic.ValueKind == JsonValueKind.True;
                Dictionary<string, string> words = new(StringComparer.Ordinal);
                if (r.TryGetProperty("words", out JsonElement w)) foreach (JsonProperty x in w.EnumerateObject()) words[x.Name] = x.Value.GetString()!;
                static string[] Strings(JsonElement a) => [.. a.EnumerateArray().Select(o => o.GetString()!)];
                rules[(type.Name, p.Name)] = new(Strings(r.GetProperty("options")), otherwise, ignoreCase, words)
                {
                    OldOptions = r.TryGetProperty("oldOptions", out JsonElement oo) ? Strings(oo) : null,
                    UnlessParameter = r.TryGetProperty("unlessParameter", out JsonElement up) ? up.GetString() : null,
                    Keep = r.TryGetProperty("keep", out JsonElement k) ? Pattern(k.GetString()!) : null,
                    Patterns = r.TryGetProperty("patterns", out JsonElement ps) ? [.. ps.EnumerateArray().Select(x => (Pattern(x[0].GetString()!), x[1].GetString()!))] : null,
                    Quoted = r.TryGetProperty("quoted", out JsonElement q) ? q.GetString() : null,
                    Fixed = r.TryGetProperty("fixed", out JsonElement fx) ? fx.GetString() : null,
                    Number = r.TryGetProperty("number", out JsonElement ns)
                        ? [.. ns.EnumerateArray().Select(x => (x[0].ValueKind == JsonValueKind.Number ? x[0].GetDouble() : (double?)null, x[1].GetString()!))]
                        : null,
                };
            }
        }

        return rules;
    }
}
