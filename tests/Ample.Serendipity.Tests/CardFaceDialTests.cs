namespace Ample.Serendipity.Tests;

/// <summary>F5.1: a dial on a card's face turned by hand writes a value in its range, on its decimals, logarithmic where the range is.</summary>
public sealed class CardFaceDialTests
{
    private static CardFaceItem Dial(double min, double max, int decimals = 0, bool log = false) =>
        new("cut", 0, "0") { Property = "cut", Min = min, Max = max, Decimals = decimals, Log = log };

    [Theory]
    [InlineData(0, "0")]
    [InlineData(0.5, "50")]
    [InlineData(1, "100")]
    [InlineData(-3, "0")]
    [InlineData(9, "100")]
    public void A_linear_dial_writes_its_part_of_the_range(double part, string expected) =>
        Assert.Equal(expected, CardFace.ValueAt(Dial(0, 100), part));

    [Fact]
    public void A_log_dial_is_halfway_at_the_geometric_middle() =>
        Assert.Equal("2000", CardFace.ValueAt(Dial(200, 20000, 0, true), 0.5));

    [Fact]
    public void Decimals_are_kept_and_a_bad_part_is_the_bottom()
    {
        Assert.Equal("0.25", CardFace.ValueAt(Dial(0, 1, 2), 0.25));
        Assert.Equal("0", CardFace.ValueAt(Dial(0, 1, 2), double.NaN));
    }
}
