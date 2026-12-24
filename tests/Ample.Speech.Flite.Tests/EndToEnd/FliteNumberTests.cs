using System.Globalization;
using System.Text.RegularExpressions;
using Ample.Speech.Flite.Core;

namespace Ample.Speech.Flite.Tests.EndToEnd;

/// <summary>The numbers of the voice are read by one pass over the text. A pattern with a time limit gave 0 on a computer that stood still, and with it another sound.</summary>
public class FliteNumberTests
{
    [Fact]
    public void Every_short_text_is_read_as_the_pattern_of_a_decimal_number_says()
    {
        Regex pattern = new(@"\A[ \t\n\v\f\r]*[+-]?(?:[0-9]+\.?[0-9]*|\.[0-9]+)(?:[eE][+-]?[0-9]+)?", RegexOptions.CultureInvariant, Regex.InfiniteMatchTimeout);
        const string letters = " +-.07eEx";
        int read = 0;
        for (int length = 0; length <= 5; length++)
        {
            char[] text = new char[length];
            for (int n = 0; n < (int)Math.Pow(letters.Length, length); n++)
            {
                for (int i = 0, rest = n; i < length; i++, rest /= letters.Length) text[i] = letters[rest % letters.Length];
                string s = new(text);
                Match m = pattern.Match(s);
                double want = m.Success ? double.Parse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture) : 0.0;
                double got = Values.Atof(s);
                if (BitConverter.DoubleToInt64Bits(want) != BitConverter.DoubleToInt64Bits(got)) Assert.Fail($"[{s}]: {got}, the pattern says {want}");
                if (m.Success) read++;
            }
        }

        Assert.True(read > 1000, $"{read} texts were a number");
    }

    [Theory]
    [InlineData("\t\n\v\f\r 12.5kg", 12.5)]
    [InlineData("-0.0033", -0.0033)]
    [InlineData("1e", 1)]
    [InlineData("1e+", 1)]
    [InlineData("1.5E-3x", 0.0015)]
    [InlineData("0x10", 0)]
    [InlineData("nan", 0)]
    public void A_number_ends_where_atof_ends_it(string text, double value) => Assert.Equal(value, Values.Atof(text));
}
