using Ample.Language.Highlighting;

namespace Ample.VisualStudio;

/// <summary>
/// The classifications of the Visual Studio editor over the lexer all highlighters share (src/Ample.Language/Highlighting, compiled into this extension).
/// It knows nothing of Visual Studio, so the highlighting tests compile this file on every platform.
/// </summary>
internal static class AmpleLexer
{
    /// <summary>The classified pieces of one line.</summary>
    /// <param name="text">The line without its line break.</param>
    /// <param name="offset">Where the line starts in the buffer.</param>
    /// <param name="state">What the line starts in.</param>
    /// <param name="pieces">A list to work in.</param>
    /// <param name="tokens">Gets the pieces added, in order.</param>
    /// <returns>What the next line starts in.</returns>
    internal static HighlightState Tokenize(
        string text, int offset, HighlightState state, List<HighlightPiece> pieces, List<(int Start, int Length, string Kind)> tokens)
    {
        HighlightState next = AmpleHighlighter.TokenizeLine(text, state, pieces);
        foreach (HighlightPiece piece in pieces) tokens.Add((offset + piece.Start, piece.Length, AmpleTokens.Of(piece.Kind)));
        return next;
    }
}

/// <summary>
/// The classification names of the kinds of token. A person can give each one a colour of their own in Visual Studio, so a name that shipped stays;
/// kinds with the same colour, slant and weight share one.
/// </summary>
internal static class AmpleTokens
{
    internal const string Comment = "ample.comment";
    internal const string Str = "ample.string";
    internal const string Number = "ample.number";
    internal const string Unit = "ample.unit";
    internal const string Keyword = "ample.keyword";
    internal const string Directive = "ample.directive";
    internal const string Control = "ample.control";
    internal const string BlockType = "ample.blocktype";
    internal const string Declaration = "ample.declaration";
    internal const string Reference = "ample.reference";
    internal const string Property = "ample.property";
    internal const string Function = "ample.function";
    internal const string Helper = "ample.helper";
    internal const string HelperDeclaration = "ample.helperdeclaration";
    internal const string Variable = "ample.variable";
    internal const string Constant = "ample.constant";
    internal const string Operator = "ample.operator";
    internal const string Punctuation = "ample.punctuation";
    internal const string Version = "ample.version";

    /// <summary>The classification of a kind of the token table.</summary>
    internal static string Of(HighlightKind kind) => kind switch
    {
        HighlightKind.Comment => Comment,
        HighlightKind.Text => Str,
        HighlightKind.Number => Number,
        HighlightKind.Unit => Unit,
        HighlightKind.Keyword => Keyword,
        HighlightKind.Definition or HighlightKind.Attribute or HighlightKind.AmpleWord => Directive,
        HighlightKind.Control => Control,
        HighlightKind.BlockType or HighlightKind.Type => BlockType,
        HighlightKind.Name => Declaration,
        HighlightKind.Declaration => Variable,
        HighlightKind.Port => Reference,
        HighlightKind.Parameter or HighlightKind.Property => Property,
        HighlightKind.Function => Function,
        HighlightKind.Helper => Helper,
        HighlightKind.HelperDeclaration => HelperDeclaration,
        HighlightKind.Literal or HighlightKind.Constant => Constant,
        HighlightKind.Version => Version,
        HighlightKind.Operator or HighlightKind.OperatorWord => Operator,
        HighlightKind.Punctuation or HighlightKind.AttributeMark => Punctuation,
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>
    /// Whether Visual Studio draws a look bold. A classification is bold or not, nothing in between, so the 600 of a parameter and a property (a little heavier in
    /// the web editor) is drawn as normal text: bold would make most of a song bold.
    /// </summary>
    internal static bool IsBold(HighlightLook look) => look.Weight >= 700;

    /// <summary>The look of a classification: that of the first kind that has it.</summary>
    internal static HighlightLook LookOf(string name)
    {
        for (HighlightKind kind = 0; (int)kind < HighlightTable.Count; kind++)
        {
            if (Of(kind) == name) return HighlightTable.Look(kind);
        }

        throw new ArgumentOutOfRangeException(nameof(name));
    }
}
