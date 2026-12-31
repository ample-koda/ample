using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>What a declaration of a song is.</summary>
internal enum DeclarationKind
{
    /// <summary>A helper, a constant, a type or an error.</summary>
    Helper,

    /// <summary>A component that is written in the song.</summary>
    Component,

    /// <summary>An embedded module.</summary>
    Module,

    /// <summary>The bytes of a plugin state.</summary>
    State,
}

/// <summary>A declaration of a song, with its text.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Name">Its name; of a state its hash.</param>
/// <param name="Start">Its first line, 0 first, with its doc comment.</param>
/// <param name="Text">Its text, without spaces at the end of a line.</param>
internal sealed record BlockDeclaration(DeclarationKind Kind, string Name, int Start, string Text);

/// <summary>The declarations of a song that some of its lines use: helpers, components, embedded modules and plugin states, and the ones those use.</summary>
internal static class BlockDeclarations
{
    /// <summary>Every declaration of a song.</summary>
    /// <param name="document">The song.</param>
    /// <returns>The declarations, in the order of the song.</returns>
    public static IReadOnlyList<BlockDeclaration> All(AmpleDocument document)
    {
        string text = SongLineEnds.Plain(document.Text);
        string[] lines = text.Split('\n');
        List<BlockDeclaration> all = [];
        List<(int Start, int End)> inside = [];
        BlockDeclaration Of(DeclarationKind kind, string name, int start, int end)
        {
            int first = document.Docs.TryGetValue(start, out DocComment? doc) ? Math.Min(doc.FirstLine, start) : start;
            inside.Add((start, end));
            return new(kind, name, first, string.Join('\n', lines[first..(Math.Min(end, lines.Length - 1) + 1)].Select(l => l.TrimEnd())));
        }

        bool Within(int line) => inside.Any(r => line >= r.Start && line <= r.End);
        foreach (EmbeddedModule m in document.EmbeddedModules) all.Add(Of(DeclarationKind.Module, m.Name, m.Start, m.End));
        foreach (ComponentDefinition c in document.Components)
        {
            if (!Within(c.StartLine)) all.Add(Of(DeclarationKind.Component, c.Name, c.StartLine, c.EndLine));
        }

        foreach ((int start, int end, string id) in PluginBlobs.Ranges(text)) all.Add(Of(DeclarationKind.State, id, start, end));
        foreach (HelperInfo h in document.Helpers)
        {
            // the helpers that AMPLE makes of the components have no line of their own
            if (h.Line >= 0 && h.Line < lines.Length && !Within(h.Line) && HasWord(lines[h.Line], h.Name)) all.Add(Of(DeclarationKind.Helper, h.Name, h.Line, EndOf(lines, h.Line)));
        }

        return [.. all.OrderBy(d => d.Start)];
    }

    /// <summary>The declarations that some lines use, with those that these use.</summary>
    /// <param name="document">The song.</param>
    /// <param name="ranges">The first and the last line of each block.</param>
    /// <returns>The declarations, in the order of the song.</returns>
    public static IReadOnlyList<BlockDeclaration> UsedBy(AmpleDocument document, IEnumerable<(int Start, int End)> ranges)
    {
        IReadOnlyList<BlockDeclaration> all = All(document);
        if (all.Count == 0) return all;
        string[] lines = SongLineEnds.Plain(document.Text).Split('\n');
        HashSet<BlockDeclaration> used = [];
        List<(int Start, int End)> blocks = [.. ranges];
        HashSet<int> headers = [.. blocks.Select(b => b.Start)];
        Queue<(int Start, int End)> ahead = new(blocks);
        while (ahead.TryDequeue(out (int Start, int End) range))
        {
            // of a header only the type counts: the name of a block is no use of a declaration
            IEnumerable<string> body = lines[range.Start..(Math.Min(range.End, lines.Length - 1) + 1)];
            if (headers.Contains(range.Start)) body = body.Skip(1).Prepend(string.Join(' ', lines[range.Start].Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(1)) + " x {");
            string text = string.Join('\n', body);
            foreach (BlockDeclaration d in all.Where(d => !used.Contains(d) && Uses(document, d, text)).ToList())
            {
                used.Add(d);
                if (d.Kind != DeclarationKind.State) ahead.Enqueue((d.Start, d.Start + d.Text.Count(c => c == '\n')));
            }
        }

        return [.. all.Where(used.Contains)];
    }

