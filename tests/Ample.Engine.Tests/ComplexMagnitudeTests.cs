using System.Globalization;
using System.Numerics;

namespace Ample.Core.Tests;

/// <summary>
/// #2515: the length of a bin is Complex.Abs (Complex.Magnitude) in denoise and autotune, and the browser twin ports its formula (engine-math.mjs magnitude,
/// a port of double.Hypot). Both sides read the same 4000 pairs of spec-tests/engine-math/magnitudes.tsv (web/lib/test/sample-math-twins.test.mjs checks the
/// port), so a .NET that changes Complex.Abs is found here before the twin drifts from the build.
/// </summary>
public sealed class ComplexMagnitudeTests
{
    private static string[] Rows()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string file = Path.Combine(dir.FullName, "spec-tests", "engine-math", "magnitudes.tsv");
            if (File.Exists(file)) return [.. File.ReadAllLines(file).Where(line => line.Length > 0 && !line.StartsWith('#'))];
        }

        throw new DirectoryNotFoundException("spec-tests/engine-math/magnitudes.tsv not found");
    }

    private static double Parse(string text) => double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);

    [Fact]
    public void Complex_abs_gives_the_recorded_length_of_every_pair_bit_for_bit()
    {
        string[] rows = Rows();
        Assert.Equal(4000, rows.Length);
        foreach (string row in rows)
        {
            string[] parts = row.Split('\t');
            Assert.Equal(3, parts.Length);
            double re = Parse(parts[0]), im = Parse(parts[1]), expected = Parse(parts[2]);
            Assert.Equal(BitConverter.DoubleToInt64Bits(expected), BitConverter.DoubleToInt64Bits(Complex.Abs(new Complex(re, im))));
            Assert.Equal(BitConverter.DoubleToInt64Bits(expected), BitConverter.DoubleToInt64Bits(new Complex(im, -re).Magnitude));
            Assert.Equal(BitConverter.DoubleToInt64Bits(expected), BitConverter.DoubleToInt64Bits(double.Hypot(re, im)));
        }
    }
}
