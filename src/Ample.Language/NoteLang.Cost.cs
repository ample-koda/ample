using System.Globalization;
using System.Numerics;
using System.Text;

namespace Ample.Language;

public static partial class NotePipeline
{
    /// <summary>What a step costs when its values are big (security finding 158): the fuel counts steps, and one step on a number that doubled its length
    /// thirty times, or on a list that holds itself twice at every level, is no small step. The twin is the block "the cost of big values" in web/lib/note-lang.mjs.</summary>
    private sealed partial class Interp
    {
        /// <summary>The longest whole number, and the longest top or bottom of a fraction, that a calculation may make (bits; about 78,900 digits).</summary>
        internal const int MaxNumberBits = 262_144;

        /// <summary>The most characters of a value that a message or a debugger shows.</summary>
        internal const int MaxShownText = 4_096;

        private enum TextForm { Shown, Exact, Literal }

        private static long BitsOf(BigInteger n) => BigInteger.Abs(n).GetBitLength();

        private static long BitsOf(Rat r) => Math.Max(BitsOf(r.N), BitsOf(r.D));

        private static long BitsOf(Val v) => v switch
        {
            IntV i => BitsOf(i.V),
            FloatV { Exact: { } e } => BitsOf(e),
            QuantV q => BitsOf(q.V),
            RangeV { From: not RangeV, To: not RangeV } r => Math.Max(BitsOf(r.From), BitsOf(r.To)),
            _ => 0,
        };

        /// <summary>Charges extra fuel, before the work it pays for.</summary>
        private void Spend(long steps, Node? at)
        {
            fuel += steps;
            if (allowance is not null && !allowance.Take(steps)) throw new LangFailure("cap-time", allowance.Message, at);
            if (fuel > FuelLimit) throw new LangFailure("fuel", $"The helper code used more than {FuelLimit} evaluation steps (the limit of the song is limits.fuel)", at);
        }

        private static void CheckNumberSize(long bits, Node at)
        {
            if (bits > MaxNumberBits) throw new LangFailure("memory", $"A number made here would take {bits} bits; a number may take at most {MaxNumberBits} bits (about 78900 digits)", at);
        }

        /// <summary>Charges a calculation on two whole numbers by their length and refuses a result that is too long.</summary>
        private void SpendWhole(string op, BigInteger a, BigInteger b, Node at)
        {
            long x = BitsOf(a), y = BitsOf(b), longest = Math.Max(x, y);
            if (op == "*") CheckNumberSize(x + y, at);
            else if (op is "+" or "-") CheckNumberSize(longest + 1, at);
            Spend((op is "*" or "%" ? (x * y) >> 17 : 0) + (longest >> 8), at);
        }

        /// <summary>Charges a calculation on two fractions (it multiplies them crosswise and looks for the common divisor) and refuses a result that is too long.</summary>
        private void SpendRat(Rat a, Rat b, bool makes, Node? at)
        {
            long bits = BitsOf(a) + BitsOf(b) + 1;
            if (makes) CheckNumberSize(bits, at!);
            Spend((bits * bits) >> 17, at);
        }

        /// <summary>Charges turning a number into digits (or taking it apart), whose time grows with the square of its length.</summary>
        private void SpendText(Val v, Node? at)
        {
            long bits = BitsOf(v);
            Spend(((bits * bits) >> 17) + (bits >> 8), at);
        }

        private Val Spent(Val v, Node? at)
        {
            SpendText(v, at);
            return v;
        }

        /// <summary>Charges reading a whole number from a text, and refuses one that is too long; true, so that it can stand in a condition.</summary>
        private bool SpendDigits(string text, Node at)
        {
            int start = text.Length > 0 && text[0] is '-' or '+' ? 1 : 0;
            if (text.Length == start || text.AsSpan(start).ContainsAnyExceptInRange('0', '9')) return true;
            long bits = (text.Length - start) * 10L / 3;
            CheckNumberSize(bits, at);
            Spend(((bits * bits) >> 17) + (bits >> 8), at);
            return true;
        }

        private string ValText(Val v) => WriteValue(v, TextForm.Shown);

