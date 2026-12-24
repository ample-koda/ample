using System.Globalization;
using System.Text;

namespace Ample.Serendipity;

/// <summary>
/// The pure part of the speech panel (plan/native-studio-gaps.md I13, the twin of <c>web/app/studio/panels/speech.js</c>, <c>web/lib/speech-defaults.mjs</c> and
/// <c>web/lib/string-literal.mjs</c>): string literals, the voices and their defaults, the flite phonemes, and the changes a choice of voice or mode writes (an empty
/// value takes the line away).
/// </summary>
public static partial class SpeechModel
{
    /// <summary>The voices: the engine (and the flite voice after a colon) and their labels.</summary>
    public static readonly IReadOnlyList<(string Key, string Label)> Voices =
    [
        ("humanico", "Humanico (default)"), ("retro", "Retro"), ("flite", "Flite kal16"),
        ("flite:slt", "Flite slt (US female)"), ("flite:rms", "Flite rms (US male)"), ("flite:awb", "Flite awb (Scottish male)"),
    ];

    /// <summary>The modes.</summary>
    public static readonly IReadOnlyList<(string Key, string Label)> Modes = [("text", "Text (a sentence)"), ("words", "Words (one word per note)")];

    /// <summary>The duration policies of words mode.</summary>
    public static readonly IReadOnlyList<(string Key, string Label)> Policies = [("natural", "Natural length"), ("gate", "Cut at the note length"), ("fit", "Speed up to fit")];

    /// <summary>The leading silence choices of flite.</summary>
    public static readonly IReadOnlyList<(string Key, string Label)> LeadTrims = [("off", "Keep the pause of the voice"), ("on", "Start on the beat")];

    /// <summary>The loudness choices.</summary>
    public static readonly IReadOnlyList<(string Key, string Label)> Levels = [("matched", "Equal across engines (default)"), ("engine", "Each engine as it is"), ("peak", "Peak at -3 dBFS")];

    /// <summary>The clustergen voices of flite: text only (no phonemes).</summary>
    public static readonly IReadOnlyList<string> ClustergenVoices = ["slt", "rms", "awb"];

    /// <summary>The phonemes the flite voice knows.</summary>
    public static readonly IReadOnlyList<string> FlitePhonemes =
    [
        "IY", "IH", "EH", "AE", "AA", "AO", "UH", "UW", "AH", "AX", "ER", "EY", "AY", "OY", "OW", "AW",
        "P", "T", "K", "B", "D", "G", "S", "Z", "SH", "ZH", "F", "V", "TH", "DH", "HH", "M", "N", "NG", "L", "R", "W", "Y", "CH", "JH",
    ];

    /// <summary>The range in Hz flite sings words in, per voice.</summary>
    public static readonly IReadOnlyDictionary<string, (int Low, int High)> FliteWordsRange = new Dictionary<string, (int, int)>(StringComparer.Ordinal)
    {
        ["kal16"] = (50, 480),
        ["slt"] = (74, 650),
        ["rms"] = (55, 450),
        ["awb"] = (114, 486),
    };

    /// <summary>True when a value is one string in double quotes (whose last quote is not escaped).</summary>
    /// <param name="raw">The value.</param>
    public static bool IsQuoted(string? raw)
    {
        string t = (raw ?? string.Empty).Trim();
        if (t.Length < 2 || t[0] != '"' || t[^1] != '"') return false;
        int backslashes = 0;
        for (int i = t.Length - 2; i >= 1 && t[i] == '\\'; i--) backslashes++;
        return backslashes % 2 == 0;
    }

