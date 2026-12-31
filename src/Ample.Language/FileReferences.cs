using System.Text;
using System.Text.RegularExpressions;
using Ample.Core.Abstractions;

namespace Ample.Language;

/// <summary>
/// Changes the files a text names, and nothing else. A word is a file only where the language reads a file: the value of a setting that names one, an import, a
/// module after <c>use</c>, or a value that is exactly the path. A comment, a title, a text in quotes and a connection (<c>-&gt; audio</c>) stay as they are.
/// Remix has a twin, <c>web/remix/lite-references.mjs</c>; both read the examples of <c>spec-tests/package-names/cases.json</c>.
/// </summary>
public static partial class FileReferences
{
    private const string Component = ".amplec", Module = ".module";

    /// <summary>
    /// The settings and section options that name a file or a folder of sounds. <c>TxReviewTests</c> compares it with the templates.
    /// </summary>
    public static readonly IReadOnlySet<string> Settings = new HashSet<string>(StringComparer.Ordinal)
    {
        "file", "files", "set", "kit", "fallback", "source", "sample", "samples", "table", "tuning", "map", "voice_sample", "wavetable-bank", "terrain", "six-op-bank",
        "source-file", "variant-file",
    };

    /// <summary>The words before a title or a text of the person, which is never a file, also not when it reads like one.</summary>
    internal static readonly IReadOnlySet<string> Titles = new HashSet<string>(StringComparer.Ordinal) { "composition", "project", "title", "section", "label", "text" };

    /// <summary>Whether a file of a package is a text that names files: a song, a module, a component file, a sequence or a drum voice.</summary>
    /// <param name="path">The path.</param>
    /// <returns>True when it is.</returns>
    public static bool NamesFiles(string path) =>
        Extension(path).ToLowerInvariant() is ".amplet" or Component or Module or ".ampleseq" or ".seq" or ".ampledrum";

    // ".wav" of samples/kick.wav, or nothing; the language library reads no files, so it has no System.IO
    private static string Extension(string path)
    {
        int dot = path.LastIndexOf('.');
        return dot < 0 || dot == path.Length - 1 || path.AsSpan(dot).IndexOfAny('/', '\\') >= 0 ? string.Empty : path[dot..];
    }

    /// <summary>The files and folders of a list that a text names.</summary>
    /// <param name="text">The text.</param>
    /// <param name="paths">The files and folders.</param>
    /// <returns>Those the text names.</returns>
    public static IReadOnlySet<string> Named(string text, IEnumerable<string> paths)
    {
        HashSet<string> hits = new(StringComparer.Ordinal);
        Walk(text, [.. paths.Select(path => (path, path))], long.MaxValue, hits);
        return hits;
    }

    /// <summary>Applies the changes to a text, in one pass: a reference that was changed is not changed again.</summary>
    /// <param name="text">The text.</param>
    /// <param name="changes">What the text says and what it must say, the longest first; a folder stands for a sample set.</param>
    /// <param name="maxGrowth">The most characters that are added in all (security finding 219).</param>
    /// <returns>The text with the changes.</returns>
    /// <exception cref="AmpleException">AMP5421 when the text would grow by more than <paramref name="maxGrowth"/>.</exception>
    public static string Rewrite(string text, IReadOnlyList<(string Old, string New)> changes, long maxGrowth) => Walk(text, changes, maxGrowth, []);

    private static string Walk(string text, IReadOnlyList<(string Old, string New)> changes, long maxGrowth, HashSet<string> hits)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(changes);
        Dictionary<string, string> found = new(StringComparer.Ordinal);
        foreach ((string old, string now) in changes) found.TryAdd(old, now);
        if (found.Count == 0) return text;
        HashSet<int> lengths = [.. found.Keys.Select(old => old.Length)];

        string[] lines = text.Split('\n');
        string[] code = Comments.BlankBlocks(text, out _).Split('\n');   // the same places, without the comments of more lines
        long grown = 0;
        Stack<bool> maps = new();   // for every open brace, whether it is the value of a setting that names files (map { ... })
        for (int i = 0; i < lines.Length; i++)
        {
            string line = Comments.WithoutTrailing(code[i]);
            if (line.Length == 0) continue;
            List<(int At, int Length, string Now)> edits = [];
            foreach ((int start, int end, char stop) in Statements(line))
            {
                if (end > start) Statement(line[start..end], start, maps.Count > 0 && maps.Peek(), edits);
                if (stop == '{') maps.Push(FirstWord().Match(line[start..end]) is { Success: true } word && word.Groups[1].Value == "map");
                if (stop == '}' && maps.Count > 0) maps.Pop();
            }

            if (edits.Count == 0) continue;
            StringBuilder now = new();
            int done = 0;
            foreach ((int at, int length, string put) in edits.OrderBy(e => e.At))
            {
                grown += put.Length - length;
                if (grown > maxGrowth) throw new AmpleException("AMP5421", "The new places of the files make a text of the package far longer than it was; it is not imported.");
                now.Append(lines[i], done, at - done).Append(put);
                done = at + length;
            }

            lines[i] = now.Append(lines[i], done, lines[i].Length - done).ToString();
        }

        return string.Join('\n', lines);

