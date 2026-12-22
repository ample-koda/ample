using System.IO;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The language help of a component file (<c>.amplec</c>, plan A11), as the web gives it (<c>ComponentsApi.Complete</c> and <c>CheckText</c>): the file is read without a
/// composition line, the files it imports are read from the project (inside it only), and inside an attribute (<c>#[...]</c>) the attributes and widgets are proposed.
/// </summary>
public static class ComponentFileLanguage
{
    /// <summary>Tells whether a path is a component file.</summary>
    /// <param name="path">The path.</param>
    /// <returns>True for <c>.amplec</c>.</returns>
    public static bool IsComponentFile(string path) => string.Equals(Path.GetExtension(path ?? string.Empty), ".amplec", StringComparison.OrdinalIgnoreCase);

    /// <summary>Reads the text of a component file the way the language server of the web does.</summary>
    /// <param name="spec">The spec of the project.</param>
    /// <param name="projectRoot">The project folder (imports are read from it).</param>
    /// <param name="text">The text.</param>
    /// <returns>The model with its diagnostics.</returns>
    public static AmpleDocument Parse(SpecData spec, string projectRoot, string text) =>
        Parser.Parse(text ?? string.Empty, spec, new ParseOptions
        {
            RequireProjectLine = false,
            ComponentFile = true,
            ReadFile = Reader(projectRoot),
            ProjectStrict = Ample.Engine.Modules.ModuleService.ProjectStrictAt(projectRoot),
        });

    /// <summary>Reads a project file by its relative path for an import; a path that leaves the project (or a link that leads out) gives null.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <returns>The reader.</returns>
    public static Func<string, string?> Reader(string projectRoot) => relative =>
    {
        try
        {
            string full = Ample.Audio.Engine.EngineFiles.Resolve(projectRoot, relative);   // never the private folder, also not through a link (finding 144)
            return Ample.Audio.IO.ProjectPath.ReadImportText(full);
        }
        catch (Exception ex) when (ex is ArgumentException or UnauthorizedAccessException or IOException or NotSupportedException or Ample.Core.Abstractions.AmpleException)
        {
            return null;   // outside the project, a link out, or unreadable: the import reports it as not found
        }
    };

    /// <summary>
    /// The proposals inside an attribute that is still being typed (<c>#[</c> or <c>#[Wid</c>, or the widget of <c>#[Widget(</c>): the attribute names, or the widgets. Null when the caret
    /// is not inside such an attribute (then the ordinary completion of the language answers).
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="line">The 1-based line.</param>
    /// <param name="col">The 1-based column of the caret.</param>
    /// <returns>The proposals and the 1-based column where the word being typed starts, or null.</returns>
    public static (IReadOnlyList<CodeCompletion> Items, int WordStart)? AttributeCompletions(string text, int line, int col)
    {
        string[] rows = LineDiff.Lines(text ?? string.Empty);
        if (line < 1 || line > rows.Length) return null;
        string before = rows[line - 1][..Math.Clamp(col - 1, 0, rows[line - 1].Length)];
        int open = before.LastIndexOf("#[", StringComparison.Ordinal);
        if (open < 0 || before.IndexOf(']', open) >= 0 || before[..open].Trim().Length > 0) return null;
        string inside = before[(open + 2)..];
        int start = before.Length;
        while (start > open + 2 && (char.IsLetterOrDigit(before[start - 1]) || before[start - 1] == '_')) start--;
        if (inside.Contains('(', StringComparison.Ordinal))
        {
            string attribute = inside[..inside.IndexOf('(', StringComparison.Ordinal)].Split(',')[^1].Trim();
            IReadOnlyList<CodeCompletion> widgets = attribute == "Widget"
                ? [.. ComponentUiCatalog.Widgets.Select(w => new CodeCompletion(w.Key, "widget", w.Value, w.Key))]
                : [];
            return (widgets, start + 1);
        }

        return ([.. ComponentAttributes.All.Values.Select(a => new CodeCompletion(a.Name, "attribute", a.Doc, a.Name))], start + 1);
    }
}
