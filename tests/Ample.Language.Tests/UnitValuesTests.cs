namespace Ample.Language.Tests;

/// <summary>A number with its declared unit is the same number; another unit is never taken for it.</summary>
public sealed class UnitValuesTests
{
    [Theory]
    [InlineData("-3 dB", "dB", "-3")]
    [InlineData("-3dB", "dB", "-3")]
    [InlineData("-3 db", "dB", "-3")]
    [InlineData("105 Hz", "Hz", "105")]
    [InlineData("30%", "%", "30")]
    [InlineData("1.5", "dB", "1.5")]
    public void The_declared_unit_is_optional(string written, string unit, string bare) => Assert.Equal(bare, UnitValues.Bare(written, unit));

    [Theory]
    [InlineData("-3 Hz", "dB")]
    [InlineData("loud", "dB")]
    [InlineData("auto(1:0, 4:-6)", "dB")]
    [InlineData("3 dB", null)]
    public void Anything_else_is_left_as_written(string written, string? unit) => Assert.Equal(written, UnitValues.Bare(written, unit));

    [Fact]
    public void Another_unit_is_named()
    {
        Assert.Equal("Hz", UnitValues.WrongUnit("-3 Hz", "dB"));
        Assert.Null(UnitValues.WrongUnit("-3 dB", "dB"));
        Assert.Null(UnitValues.WrongUnit("-3", "dB"));
        Assert.Null(UnitValues.WrongUnit("loud", "dB"));
    }
}
