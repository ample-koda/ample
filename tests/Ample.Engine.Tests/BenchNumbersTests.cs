namespace Ample.Core.Tests;

/// <summary>What <see cref="BenchNumbers"/> takes and refuses.</summary>
public sealed class BenchNumbersTests
{
    [Fact]
    public void Numbers_in_range_are_taken_and_nothing_set_is_the_fallback()
    {
        Assert.Equal(3, BenchNumbers.One("RUNS", null, 3, 10));
        Assert.Equal(3, BenchNumbers.One("RUNS", string.Empty, 3, 10));
        Assert.Equal(10, BenchNumbers.One("RUNS", "10", 3, 10));
        Assert.Equal([4, 12], BenchNumbers.List("THREADS", null, [4, 12], 256));
        Assert.Equal([1, 256], BenchNumbers.List("THREADS", "1, 256", [4, 12], 256));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("11")]
    [InlineData("1.5")]
    [InlineData("four")]
    [InlineData("99999999999999999999")]
    public void A_number_that_cannot_be_used_is_refused_by_name(string text)
    {
        Assert.Contains("RUNS", Assert.Throws<ArgumentException>(() => BenchNumbers.One("RUNS", text, 3, 10)).Message, StringComparison.Ordinal);
        Assert.Contains("RUNS", Assert.Throws<ArgumentException>(() => BenchNumbers.List("RUNS", "4," + text, [4], 10)).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(",")]
    [InlineData("4,")]
    [InlineData("4,,12")]
    public void A_list_with_a_hole_is_refused(string text) => Assert.Throws<ArgumentException>(() => BenchNumbers.List("THREADS", text, [4], 256));
}
