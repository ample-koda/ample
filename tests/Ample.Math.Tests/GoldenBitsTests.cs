using System.Globalization;
using Ample.Audio.Engine;
using Ample.Speech;

namespace Ample.Audio.Tests;

/// <summary>
/// The golden table spec-tests/engine-math/golden-bits.tsv (written by tools/gen-math-golden.mjs): every row is one function of <see cref="EngineMath"/> or
/// <see cref="DeterministicMath"/> at one input, with the bits it must give. The browser twins read the same rows (web/lib/test/math-golden-bits.test.mjs).
/// A NaN, input or result, counts as 7FF8000000000000 on both sides.
/// </summary>
public sealed class GoldenBitsTests
{
    private const string NaNBits = "7FF8000000000000";

    [Fact]
    public void Every_row_gives_the_recorded_bits_of_the_function()
    {
        var failures = new List<string>();
        int rows = 0;
        foreach (string line in Rows())
        {
            string[] cells = line.Split('\t');
            Assert.Equal(4, cells.Length);
            rows++;
            double a = FromHex(cells[1]);
            double b = cells[2] == "-" ? 0.0 : FromHex(cells[2]);
            string actual = Bits(Call(cells[0], a, b));
            if (actual != cells[3])
            {
                failures.Add($"{cells[0]}({cells[1]}{(cells[2] == "-" ? string.Empty : ", " + cells[2])}): expected {cells[3]}, got {actual}");
            }
        }

        Assert.True(rows > 6000, $"only {rows} rows in spec-tests/engine-math/golden-bits.tsv");
        Assert.True(failures.Count == 0, $"{failures.Count} rows differ, the first ones:{Environment.NewLine}{string.Join(Environment.NewLine, failures.Take(20))}");
    }

    private static double Call(string function, double a, double b) => function switch
    {
        "EngineMath.Asin" => EngineMath.Asin(a),
        "EngineMath.Atan2" => EngineMath.Atan2(a, b),
        "EngineMath.Cbrt" => EngineMath.Cbrt(a),
        "EngineMath.Sin" => EngineMath.Sin(a),
        "EngineMath.Cos" => EngineMath.Cos(a),
        "EngineMath.Tan" => EngineMath.Tan(a),
        "EngineMath.SinCos.Sin" => EngineMath.SinCos(a).Sin,
        "EngineMath.SinCos.Cos" => EngineMath.SinCos(a).Cos,
        "EngineMath.Exp" => EngineMath.Exp(a),
        "EngineMath.Exp10" => EngineMath.Exp10(a),
        "EngineMath.Exp2" => EngineMath.Exp2(a),
        "EngineMath.Tanh" => EngineMath.Tanh(a),
        "EngineMath.Log" => EngineMath.Log(a),
        "EngineMath.Log2" => EngineMath.Log2(a),
        "EngineMath.Log10" => EngineMath.Log10(a),
        "EngineMath.Pow" => EngineMath.Pow(a, b),
        "DeterministicMath.Exp" => DeterministicMath.Exp(a),
        "DeterministicMath.Exp2" => DeterministicMath.Exp2(a),
        "DeterministicMath.Exp10" => DeterministicMath.Exp10(a),
        "DeterministicMath.Sin" => DeterministicMath.Sin(a),
        "DeterministicMath.Cos" => DeterministicMath.Cos(a),
        "DeterministicMath.SinAndCos.Sin" => DeterministicMath.SinAndCos(a).Sin,
        "DeterministicMath.SinAndCos.Cos" => DeterministicMath.SinAndCos(a).Cos,
        _ => throw new InvalidOperationException("no C# call for " + function),
    };

    private static double FromHex(string hex) => BitConverter.Int64BitsToDouble(unchecked((long)Convert.ToUInt64(hex, 16)));

    private static string Bits(double value) => double.IsNaN(value) ? NaNBits : BitConverter.DoubleToInt64Bits(value).ToString("X16", CultureInfo.InvariantCulture);

    private static IEnumerable<string> Rows()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string file = Path.Combine(dir.FullName, "spec-tests", "engine-math", "golden-bits.tsv");
            if (File.Exists(file))
            {
                return File.ReadAllLines(file).Where(line => line.Length > 0 && !line.StartsWith('#') && !line.StartsWith("function\t", StringComparison.Ordinal));
            }
        }

        throw new DirectoryNotFoundException("spec-tests/engine-math/golden-bits.tsv not found");
    }
}