    /// <summary>The text inside a quoted string with its escapes resolved; anything else comes back as it is.</summary>
    /// <param name="raw">The value.</param>
    public static string Unquote(string? raw)
    {
        string t = (raw ?? string.Empty).Trim();
        if (!IsQuoted(t)) return raw ?? string.Empty;
        StringBuilder sb = new();
        string inner = t[1..^1];
        for (int i = 0; i < inner.Length; i++)
        {
            char c = inner[i];
            if (c == '\\' && i + 1 < inner.Length)
            {
                char e = inner[++i];
                sb.Append(e switch { 'n' => '\n', 't' => '\t', _ => e });
            }
            else
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
    }

    /// <summary>A text as a quoted string: backslash and quote escaped, line breaks as \n and tabs as \t, a carriage return dropped.</summary>
    /// <param name="text">The text.</param>
    public static string Quote(string? text)
    {
        StringBuilder sb = new("\"");
        foreach (char c in text ?? string.Empty)
        {
            switch (c)
            {
                case '\r': break;
                case '\\': sb.Append("\\\\"); break;
                case '"': sb.Append("\\\""); break;
                case '\n': sb.Append("\\n"); break;
                case '\t': sb.Append("\\t"); break;
                default: sb.Append(c); break;
            }
        }

        return sb.Append('"').ToString();
    }

    // the first phonemes of the list are the vowels, the only ones that take a stress digit
    private const int Vowels = 16;

    /// <summary>The first problem of a phoneme text for the flite voice (an unknown phoneme, a wrong stress digit), or null.</summary>
    /// <param name="phonemes">The phonemes, separated by spaces.</param>
    public static string? FliteProblem(string? phonemes)
    {
        foreach (string word in (phonemes ?? string.Empty).Split([' ', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries))
        {
            string symbol = word.ToUpperInvariant();
            int stress = symbol.Length > 1 && char.IsAsciiDigit(symbol[^1]) ? symbol[^1] - '0' : -1;
            if (stress > 2) return $"Unsupported stress in '{word}': use 0, 1 or 2.";
            if (stress >= 0) symbol = symbol[..^1];
            int place = FlitePhonemes.ToList().IndexOf(symbol);
            if (place < 0) return $"'{word}' is not a phoneme of the flite voice.";
            if (stress >= 0 && place >= Vowels) return $"Stress is only valid on vowels: '{word}'.";
        }

        return null;
    }

    /// <summary>The voice key of a block (flite:slt for a clustergen voice, else the engine).</summary>
    /// <param name="engine">The engine as written (no quotes).</param>
    /// <param name="voice">The flite voice as written.</param>
    public static string VoiceKey(string engine, string voice) => engine == "flite" && ClustergenVoices.Contains(voice) ? "flite:" + voice : engine;

    /// <summary>
    /// The changes a new voice writes (the web's choice onCommit for the voice): the engine; for flite the voice line (kal16 has none); a clustergen voice drops a pitch
    /// that only belonged to another voice and the phonemes (the text comes back); flite kal16 gets its lower pitch; another engine drops the flite-only lines.
    /// </summary>
    /// <param name="key">The voice key chosen.</param>
    /// <param name="written">The block's parameters as written.</param>
    /// <param name="usePhonemes">Whether the phonemes are in use.</param>
    /// <param name="textDraft">The text to bring back when the phonemes go.</param>
    public static IReadOnlyList<(string Name, string Value)> VoiceChanges(string key, IReadOnlyDictionary<string, string> written, bool usePhonemes, string textDraft)
    {
        ArgumentNullException.ThrowIfNull(written);
        string[] parts = (key ?? "humanico").Split(':');
        string engine = parts[0], voice = parts.Length > 1 ? parts[1] : "kal16";
        List<(string, string)> items = [("engine", Quote(engine))];
        double pitch = Number(written.GetValueOrDefault("pitch_hz")), range = Number(written.GetValueOrDefault("pitch_range"));
        bool clustergen = engine == "flite" && ClustergenVoices.Contains(voice);
        if (engine == "flite")
        {
            if (clustergen) items.Add(("voice", Quote(voice)));
            else if (written.ContainsKey("voice")) items.Add(("voice", string.Empty));
        }

        if (clustergen)
        {
            if (pitch is 95 or 105) items.Add(("pitch_hz", string.Empty));
            if (range == 11) items.Add(("pitch_range", string.Empty));
            if (usePhonemes)
            {
                items.Add(("phonemes", string.Empty));
                if (textDraft.Length > 0) items.Add(("text", Quote(textDraft)));
            }
        }

        if (engine == "flite" && !clustergen && (double.IsNaN(pitch) || pitch == 105)) items.Add(("pitch_hz", "95 Hz"));
        if (engine != "flite")
        {
            if (pitch == 95) items.Add(("pitch_hz", "105 Hz"));
            if (written.ContainsKey("voice")) items.Add(("voice", string.Empty));
            if (written.ContainsKey("pitch_range")) items.Add(("pitch_range", string.Empty));
            foreach (string name in new[] { "lead_trim", "pause_scale", "brightness", "lexicon", "spell" })
            {
                if (written.ContainsKey(name)) items.Add((name, string.Empty));
            }

            // the tags in the text belong to flite as well: the words stay, the tags go (Undo brings them back)
            if (written.TryGetValue("text", out string? said) && SafeRegex.IsMatch(FliteTags(), said)) items.Add(("text", SafeRegex.Replace(FliteTags(), said, string.Empty)));
        }

        return items;
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"</?(pitch|rate|range|emph|break)(?![A-Za-z0-9])[^<>]*>", System.Text.RegularExpressions.RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial System.Text.RegularExpressions.Regex FliteTags();

    /// <summary>The changes words mode writes when the phonemes are in use: the phonemes go and the text draft comes back.</summary>
    /// <param name="mode">The mode chosen.</param>
    /// <param name="usePhonemes">Whether the phonemes are in use.</param>
    /// <param name="textDraft">The text draft.</param>
    public static IReadOnlyList<(string Name, string Value)> ModeChanges(string mode, bool usePhonemes, string textDraft)
    {
        List<(string, string)> items = [("mode", Quote(mode))];
        if (mode == "words" && usePhonemes)
        {
            items.Add(("phonemes", string.Empty));
            if (textDraft.Length > 0) items.Add(("text", Quote(textDraft)));
        }

        return items;
    }

    /// <summary>The changes of the text field: the field in use is written and the other one taken away (the renderer refuses both); an empty field takes its line away.</summary>
    /// <param name="usePhonemes">Whether the phonemes are in use.</param>
    /// <param name="value">The text of the field.</param>
    public static IReadOnlyList<(string Name, string Value)> FieldChanges(bool usePhonemes, string value)
    {
        (string used, string other) = usePhonemes ? ("phonemes", "text") : ("text", "phonemes");
        if (string.IsNullOrEmpty(value)) return [(used, string.Empty)];
        return [(used, Quote(value)), (other, string.Empty)];
    }

    private static double Number(string? text)
    {
        string t = new([.. (text ?? string.Empty).Where(c => char.IsAsciiDigit(c) || c is '.' or '-')]);
        return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : double.NaN;
    }
}
