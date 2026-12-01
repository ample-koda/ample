using System.Globalization;
using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>
/// The conditions of breakpoints and the watch expressions of a Debug build (plan/native-studio-build-log.md BL6). The evaluator shows the variables of a stop as text,
/// so a condition is small on purpose: one or more clauses joined by <c>&amp;&amp;</c>, each <c>name</c> (set: not empty, not 0, not false) or
/// <c>name op value</c> with <c>==</c> <c>!=</c> <c>&lt;</c> <c>&lt;=</c> <c>&gt;</c> <c>&gt;=</c>; numbers compare as numbers, anything else as text (quotes around the value are optional).
/// A watch expression is the name of a variable (a dotted path reads the text of that name as it is shown). A condition that cannot be read stops the build (the person must see it).
/// The clauses are split at every <c>&amp;&amp;</c>, also one inside quotes: a value cannot contain it.
/// </summary>
public static class DebugCondition
{
    private static readonly Regex Clause = new(@"^\s*(?<name>[A-Za-z_][\w.]*)\s*(?:(?<op>==|!=|<=|>=|<|>)\s*(?<value>[^=<>!].*?))?\s*$", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    /// <summary>Says whether a condition can be read.</summary>
    /// <param name="condition">The text.</param>
    /// <returns>Null when it is fine, otherwise what is wrong.</returns>
    public static string? Check(string? condition)
    {
        if (string.IsNullOrWhiteSpace(condition)) return null;
        if (condition.Length > 500) return "A condition is at most 500 characters.";
        foreach (string clause in condition.Split("&&"))
        {
            if (!Clause.IsMatch(clause)) return $"'{clause.Trim()}' is not a condition. Write a variable, or a variable with ==, !=, <, <=, > or >= and a value, joined by &&.";
        }

        return null;
    }

    /// <summary>Says whether a breakpoint with this condition stops at a statement.</summary>
    /// <param name="condition">The text, or empty for none.</param>
    /// <param name="variables">The variables of the statement.</param>
    /// <returns>True when it stops (always when there is no condition, or when the condition cannot be read).</returns>
    public static bool Holds(string? condition, IReadOnlyList<NotePipeline.DebugVariable> variables)
    {
        ArgumentNullException.ThrowIfNull(variables);
        if (string.IsNullOrWhiteSpace(condition)) return true;
        if (Check(condition) is not null) return true;
        foreach (string text in condition.Split("&&"))
        {
            Match clause = Clause.Match(text);
            string? value = Value(clause.Groups["name"].Value, variables);
            if (value is null) return false;   // a variable that is not in scope is not equal to anything
            if (!clause.Groups["op"].Success)
            {
                if (value.Length == 0 || value == "0" || value.Equals("false", StringComparison.OrdinalIgnoreCase)) return false;
                continue;
            }

            if (!Compare(value, clause.Groups["op"].Value, Unquote(clause.Groups["value"].Value))) return false;
        }

        return true;
    }

    /// <summary>The text of a variable by its name, as the Debug panel shows it.</summary>
    /// <param name="name">The name (a path with dots is looked up as one name).</param>
    /// <param name="variables">The variables, innermost scope first.</param>
    /// <returns>The text, or null when it is not in scope.</returns>
    public static string? Value(string name, IReadOnlyList<NotePipeline.DebugVariable> variables)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(variables);
        string wanted = name.Trim();
        foreach (NotePipeline.DebugVariable v in variables) if (string.Equals(v.Name, wanted, StringComparison.Ordinal)) return Unquote(v.Value);
        return null;
    }

    private static bool Compare(string left, string op, string right)
    {
        if (double.TryParse(left, NumberStyles.Float, CultureInfo.InvariantCulture, out double a) && double.TryParse(right, NumberStyles.Float, CultureInfo.InvariantCulture, out double b))
        {
            return op switch { "==" => a == b, "!=" => a != b, "<" => a < b, "<=" => a <= b, ">" => a > b, _ => a >= b };
        }

        int order = string.CompareOrdinal(left, right);
        return op switch { "==" => order == 0, "!=" => order != 0, "<" => order < 0, "<=" => order <= 0, ">" => order > 0, _ => order >= 0 };
    }

    private static string Unquote(string text)
    {
        string t = text.Trim();
        return t.Length >= 2 && (t[0] == '"' && t[^1] == '"' || t[0] == '\'' && t[^1] == '\'') ? t[1..^1] : t;
    }
}