        void Statement(string statement, int start, bool inMap, List<(int At, int Length, string Now)> edits)
        {
            if (Use().Match(statement) is { Success: true } use)
            {
                Group module = use.Groups[1];
                if (Renamed(module.Value.Trim('"'), Module) is { } moved) edits.Add((start + module.Index, module.Length, Plain().IsMatch(moved) ? moved : "\"" + moved + "\""));
            }
            else if (Import().Match(statement) is { Success: true } import)
            {
                Group file = import.Groups[1];
                if (Renamed(file.Value.Trim('"'), Component) is { } moved) edits.Add((start + file.Index, file.Length, "\"" + moved + "\""));
                return;
            }

            Match first = FirstWord().Match(statement);
            if (!first.Success || (!inMap && Titles.Contains(first.Groups[1].Value))) return;
            int from = inMap ? 0 : first.Length;
            bool names = inMap || Settings.Contains(first.Groups[1].Value);
            string value = statement[from..];
            string whole = value.Trim();
            string bare = Bare(whole);
            // a value that is the path itself, also of a setting with another name (a module or a component gives its parameters any name)
            if (bare.Length > 0 && Changed(bare, folders: names || bare.Contains('/', StringComparison.Ordinal)) is { } path && path.Length == bare.Length)
            {
                edits.Add((start + from + value.IndexOf(bare, StringComparison.Ordinal), path.Length, path.Text));
                return;
            }

            if (names)
            {
                foreach (Match token in Tokens().Matches(value))
                {
                    string word = Bare(token.Value);
                    if (Changed(word, folders: true) is { } now) edits.Add((start + from + token.Index + (word.Length == token.Length ? 0 : 1), now.Length, now.Text));
                }

                return;
            }

            // the settings of a line with name=value (a channel of a sequence)
            foreach (Match pair in Pairs().Matches(value))
            {
                Group of = pair.Groups[2];
                bool file = Settings.Contains(pair.Groups[1].Value);
                if (Changed(of.Value.Trim('"'), file) is { } now) edits.Add((start + from + of.Index + (of.Value.StartsWith('"') ? 1 : 0), now.Length, now.Text));
            }
        }

        // what a word becomes: the whole word, or the file of a word that says more after it (a.wav:3)
        (int Length, string Text)? Changed(string word, bool folders)
        {
            for (int length = word.Length; length > 0; length--)
            {
                if (!lengths.Contains(length) || (length < word.Length && (char.IsAsciiLetterOrDigit(word[length]) || word[length] is '_' or '-'))) continue;
                string part = word[..length], rest = word[length..];
                // samples/kit.kick is a sound of the folder samples/kit, and so is samples/kit/kick; samples/kit/kick.wav is a file with a place of its own
                if (rest.Length > 0 && rest[0] is '.' or '/' && (!folders || Extension(part).Length > 0 || Extension(rest) is ".wav" or ".flac" or ".sf2" or ".sf3" or ".sfz")) continue;
                if (!found.TryGetValue(part, out string? now)) continue;
                if (!folders && Extension(part).Length == 0) return null;
                hits.Add(part);
                return (length, now);
            }

            return null;
        }

        static string Bare(string value) => value.Length > 1 && value[0] == '"' && value[^1] == '"' ? value[1..^1] : value;

        // a module or component file is named without its folder and extension; the new place is written whole
        string? Renamed(string name, string extension)
        {
            string file = name.EndsWith(extension, StringComparison.OrdinalIgnoreCase) ? name : name + extension;
            foreach (string place in new[] { file, "components/" + file, "modules/" + file, "templates/" + file })
            {
                if (!found.TryGetValue(place, out string? now)) continue;
                hits.Add(place);
                return now.EndsWith(extension, StringComparison.OrdinalIgnoreCase) ? now[..^extension.Length] : now;
            }

            return null;
        }
    }

    // the statements of a line: what lies between braces and semicolons outside quotes, with the sign that ends each
    private static IEnumerable<(int Start, int End, char Stop)> Statements(string line)
    {
        int start = 0;
        bool quoted = false;
        for (int i = 0; i < line.Length; i++)
        {
            if (Quotes.EscapeFrom4(line, ref i, quoted)) continue;
            if (line[i] == '"') quoted = !quoted;
            if (quoted || line[i] is not ('{' or '}' or ';')) continue;
            yield return (start, i, line[i]);
            start = i + 1;
        }

        yield return (start, line.Length, '\n');
    }

    [GeneratedRegex(@"^\s*([A-Za-z][\w.-]*)(?=\s|$)\s*", RegexOptions.CultureInvariant)]
    private static partial Regex FirstWord();

    // a name in quotes takes no version behind it (use "a b"@1.0 is not read)
    [GeneratedRegex("^[\\w-]+(?:/[\\w-]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex Plain();

    [GeneratedRegex("^\\s*use\\s+(\"[^\"]+\"|[\\w-]+(?:/[\\w-]+)*)(?:@\\S+)?\\s+as\\s", RegexOptions.CultureInvariant)]
    private static partial Regex Use();

    [GeneratedRegex("^\\s*import\\s+(\"[^\"]+\"|\\S+)", RegexOptions.CultureInvariant)]
    private static partial Regex Import();

    [GeneratedRegex("\"[^\"]+\"|[^\\s\",=]+", RegexOptions.CultureInvariant)]
    private static partial Regex Tokens();

    [GeneratedRegex("(?<=\\s|^)([\\w-]+)=(\"[^\"]*\"|\\S+)", RegexOptions.CultureInvariant)]
    private static partial Regex Pairs();
}
