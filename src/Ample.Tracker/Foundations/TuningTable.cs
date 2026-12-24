using Ample.Speech;

namespace Ample.Tracker.Foundations;

public sealed partial class TuningTable
{
    private const int Most = 1024;
    private readonly double[] ratios;   // from the root, without the group's own ratio at the end
    private readonly double group;
    private readonly string name;

    private TuningTable(double[] ratios, double group, string name)
    {
        this.ratios = ratios;
        this.group = group;
        this.name = name;
    }

    public partial int Steps => ratios.Length;

    public partial double GroupRatio => group;

    public partial string Name => name;

    public static partial TuningTable Equal(int steps, double ratio)
    {
        if (steps < 1 || steps > Most) throw new ArgumentException("A scale has 1 to 1024 steps.");
        if (!(ratio > 1) || !(ratio <= 1024)) throw new ArgumentException("The ratio of a group is above 1 and at most 1024.");
        double[] table = new double[steps];
        double octaves = Logs.Log2(ratio);
        for (int i = 0; i < steps; i++) table[i] = i == 0 ? 1.0 : DeterministicMath.Exp2(octaves * i / steps);
        return new TuningTable(table, ratio, $"{steps} equal steps");
    }

    public static partial TuningTable FromRatios(IReadOnlyList<double> ratios, string name)
    {
        ArgumentNullException.ThrowIfNull(ratios);
        if (ratios.Count < 1 || ratios.Count > Most) throw new ArgumentException("A scale has 1 to 1024 steps.");
        double[] table = new double[ratios.Count];
        table[0] = 1.0;
        for (int i = 0; i < ratios.Count; i++)
        {
            double r = ratios[i];
            if (!(r > 0) || !(r <= 1048576)) throw new ArgumentException($"Step {i + 1} is not a ratio above 0.");
            if (i + 1 < ratios.Count) table[i + 1] = r;
        }

        double group = ratios[ratios.Count - 1];
        if (!(group > 1)) throw new ArgumentException("The last step, the ratio of the group, must be above 1.");
        return new TuningTable(table, group, name);
    }

    /// <summary>The scale of a Scala file, or what is wrong with it.</summary>
    internal static ScalaScale ReadScala(string text)
    {
        List<double> found = [];
        string[] said = ["", ""];
        int line = ScalaSteps(text, found, said);
        return new ScalaScale(line == 0 ? FromRatios(found, said[0]) : null, said[1], line);
    }

    //js-skip
    public static partial bool TryParseScala(string text, out TuningTable? table, out string error, out int line)
    {
        ArgumentNullException.ThrowIfNull(text);
        List<double> found = [];
        string[] said = ["", ""];
        line = ScalaSteps(text, found, said);
        error = said[1];
        table = line == 0 ? FromRatios(found, said[0]) : null;
        return line == 0;
    }

    //js: // Reads the text of a Scala file: { table, error, line }; table is null when the text is wrong.
    //js: static parseScala(text) {
    //js:   const found = [], said = ['', ''], line = TuningTable.scalaSteps(text, found, said);
    //js:   return { table: line === 0 ? TuningTable.fromRatios(found, said[0]) : null, error: said[1], line };
    //js: }

    /// <summary>Reads the lines of a Scala file: 0, or the line that is wrong. said[0] is the description, said[1] the error.</summary>
    private static int ScalaSteps(string text, List<double> found, string[] said)
    {
        string[] lines = text.Split('\n');
        int count = -1;
        bool described = false;
        for (int i = 0; i < lines.Length; i++)
        {
            string l = lines[i].Trim();
            if (l.StartsWith('!')) continue;
            if (!described) { described = true; said[0] = l; continue; }
            if (count == found.Count) break;
            if (l.Length == 0) continue;
            string word = FirstWord(l);
            if (count < 0)
            {
                count = Num.Int(word, -1);
                if (count >= 1 && count <= Most) continue;
                said[1] = "the number of steps must be 1 to 1024";
                return i + 1;
            }

            double ratio = ScalaRatio(word);
            if (!(ratio > 0) || !(ratio <= 1048576))
            {
                said[1] = $"'{word}' is no pitch: write cents with a point (701.955) or a ratio (3/2)";
                return i + 1;
            }

            found.Add(ratio);
        }

        if (count > 0 && found.Count == count && found[count - 1] > 1) return 0;
        said[1] = count < 0 ? "the number of steps is missing" : found.Count < count ? $"{count - found.Count} steps are missing"
            : "the last step, where the scale repeats, must be above 1/1";
        return lines.Length;
    }

    private static string FirstWord(string text)
    {
        int end = 0;
        while (end < text.Length && text[end] != ' ' && text[end] != '\t') end++;
        return text[..end];
    }

    private static double ScalaRatio(string word)
    {
        if (word.Contains('.', StringComparison.Ordinal))
        {
            double cents = Num.Parse(word);
            return Math.Abs(cents) <= 24000 ? DeterministicMath.Exp2(cents / 1200) : 0;
        }

        int slash = word.IndexOf('/', StringComparison.Ordinal);
        if (slash < 0) return Num.Int(word, 0);
        int below = Num.Int(word[(slash + 1)..], 0);
        return below < 1 ? 0 : (double)Num.Int(word[..slash], 0) / below;
    }

    public partial string ToScala()
    {
        string text = $"! made by AMPLE\n!\n{name}\n {ratios.Length}\n!\n";
        for (int i = 1; i < ratios.Length; i++) text += $" {Num.Fixed(1200 * Logs.Log2(ratios[i]), 6)}\n";
        return text + $" {Num.Fixed(1200 * Logs.Log2(group), 6)}\n";
    }

    public partial double Ratio(int step)
    {
        int n = ratios.Length, turn = (int)Math.Floor((double)step / n), at = step - turn * n;
        double ratio = ratios[at];
        for (; turn > 0; turn--) ratio *= group;
        for (; turn < 0; turn++) ratio /= group;
        return ratio;
    }

    public partial double Cents(int step) => 1200 * Logs.Log2(Ratio(step));
}

/// <summary>What a Scala file gave.</summary>
internal sealed class ScalaScale
{
    /// <summary>Makes it.</summary>
    internal ScalaScale(TuningTable? table, string error, int line)
    {
        Table = table;
        Error = error;
        Line = line;
    }

    /// <summary>The scale; null when the text is wrong.</summary>
    internal TuningTable? Table { get; }

    /// <summary>What is wrong.</summary>
    internal string Error { get; }

    /// <summary>The line that is wrong, from 1; 0 when none is.</summary>
    internal int Line { get; }
}
