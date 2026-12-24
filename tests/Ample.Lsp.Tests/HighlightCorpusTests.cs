using System.Globalization;
using System.Text;
using System.Text.Json;
using Ample.Language;
using Ample.Language.Highlighting;
using Ample.VisualStudio;

namespace Ample.Lsp.Tests;

/// <summary>
/// The C# side of the highlighting corpus (spec-tests/highlighting/README.md): how AMPLE Studio, the Visual Studio extension and the language server
/// colour a set of songs, compared with the recorded files. tools/highlight-corpus.mjs does the same for the web editor and VS Code.
/// After a deliberate change set AMPLE_UPDATE_HIGHLIGHTS=1, run this class once and review the diff.
/// </summary>
public sealed class HighlightCorpusTests
{
    private const int ShownCharacters = 32;

    /// <summary>music/ is private, so a public tree has only the first folder.</summary>
    private static readonly string[] Folders = ["spec-tests/highlighting", "music/beyond-perception/highlighting"];

    public static TheoryData<string, string> Songs() => SongsOf(Folders);

    /// <summary>The songs with a span file; music/ has none (HighlightTwinTests compares those songs with the web lexer itself).</summary>
    public static TheoryData<string, string> PublicSongs() => SongsOf(Folders[..1]);

    private static TheoryData<string, string> SongsOf(string[] folders)
    {
        TheoryData<string, string> rows = [];
        foreach (string folder in folders)
        {
            string list = Path.Combine(Root.Dir, folder, "songs.json");
            if (!File.Exists(list)) continue;
            using JsonDocument json = JsonDocument.Parse(File.ReadAllText(list));
            foreach (JsonProperty song in json.RootElement.GetProperty("songs").EnumerateObject()) rows.Add(folder, song.Name);
        }

        return rows;
    }

