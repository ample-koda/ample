using Ample.Language;
using Ample.Language.Highlighting;

namespace Ample.Lsp;

/// <summary>
/// Semantic tokens of a song. What a word is comes from the lexer all highlighters share (<see cref="AmpleHighlighter"/>, spec/highlighting.json); the language
/// server adds what only the parser knows: whether a helper or a built-in is dynamic, baked or seeded.
/// </summary>
internal static class SemanticTokens
{
    /// <summary>The token types, in the order of the legend.</summary>
    public static readonly string[] Types =
        ["keyword", "type", "variable", "property", "number", "string", "comment", "enumMember", "operator", "function", "decorator"];

    /// <summary>The token modifiers, in the order of the legend.</summary>
    public static readonly string[] Modifiers = ["declaration", "readonly", "dynamic", "baked", "seeded"];

    private const int Declaration = 1, Dynamic = 4, Baked = 8, Seeded = 16;

    private static readonly string[] Volatile = ["currentTime", "currentDate", "osRandom", "environment"];

    /// <summary>The index in the legend of each kind of the token table; -1 for a kind the server leaves to the editor (brackets, commas).</summary>
    private static readonly (int Type, int Mods)[] Legend =
        [.. Enum.GetValues<HighlightKind>().Select(k => HighlightTable.Look(k)).Select(l => (IndexOf(Types, l.LspType), l.LspModifier is null ? 0 : 1 << IndexOf(Modifiers, l.LspModifier)))];

    /// <summary>Computes the tokens as (line, start, length, type, modifiers), sorted by position.</summary>
    public static List<(int Line, int Start, int Length, int Type, int Mods)> Compute(AmpleDocument doc) => Read(doc.Text, doc);

    /// <summary>Computes the tokens of a tracker file: the lexer sees from its first line that the text is a module.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The tokens, sorted by position.</returns>
    public static List<(int Line, int Start, int Length, int Type, int Mods)> OfTracker(string text) => Read(text, null);

    private static List<(int Line, int Start, int Length, int Type, int Mods)> Read(string text, AmpleDocument? doc)
    {
        List<(int, int, int, int, int)> tokens = [];
        List<HighlightPiece> pieces = [];
        HighlightState state = default;
        string[] lines = Positions.Lines(text);
        for (int i = 0; i < lines.Length; i++)
        {
            state = AmpleHighlighter.TokenizeLine(lines[i], state, pieces);
            bool header = false;   // after a block type: the name that comes next declares the block
            foreach (HighlightPiece piece in pieces)
            {
                (int type, int mods) = Legend[(int)piece.Kind];
                if (header && piece.Kind == HighlightKind.Name) mods |= Declaration;
                header = piece.Kind == HighlightKind.BlockType || (header && piece.Kind is HighlightKind.Version or HighlightKind.Punctuation);
                if (type < 0) continue;
                if (doc is not null && piece.Kind is HighlightKind.Function or HighlightKind.Helper or HighlightKind.HelperDeclaration)
                {
                    mods |= Effects(doc, lines[i].Substring(piece.Start, piece.Length), piece.Kind == HighlightKind.HelperDeclaration);
                }

                tokens.Add((i, piece.Start, piece.Length, type, mods));
            }
        }

        return tokens;
    }

    /// <summary>What the result of a helper or built-in depends on: dynamic (it can differ between builds), baked, seeded (it draws random numbers).</summary>
    private static int Effects(AmpleDocument doc, string name, bool declaration)
    {
        if (doc.Helpers.FirstOrDefault(h => (declaration || h.Kind == "helper") && string.Equals(h.Name, name, StringComparison.OrdinalIgnoreCase)) is { } helper)
        {
            return (helper.Effect == "dynamic" ? Dynamic : 0) | (helper.Baked ? Baked : 0) | (!declaration && helper.Dependencies.Contains("random") ? Seeded : 0);
        }

        if (Volatile.Contains(name, StringComparer.OrdinalIgnoreCase)) return Dynamic;
        bool draws = NoteCatalog.Signatures.TryGetValue(name, out NoteSignature? signature) && signature.Params.Any(p => p.Type == "RandomSource");
        return draws || name is "stable" or "randomSeed" or "random-seed" ? Seeded : 0;
    }

    private static int IndexOf(string[] legend, string? name)
    {
        if (name is null) return -1;
        int index = Array.IndexOf(legend, name);
        return index >= 0 ? index : throw new InvalidOperationException($"spec/highlighting.json: the language server has no token type or modifier \"{name}\"");
    }

    /// <summary>Encodes tokens as the protocol's relative integers.</summary>
    public static int[] Encode(IEnumerable<(int Line, int Start, int Length, int Type, int Mods)> tokens)
    {
        List<int> data = [];
        int pl = 0, ps = 0;
        foreach ((int line, int start, int length, int type, int mods) in tokens)
        {
            data.Add(line - pl);
            data.Add(line == pl ? start - ps : start);
            data.Add(length);
            data.Add(type);
            data.Add(mods);
            pl = line;
            ps = start;
        }

        return [.. data];
    }
}
