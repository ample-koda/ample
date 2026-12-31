using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>A declaration of a module file (a helper, a constant, a type or an error).</summary>
/// <param name="Name">Its name.</param>
/// <param name="Kind">helper, const, type or error, as <see cref="HelperInfo.Kind"/>.</param>
/// <param name="Text">Its text without comments.</param>
internal sealed record ModuleWord(string Name, string Kind, string Text);

/// <content>The names in an expression or a declaration that the expansion of a module writes again (<see cref="ModuleNames"/>).</content>
public static partial class NotePipeline
{
    /// <summary>The words of an expression or a declaration that can be a helper (the name of a call) or a constant (a word of its own, or before a dot).</summary>
    /// <param name="text">The text.</param>
    /// <returns>The place of each, its name, and whether it is called; none when the text cannot be read.</returns>
    internal static IReadOnlyList<(int Start, int End, string Name, bool Call)> WordsRead(string text)
    {
        if (Read(text) is not { } root) return [];
        HashSet<string> local = Locals(root);
        List<(int Start, int End, string Name, bool Call)> found = [];
        void Constant(int start, string name)
        {
            // bars-1 is one word, and a subtraction when bars is a constant: the whole word first, then its parts
            if (!local.Contains(name)) found.Add((start, start + name.Length, name, false));
            if (!name.Contains('-', StringComparison.Ordinal)) return;
            foreach (Match part in WordPart().Matches(name))
            {
                if (!local.Contains(part.Value)) found.Add((start + part.Index, start + part.Index + part.Length, part.Value, false));
            }
        }

        HashSet<Node> choices = new(ReferenceEqualityComparer.Instance);
        foreach (Node n in Descendants(root).Prepend(root))
        {
            switch (n)
            {
                case CallNode c:
                    // the word of a choice (snap=down) is that word, also when a constant has the name
                    foreach (NamedNode a in c.Args.OfType<NamedNode>().Where(a => a.Value is WordNode w && IsChoiceOf(c.Name, a.Name, w.Text))) choices.Add(a.Value);
                    found.Add((c.Start, c.NameEnd, c.Name, true));
                    break;
                case WordNode { Escaped: false } w when !choices.Contains(w): Constant(w.Start, w.Text); break;
                case RefNode { Escaped: false } r: Constant(r.Start, r.Block); break;
            }
        }

        return found;
    }

    /// <summary>The declaration in a text.</summary>
    /// <param name="text">The text of one declaration.</param>
    /// <returns>It, or null when it cannot be read.</returns>
    internal static ModuleWord? DeclarationIn(string text)
    {
        string clean = DeclarationText(text).Trim();
        return Read(clean) switch
        {
            HelperDeclNode h => new(h.Name, "helper", clean),
            ConstDeclNode c => new(c.Name, "const", clean),
            TypeDeclNode t => new(t.Name, "type", clean),
            ErrorDeclNode e => new(e.Name, "error", clean),
            _ => null,
        };
    }

    /// <summary>The text of a declaration with spaces for its doc comment and its other comments, so each place in it is the place in the text as written.</summary>
    /// <param name="text">The text of one declaration.</param>
    /// <returns>The text, just as long.</returns>
    internal static string DeclarationText(string text)
    {
        int start = text.Length - text.TrimStart().Length;
        int end = text.AsSpan(start).StartsWith("/**", StringComparison.Ordinal) ? text.IndexOf("*/", start + 3, StringComparison.Ordinal) : -1;
        return StripComments(end < 0 ? text : string.Concat(text[..(end + 2)].Select(c => c == '\n' ? c : ' ')) + text[(end + 2)..]);
    }

    /// <summary>The places where a declaration writes a name that is not in an expression: its own name, and the types and errors it names.</summary>
    /// <param name="word">The declaration.</param>
    /// <returns>The place of each and its name; the first is the name of the declaration.</returns>
    internal static IReadOnlyList<(int Start, int End, string Name)> TypeNamesIn(ModuleWord word)
    {
        List<Tok> tokens = Tokenize(word.Text);
        int own = tokens.FindIndex(t => t.Kind == T.Ident && t.Text == word.Name);
        if (word.Kind is "helper" or "const" && Read(word.Text) is { } node)
        {
            int start = node switch { HelperDeclNode h => h.NameStart, ConstDeclNode c => c.NameStart, _ => 0 };
            own = tokens.FindIndex(t => t.Start == start);
        }

        // a name behind a dot, before = and before : is a member, an argument or a field
        bool Named(int i) => tokens[i].Kind == T.Ident && i != own && (i == 0 || tokens[i - 1].Kind != T.Dot)
            && (i + 1 >= tokens.Count || tokens[i + 1].Kind is not (T.Eq or T.Colon or T.Dot));
        return [(tokens[own].Start, tokens[own].End, word.Name), .. Enumerable.Range(0, tokens.Count).Where(Named).Select(i => (tokens[i].Start, tokens[i].End, tokens[i].Text))];
    }

    /// <summary>Whether a word is part of the language (a scale, a chord, a way to snap), so it is no name of a song.</summary>
    /// <param name="word">The word.</param>
    /// <returns>True when it is.</returns>
    internal static bool IsLanguageWord(string word) => LanguageWords.Value.Contains(word);

    private static readonly Lazy<HashSet<string>> LanguageWords = new(() => new HashSet<string>(
        // a type of words (down, major) and the choices of one argument (up)
        NoteCatalog.Types.Values.SelectMany(t => t.Values).Concat(NoteCatalog.Signatures.Values.SelectMany(s => s.Params).SelectMany(p => p.Options ?? [])), StringComparer.OrdinalIgnoreCase));

    private static bool IsChoiceOf(string step, string argument, string word) =>
        NoteCatalog.Signatures.TryGetValue(step, out NoteSignature? of) && of.Params.FirstOrDefault(p => p.Name == argument)?.Options?.Contains(word, StringComparer.Ordinal) == true;

    // an expression, or a declaration when it begins as one
    private static Node? Read(string text)
    {
        try
        {
            string clean = StripComments(text);
            ExprParser parser = new(clean, Tokenize(clean));
            return Parser.HelperStart().IsMatch(clean) ? parser.ParseDeclaration() : parser.Parse();
        }
        catch (SyntaxError)
        {
            return null;
        }
    }

    // the parameters and variables of a declaration: such a name is no constant and no block there
    private static HashSet<string> Locals(Node root)
    {
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
        foreach (Node n in Descendants(root).Prepend(root))
        {
            switch (n)
            {
                case HelperDeclNode h: names.UnionWith(h.Params.Select(p => p.Name)); break;
                case LetStmt l: names.Add(l.Name); break;
                case ForStmt f: names.Add(f.Var); break;
                case TryStmt t: names.UnionWith(t.Catches.Select(c => c.Name)); break;
            }
        }

        return names;
    }

    [GeneratedRegex("[^-]+", RegexOptions.None, 1000)]
    private static partial Regex WordPart();
}