        /// <summary>A value as text. It walks with its own stack (a value can be nested deeper than the real stack holds) and stops at the limit: a list that
        /// shares its items is small in memory and 2^depth long as text. With <paramref name="cut"/> the text is cut there, without it a text over the limit is refused.</summary>
        private string WriteValue(Val value, TextForm form, int cut = 0)
        {
            int limit = cut > 0 ? cut : MaxTextLength;
            string comma = form == TextForm.Exact ? "," : ", ", colon = form == TextForm.Exact ? ":" : ": ";
            StringBuilder sb = new();
            Stack<object> todo = new();
            todo.Push(value);
            while (todo.TryPop(out object? next))
            {
                switch (next)
                {
                    case string part: sb.Append(part); break;
                    case ListV l:
                        sb.Append('[');
                        todo.Push("]");
                        for (int i = l.Items.Count - 1; i >= 0; i--)
                        {
                            todo.Push(l.Items[i]);
                            if (i > 0) todo.Push(comma);
                        }

                        break;
                    case RecordV r:
                        sb.Append('{');
                        todo.Push("}");
                        List<(string Key, Val Value)> fields = form == TextForm.Exact ? [.. r.Fields.OrderBy(f => f.Key, StringComparer.Ordinal)] : r.Fields;
                        for (int i = fields.Count - 1; i >= 0; i--)
                        {
                            todo.Push(fields[i].Value);
                            todo.Push((i > 0 ? comma : string.Empty) + fields[i].Key + colon);
                        }

                        break;
                    case RangeV r:
                        todo.Push(r.To);
                        todo.Push(r.Inclusive ? "..=" : "..");
                        todo.Push(r.From);
                        break;
                    case Val leaf:
                        SpendText(leaf, null);
                        sb.Append(form == TextForm.Exact ? ExactLeaf(leaf) : form == TextForm.Literal && leaf is StrV s ? "\"" + s.V.Replace('"', '\'') + "\"" : ShownLeaf(leaf));
                        break;
                }

                if (sb.Length <= limit) continue;
                if (cut > 0) return sb.ToString(0, cut) + "...";
                throw new LangFailure("memory", $"This value is more than {MaxTextLength} characters long when it is written out; a text may be at most {MaxTextLength} characters", null);
            }

            if (cut == 0) Spend(sb.Length / 256, null);
            return sb.ToString();
        }

        private string ShownLeaf(Val v) => v switch
        {
            IntV i => i.V.ToString(CultureInfo.InvariantCulture),
            FloatV f => f.Exact is { } e ? DecimalText(e) : NumberText(f.V),
            BoolV b => b.V ? "true" : "false",
            StrV s => "\"" + s.V + "\"",
            QuantV { Dim: "length" } q => (ToMicro(q.V, "beats", tempo) ?? 0).ToString(CultureInfo.InvariantCulture) + "ticks",
            QuantV { Dim: "time" } q => DecimalText(q.V, 6) + "s",
            QuantV { Dim: "percent" } q => DecimalText(q.V * Rat.Of(100), 6) + "%",
            QuantV { Dim: "interval" } q => DecimalText(q.V, 6) + "st",
            QuantV q => DecimalText(q.V, 6) + "dB",
            WordV w => w.V,
            SeedV sd => sd.Text,
            NowV n => n.T.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture),
            ErrorV e => e.Type + "(" + e.Message + ")",
            NotesV => "notes",
            _ => "nothing",
        };

        private static string ExactLeaf(Val v) => v switch
        {
            IntV i => i.V.ToString(CultureInfo.InvariantCulture),
            FloatV f => (f.Exact ?? RatOfDouble(f.V)).ToString(),
            QuantV q => q.Dim + ":" + q.V,
            StrV s => "\"" + s.V + "\"",
            BoolV b => b.V ? "true" : "false",
            WordV w => w.V,
            SeedV sd => sd.Text,
            NowV n => n.T.ToString("O", CultureInfo.InvariantCulture),
            ErrorV e => "error:" + e.Type + ":" + e.Message,
            NotesV n => "notes:" + n.Recipe,
            _ => "unit",
        };
    }
}
