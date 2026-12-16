using Ample.Audio.Streaming;

namespace Ample.Audio.Tests;

/// <summary>The live twin of an automated mix is in hundredths of a percent, as the engine blends it; it was in percent, which played nearly dry.</summary>
public sealed class LiveMixCurveTests
{
    [Fact]
    public void A_mix_curve_is_in_hundredths_of_a_percent()
    {
        StreamTiming timing = Ample.Testing.TwinTimings.Sixteen(1, 1000, 1000, 1000);
        Assert.Equal(10000, LiveCurve.OfMix("auto(1:100, 3:100)", timing)!.At(0));
        Assert.Equal(4050, LiveCurve.OfMix("auto(1:40.5, 3:40.5)", timing)!.At(500));
    }
}
