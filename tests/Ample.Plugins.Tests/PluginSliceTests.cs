using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>The input slices of a plugin effect: latency and tail run past the end of the input.</summary>
public sealed class PluginSliceTests
{
    [Fact]
    public void A_slice_past_the_end_of_the_input_is_silence_and_does_not_throw()
    {
        float[] input = [1f, 1f, 2f, 2f, 3f, 3f];   // 3 stereo frames
        Assert.Equal([0f, 0f, 0f, 0f], PluginRender.Slice(input, 5, 2));
        Assert.Equal([0f, 0f, 0f, 0f], PluginRender.Slice(input, 3, 2));
    }

    [Fact]
    public void A_slice_over_the_end_is_filled_with_silence()
    {
        float[] input = [1f, 1f, 2f, 2f, 3f, 3f];
        Assert.Equal([3f, 3f, 0f, 0f], PluginRender.Slice(input, 2, 2));
        Assert.Equal([1f, 1f, 2f, 2f], PluginRender.Slice(input, 0, 2));
    }
}
