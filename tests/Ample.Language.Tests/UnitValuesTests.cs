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
        Assert.Null(UnitValues.WrongUnit("1 kHz", "Hz"));   // read as 1000 Hz
        Assert.Null(UnitValues.WrongUnit("0.5 s", "ms"));
        Assert.Equal("kHz", UnitValues.WrongUnit("1 kHz", "dB"));
    }
}

/// <summary>A value with a prefixed unit of the declared one is written in the declared unit.</summary>
public sealed class UnitPrefixTests
{
    [Theory]
    [InlineData("1 kHz", "Hz", "1000 Hz")]
    [InlineData("1kHz", "Hz", "1000 Hz")]
    [InlineData("1.2 kHz", "Hz", "1200 Hz")]
    [InlineData("0.5 s", "ms", "500 ms")]
    [InlineData("2s", "ms", "2000 ms")]
    [InlineData("300 ms", "s", "0.3 s")]
    [InlineData("1000 Hz", "Hz", "1000 Hz")]
    [InlineData("12 dB", "dB", "12 dB")]
    [InlineData("12", "Hz", "12")]
    [InlineData("loud", "Hz", "loud")]
    [InlineData("auto(1:200, 3:3000)", "Hz", "auto(1:200, 3:3000)")]
    [InlineData("1 kHz", null, "1 kHz")]
    [InlineData("1 kHz", "ms", "1 kHz")]
    public void The_prefixed_unit_is_written_in_the_declared_unit(string written, string? unit, string expected) =>
        Assert.Equal(expected, UnitValues.Normalize(written, unit));
}
