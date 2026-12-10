using System.Globalization;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// A watch expression of the Debug panel (BL6, Z122): more than a variable name. The variables of a stop are text, so the expression works on that text:
/// numbers, variables (a dotted name is one name), strings in quotes, <c>+ - * / %</c>, parentheses, <c>== != &lt; &lt;= &gt; &gt;=</c>, <c>&amp;&amp; ||</c>,
/// <c>!</c> and <c>len(x)</c>. A <c>+</c> with a side that is not a number joins texts. It never runs code of the song and it is bounded: at most 200
/// characters and 32 levels of nesting.
/// </summary>
internal static class WatchExpression
{
    private const int MaxLength = 200;
    private const int MaxDepth = 32;

    /// <summary>Evaluates an expression against the variables of a frame.</summary>
    /// <param name="expression">The text the person typed.</param>
    /// <param name="variables">The variables, innermost scope first.</param>
    /// <returns>The value as text, or a message in parentheses when it cannot be evaluated.</returns>
    public static string Evaluate(string expression, IReadOnlyList<NotePipeline.DebugVariable> variables)
    {
        ArgumentNullException.ThrowIfNull(expression);
        ArgumentNullException.ThrowIfNull(variables);
        if (expression.Length > MaxLength) return "(too long)";
        try
        {
            Reader r = new(expression, variables);
            object value = r.Or();
            r.SkipSpace();
            if (!r.AtEnd) throw new FormatException("unexpected '" + expression[r.Pos..].Trim() + "'");
            return Show(value);
        }
        catch (FormatException ex)
        {
            return "(" + ex.Message + ")";
        }
        catch (KeyNotFoundException ex)
        {
            return "(" + ex.Message + ")";
        }
    }

    private static string Show(object value) => value switch
    {
        double d => d.ToString("R", CultureInfo.InvariantCulture),
        bool b => b ? "true" : "false",
        _ => value.ToString() ?? string.Empty,
    };

    private static bool IsNumber(object v, out double d)
    {
        if (v is double x)
        {
            d = x;
            return true;
        }

        if (v is string s && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return true;
        d = 0;
        return false;
    }

    private static bool Truth(object v) => v switch
    {
        bool b => b,
        double d => d != 0,
        string s => s.Length > 0 && s != "0" && !s.Equals("false", StringComparison.OrdinalIgnoreCase),
        _ => false,
    };

    private sealed class Reader(string text, IReadOnlyList<NotePipeline.DebugVariable> variables)
    {
        private static readonly string[] Comparisons = ["==", "!=", "<=", ">=", "<", ">"];
        private int depth;

        public int Pos { get; private set; }

        public bool AtEnd => Pos >= text.Length;

        public void SkipSpace()
        {
            while (Pos < text.Length && char.IsWhiteSpace(text[Pos])) Pos++;
        }

        public object Or()
        {
            if (++depth > MaxDepth) throw new FormatException("nested too deep");
            object left = And();
            while (Take("||"))
            {
                object right = And();
                left = Truth(left) || Truth(right);
            }

            depth--;
            return left;
        }

        private object And()
        {
            object left = Compare();
            while (Take("&&"))
            {
                object right = Compare();
                left = Truth(left) && Truth(right);
            }

            return left;
        }

        private object Compare()
        {
            object left = Sum();
            foreach (string op in Comparisons)
            {
                if (!Take(op)) continue;
                object right = Sum();
                int order = IsNumber(left, out double a) && IsNumber(right, out double b) ? a.CompareTo(b) : string.CompareOrdinal(Show(left), Show(right));
                return op switch { "==" => order == 0, "!=" => order != 0, "<" => order < 0, "<=" => order <= 0, ">" => order > 0, _ => order >= 0 };
            }

            return left;
        }

        private object Sum()
        {
            object left = Product();
            while (true)
            {
                if (Take("+"))
                {
                    object right = Product();
                    left = IsNumber(left, out double a) && IsNumber(right, out double b) ? a + b : Show(left) + Show(right);
                }
                else if (Take("-"))
                {
                    left = Number(left) - Number(Product());
                }
                else
                {
                    return left;
                }
            }
        }

        private object Product()
        {
            object left = Unary();
            while (true)
            {
                if (Take("*")) left = Number(left) * Number(Unary());
                else if (Take("/")) left = Divide(Number(left), Number(Unary()), modulo: false);
                else if (Take("%")) left = Divide(Number(left), Number(Unary()), modulo: true);
                else return left;
            }
        }

        private static double Divide(double a, double b, bool modulo)
        {
            if (b == 0) throw new FormatException("division by zero");
            return modulo ? a % b : a / b;
        }

        private object Unary()
        {
            if (Take("!", notBefore: '=')) return !Truth(Unary());
            if (Take("-")) return -Number(Unary());
            return Atom();
        }

        private object Atom()
        {
            SkipSpace();
            if (AtEnd) throw new FormatException("the expression ends too early");
            char c = text[Pos];
            if (c == '(')
            {
                Pos++;
                object inner = Or();
                if (!Take(")")) throw new FormatException("a ')' is missing");
                return inner;
            }

            if (c is '"' or '\'')
            {
                int end = text.IndexOf(c, Pos + 1);
                if (end < 0) throw new FormatException("a quote is not closed");
                string s = text[(Pos + 1)..end];
                Pos = end + 1;
                return s;
            }

            if (char.IsDigit(c) || c == '.')
            {
                int start = Pos;
                while (Pos < text.Length && (char.IsDigit(text[Pos]) || text[Pos] is '.' or 'e' or 'E')) Pos++;
                string digits = text[start..Pos];
                if (!double.TryParse(digits, NumberStyles.Float, CultureInfo.InvariantCulture, out double d)) throw new FormatException("'" + digits + "' is not a number");
                return d;
            }

            if (char.IsLetter(c) || c == '_')
            {
                int start = Pos;
                while (Pos < text.Length && (char.IsLetterOrDigit(text[Pos]) || text[Pos] is '_' or '.')) Pos++;
                string name = text[start..Pos];
                if (name == "true") return true;
                if (name == "false") return false;
                if (name == "len" && Take("("))
                {
                    object arg = Or();
                    if (!Take(")")) throw new FormatException("a ')' is missing");
                    return (double)Show(arg).Length;
                }

                return DebugCondition.Value(name, variables) ?? throw new KeyNotFoundException(name + " is not in scope");
            }

            throw new FormatException("unexpected '" + c + "'");
        }

        private static double Number(object v) => IsNumber(v, out double d) ? d : throw new FormatException("'" + Show(v) + "' is not a number");

        private bool Take(string token, char notBefore = '\0')
        {
            SkipSpace();
            if (string.CompareOrdinal(text, Pos, token, 0, token.Length) != 0) return false;
            if (notBefore != '\0' && Pos + token.Length < text.Length && text[Pos + token.Length] == notBefore) return false;
            Pos += token.Length;
            return true;
        }
    }
}
