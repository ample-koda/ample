using System.Text.Json;

namespace Ample.Language;

/// <summary>
/// The words of the code language (helpers, types, control flow, components) that an editor colours: the <c>codeKeywords</c> of spec/tokens.json,
/// the one list the web editor and Windows Studio both read.
/// </summary>
public static class CodeKeywords
{
    private static readonly Dictionary<string, IReadOnlySet<string>> Groups = Load();

    /// <summary>The group names of the list (definition, control, statement, component, operator, literal).</summary>
    public static IReadOnlyCollection<string> GroupNames => Groups.Keys;

    /// <summary>Words that start a declaration: helper, type, let, var, import ...</summary>
    public static IReadOnlySet<string> Definition => Groups["definition"];

    /// <summary>Words of control flow: if, else, for, in, while, repeat, return, emit, max, stop, try, catch, finally.</summary>
    public static IReadOnlySet<string> Control => Groups["control"];

    /// <summary>Statements: throw, fail, require, assert and the observations log, debug, trace, warn.</summary>
    public static IReadOnlySet<string> Statement => Groups["statement"];

    /// <summary>Words that are keywords only in the declaration of a component (input, output, property, version ...).</summary>
    public static IReadOnlySet<string> Component => Groups["component"];

    /// <summary>Words used like operators or modifiers inside an expression: is, or, as, bake, override, editable, extends.</summary>
    public static IReadOnlySet<string> Operator => Groups["operator"];

    /// <summary>The literal words true and false.</summary>
    public static IReadOnlySet<string> Literal => Groups["literal"];

    private static Dictionary<string, IReadOnlySet<string>> Load()
    {
        using JsonDocument doc = JsonDocument.Parse(NoteCatalogData.CodeKeywordsJson);
        Dictionary<string, IReadOnlySet<string>> groups = new(StringComparer.Ordinal);
        foreach (JsonProperty p in doc.RootElement.EnumerateObject())
        {
            groups[p.Name] = new HashSet<string>(p.Value.EnumerateArray().Select(e => e.GetString()!), StringComparer.Ordinal);
        }

        return groups;
    }
}