    [Theory]
    [MemberData(nameof(Songs))]
    public void The_editors_colour_a_song_as_recorded(string folder, string name)
    {
        using JsonDocument json = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root.Dir, folder, "songs.json")));
        int shown = json.RootElement.GetProperty("shownTokens").GetInt32();
        string text = Read(Path.Combine(Root.Dir, json.RootElement.GetProperty("songs").GetProperty(name).GetString()!));
        Dictionary<string, List<HighlightToken>> editors = new()
        {
            ["serendipity"] = Serendipity(text),
            ["visualstudio"] = VisualStudio(text),
            ["lsp"] = Lsp(text),
        };
        foreach ((string editor, List<HighlightToken> tokens) in editors)
        {
            string now = Format(text, tokens, shown);
            string file = Path.Combine(Root.Dir, folder, "expected", $"{name}.{editor}.txt");
            if (Environment.GetEnvironmentVariable("AMPLE_UPDATE_HIGHLIGHTS") == "1") File.WriteAllText(file, now);
            Assert.True(File.Exists(file), $"no recorded colouring {file}; set AMPLE_UPDATE_HIGHLIGHTS=1 and run this class once");
            Assert.Equal(Read(file), now);
        }
    }

    [Fact]
    public void The_hash_is_the_one_of_the_node_tool()
    {
        // the same values as in tools/highlight-corpus.test.mjs
        Assert.Equal("811c9dc5", Hash(""));
        Assert.Equal("bf9cf968", Hash("foobar"));
    }

    /// <summary>The semantic tokens are the pieces of the lexer with the types of the token table; the language server adds modifiers only.</summary>
    [Theory]
    [MemberData(nameof(Songs))]
    public void The_language_server_agrees_with_the_token_table(string folder, string name)
    {
        using JsonDocument json = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root.Dir, folder, "songs.json")));
        string text = Read(Path.Combine(Root.Dir, json.RootElement.GetProperty("songs").GetProperty(name).GetString()!));
        List<(int, int, int, string)> expected = [];
        List<HighlightPiece> pieces = [];
        HighlightState state = default;
        string[] lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            state = AmpleHighlighter.TokenizeLine(lines[i], state, pieces);
            foreach (HighlightPiece piece in pieces)
            {
                if (HighlightTable.Look(piece.Kind).LspType is { } type) expected.Add((i, piece.Start, piece.Length, type));
            }
        }

        Assert.NotEmpty(expected);
        Assert.Equal(expected, SemanticTokens.Compute(Parser.Parse(text, Root.Spec)).Select(t => (t.Line, t.Start, t.Length, SemanticTokens.Types[t.Type])));
    }

    /// <summary>Kinds that share a classification in Visual Studio share their colours, so the extension shows the colour of the table for each.</summary>
    [Fact]
    public void Visual_Studio_has_the_colours_the_slant_and_the_bold_of_the_token_table()
    {
        for (HighlightKind kind = 0; (int)kind < HighlightTable.Count; kind++)
        {
            HighlightLook table = HighlightTable.Look(kind), classification = AmpleTokens.LookOf(AmpleTokens.Of(kind));
            Assert.Equal((kind, table.Rgb, table.LightRgb), (kind, classification.Rgb, classification.LightRgb));
            Assert.Equal((kind, table.Italic, AmpleTokens.IsBold(table)), (kind, classification.Italic, AmpleTokens.IsBold(classification)));
        }
    }

    /// <summary>Visual Studio has bold and not bold only: the kinds that are a little heavier (600) are the one approximation, and they are named here.</summary>
    [Fact]
    public void Visual_Studio_approximates_the_weight_of_parameters_and_properties_only()
    {
        IEnumerable<HighlightKind> approximated = Enum.GetValues<HighlightKind>().Where(k => HighlightTable.Look(k).Weight != (AmpleTokens.IsBold(HighlightTable.Look(k)) ? 700 : 400));
        Assert.Equal([HighlightKind.Parameter, HighlightKind.Property], approximated.Order());
    }

    /// <summary>Every classification has its definition and its format in the extension: a name without them shows as plain text.</summary>
    [Fact]
    public void Every_classification_of_Visual_Studio_is_defined()
    {
        string palette = Read(Path.Combine(Root.Dir, "editors/visualstudio/src/Ample.ProjectSystem/AmplePalette.cs"));
        string lexer = Read(Path.Combine(Root.Dir, "editors/visualstudio/src/Ample.ProjectSystem/AmpleLexer.cs"));
        foreach (string name in Enum.GetValues<HighlightKind>().Select(AmpleTokens.Of).Distinct())
        {
            string constant = lexer.Split('\n').Single(l => l.Contains($"= \"{name}\";", StringComparison.Ordinal)).Split(" = ")[0].Split(' ')[^1];
            Assert.Contains($"[Export] [Name(AmplePalette.{constant})] internal static ClassificationTypeDefinition ", palette, StringComparison.Ordinal);
            Assert.Contains($"[ClassificationType(ClassificationTypeNames = AmplePalette.{constant})]", palette, StringComparison.Ordinal);
        }
    }

    /// <summary>AMPLE Studio draws the pieces of the shared lexer as they are.</summary>
    private static List<HighlightToken> Serendipity(string text)
    {
        List<HighlightToken> all = [];
        List<HighlightPiece> line = [];
        HighlightState state = default;
        string[] lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            state = AmpleHighlighter.TokenizeLine(lines[i], state, line);
            all.AddRange(line.Select(t => new HighlightToken(i, t.Start, t.Length, HighlightTable.Look(t.Kind).Id)));
        }

        return all;
    }

    private static List<HighlightToken> VisualStudio(string text)
    {
        List<HighlightToken> all = [];
        List<(int Start, int Length, string Kind)> line = [];
        List<HighlightPiece> pieces = [];
        HighlightState state = default;
        string[] lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            line.Clear();
            state = AmpleLexer.Tokenize(lines[i], 0, state, pieces, line);
            all.AddRange(line.Select(t => new HighlightToken(i, t.Start, t.Length, t.Kind)));
        }

        return all;
    }

    private static List<HighlightToken> Lsp(string text) =>
        [.. SemanticTokens.Compute(Parser.Parse(text, Root.Spec)).Select(t => new HighlightToken(t.Line, t.Start, t.Length, LspKind(t.Type, t.Mods)))];

    private static string LspKind(int type, int mods) =>
        string.Join('+', SemanticTokens.Modifiers.Where((_, bit) => (mods >> bit & 1) == 1).Prepend(SemanticTokens.Types[type]));

    private static string Read(string file) => File.ReadAllText(file).ReplaceLineEndings("\n");

    /// <summary>The twin of format in tools/highlight-corpus.mjs: every different line once, with how often it occurs.</summary>
    private static string Format(string text, List<HighlightToken> tokens, int shown)
    {
        string[] lines = text.Split('\n');
        List<(string Row, int Line)> order = [];
        Dictionary<string, int> times = [];
        foreach (IGrouping<int, HighlightToken> line in tokens.GroupBy(t => t.Line).OrderBy(g => g.Key))
        {
            List<string> pieces = [.. line.Select(t => $"{t.Kind}:{Cut(lines[t.Line].Substring(t.Start, t.Length))}")];
            string row = string.Join(' ', pieces.Take(shown));
            if (pieces.Count > shown) row += $" +{pieces.Count - shown} {Hash(string.Join(' ', pieces.Skip(shown)))}";
            if (!times.TryAdd(row, 1)) times[row]++;
            else order.Add((row, line.Key + 1));
        }

        StringBuilder result = new();
        foreach ((string row, int line) in order)
        {
            result.Append(CultureInfo.InvariantCulture, $"{line}{(times[row] > 1 ? $" x{times[row]}" : "")}  {row}\n");
        }

        return result.ToString();
    }

    private static string Cut(string word) => word.Length <= ShownCharacters ? word : $"{word[..ShownCharacters]}~{word.Length}";

    /// <summary>FNV-1a (32 bit) over the UTF-16 units, as in the node tool.</summary>
    private static string Hash(string text)
    {
        uint hash = 0x811c9dc5;
        foreach (char c in text) hash = unchecked((hash ^ c) * 0x01000193);
        return hash.ToString("x8", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// The exact pieces (line, start and length in UTF-16 units, kind, in order) of the public songs. tools/highlighting.test.mjs checks the same files with the web
    /// lexer and tools/highlight-corpus.mjs --write writes them, so a lexer that drifts from the other fails here.
    /// </summary>
    [Theory]
    [MemberData(nameof(PublicSongs))]
    public void The_lexer_gives_the_recorded_spans(string folder, string name)
    {
        using JsonDocument json = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root.Dir, folder, "songs.json")));
        string text = Read(Path.Combine(Root.Dir, json.RootElement.GetProperty("songs").GetProperty(name).GetString()!));
        Assert.Equal(Read(Path.Combine(Root.Dir, folder, "spans", $"{name}.txt")), HighlightSpans.Of(text));
    }

    private readonly record struct HighlightToken(int Line, int Start, int Length, string Kind);
}