    /// <summary>The import lines that give the components some blocks are made of.</summary>
    /// <param name="document">The song.</param>
    /// <param name="types">The types of the blocks.</param>
    /// <returns>The imports.</returns>
    public static IReadOnlyList<ComponentImport> Imports(AmpleDocument document, IEnumerable<string> types)
    {
        HashSet<string> wanted = new(types, StringComparer.Ordinal);
        List<string> files = [.. document.ImportedComponents.Where(c => wanted.Contains(c.Name)).Select(c => c.Origin.Replace('\\', '/')).Distinct(StringComparer.Ordinal)];
        if (files.Count == 0) return [];
        bool Gives(ComponentImport i) => files.Any(f => f == i.Target || f.EndsWith("/" + i.Target.TrimStart('.', '/'), StringComparison.Ordinal))
            || (i.Alias is { } alias && wanted.Any(t => t.StartsWith(alias + ".", StringComparison.Ordinal)));
        List<ComponentImport> named = [.. document.ComponentImports.Where(Gives)];
        return named.Count > 0 ? named : document.ComponentImports;   // a file that gives on what it imports: the names do not say which
    }

    // a component is the type of a block, an instance or called; a helper is called or read; a state is named by its hash
    private static bool Uses(AmpleDocument document, BlockDeclaration of, string text) => of.Kind switch
    {
        DeclarationKind.State => text.Contains(of.Name, StringComparison.Ordinal),
        DeclarationKind.Module => document.EmbeddedModules.Where(m => m.Name == of.Name).SelectMany(m => m.Components).Any(name => HasComponent(text, name)),
        DeclarationKind.Component => HasComponent(text, of.Name),
        _ => HasHelper(text, of.Name),
    };

    private static bool HasWord(string text, string name) => Has(text, $@"(?<![\w-]){Regex.Escape(name)}(?![\w-])", RegexOptions.IgnoreCase);

    // Lead one {, Lead@^1.2 one {, use Lead@1.0 as one, Lead(x); the name of a block or a value that is the same word is no use
    private static bool HasComponent(string text, string name) =>
        Has(text, $@"^\s*(?:use\s+)?{Regex.Escape(name)}(?=@|\s+[A-Za-z_""])|(?<![\w.-]){Regex.Escape(name)}\s*\(", RegexOptions.None);

    // not the first word of a line that is no call: that is a parameter, or the type of a block
    private static bool HasHelper(string text, string name) =>
        Has(text, $@"(?<![\w.-]){Regex.Escape(name)}\s*\(", RegexOptions.IgnoreCase)
        || Has(string.Join('\n', text.Split('\n').Select(WithoutFirstWord)), $@"(?<![\w.-]){Regex.Escape(name)}(?![\w-])", RegexOptions.IgnoreCase);

    private static string WithoutFirstWord(string line)
    {
        string said = line.TrimStart();
        int end = said.IndexOf(' ', StringComparison.Ordinal);
        return end < 0 ? string.Empty : said[end..];
    }

    private static bool Has(string text, string pattern, RegexOptions how)
    {
        Regex use = new(pattern, how, TimeSpan.FromSeconds(1));
        return text.Split('\n').Any(line => use.IsMatch(Comments.WithoutTrailing(line)));
    }

    // a declaration goes on while a bracket is open, and over the lines that start with |>
    // Right only from the first line of a declaration (its one caller gives the line of a helper): every line read here is note language.
    private static int EndOf(string[] lines, int start)
    {
        int depth = 0;
        for (int i = start; i < lines.Length; i++)
        {
            bool quoted = false;
            int comment = NotePipeline.CommentStart(lines[i], note: true);
            foreach (char c in comment < 0 ? lines[i] : lines[i][..comment])
            {
                // quotes-ok: the note language has no escape: a text ends at the next quote
                if (c == '"') quoted = !quoted;
                else if (!quoted && c is '{' or '(' or '[') depth++;
                else if (!quoted && c is '}' or ')' or ']') depth--;
            }

            if (depth <= 0 && (i + 1 >= lines.Length || !lines[i + 1].TrimStart().StartsWith("|>", StringComparison.Ordinal))) return i;
        }

        return lines.Length - 1;
    }
}
