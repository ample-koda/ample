using Ample.Storage.Takes;

namespace Ample.Core.Tests;

/// <summary>A data or take id is checked before it is used as a file name: exactly "sha256:" and 64 lower-case hex digits, and nothing after them (not even a line break).</summary>
public sealed class TakebankIdTests
{
    private static readonly string Hex = new('a', 64);

    [Fact]
    public void A_well_formed_id_is_accepted()
    {
        Assert.True(Takebank.IsId("sha256:" + Hex));
        Assert.True(Takebank.IsId("sha256:" + string.Concat(Enumerable.Repeat("0123456789abcdef", 4))));
    }

    [Fact]
    public void An_id_with_anything_after_the_hex_digits_is_refused_also_a_line_break()
    {
        // $ in a pattern also matches before a last line break, so these used to pass
        Assert.False(Takebank.IsId("sha256:" + Hex + "\n"));
        Assert.False(Takebank.IsId("sha256:" + Hex + "\r\n"));
        Assert.False(Takebank.IsId("sha256:" + Hex + " "));
        Assert.False(Takebank.IsId("sha256:" + Hex + "/../x"));
    }

    [Fact]
    public void An_id_of_another_shape_is_refused()
    {
        Assert.False(Takebank.IsId(null));
        Assert.False(Takebank.IsId(string.Empty));
        Assert.False(Takebank.IsId("sha256:" + Hex[1..]));
        Assert.False(Takebank.IsId("sha256:" + Hex + "a"));
        Assert.False(Takebank.IsId("sha256:" + new string('A', 64)));
        Assert.False(Takebank.IsId("md5:" + Hex));
        Assert.False(Takebank.IsId("..\\" + Hex));
    }
}
