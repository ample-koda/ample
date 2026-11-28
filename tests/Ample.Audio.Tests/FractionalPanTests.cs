using Ample.Audio.Engine;

namespace Ample.Audio.Tests;

/// <summary>A pan position with a decimal part lies between the two table positions; a whole position is the table's own gain.</summary>
public sealed class FractionalPanTests
{
    [Fact]
    public void A_whole_position_is_the_table_and_a_fraction_lies_between()
    {
        for (int pan = -PanTable.Range; pan < PanTable.Range; pan++)
        {
            Assert.Equal(PanTable.LeftGain(pan), PanTable.LeftGainCenti(pan * 100));
            Assert.Equal(PanTable.RightGain(pan), PanTable.RightGainCenti(pan * 100));
            Assert.InRange(PanTable.RightGainCenti((pan * 100) + 50), PanTable.RightGain(pan), PanTable.RightGain(pan + 1));
        }
    }
}
