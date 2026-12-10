using Ample.Audio.Voice;

namespace Ample.Audio.Engine;

/// <summary>
/// The sound of a <c>width</c> 2.0 block, one frame at a time: the side signal up to ten times, the middle and the side levels, and the side taken out
/// below the mono-below frequency (two one-pole low-passes of it are subtracted). The build runs it over the whole take, the live twin
/// (<c>StreamingEffects</c>, Fuse) per buffer, so the two give the same samples.
/// </summary>
internal sealed class WidthTwo
{
    private readonly WidthPatch patch;
    private readonly double cut;
    private double low1, low2;

    /// <summary>Initializes a new instance of the <see cref="WidthTwo"/> class.</summary>
    /// <param name="patch">The image section.</param>
    /// <param name="rate">Samples per second.</param>
    public WidthTwo(WidthPatch patch, int rate)
    {
        this.patch = patch;
        cut = patch.MonoBelowHz > 0 ? 1 - EngineMath.Exp(-2 * Math.PI * Math.Min(patch.MonoBelowHz, rate * 0.49) / rate) : 0;
    }

    /// <summary>One frame.</summary>
    /// <param name="left">The left sample, replaced.</param>
    /// <param name="right">The right sample, replaced.</param>
    /// <param name="width">The width in percent at this frame.</param>
    public void Next(ref double left, ref double right, double width)
    {
        double mid = (left + right) / 2, side = (left - right) / 2;
        if (cut > 0)
        {
            low1 += cut * (side - low1);
            low2 += cut * (low1 - low2);
            side -= low2;
        }

        side = side * width / 100 * patch.Side;
        mid *= patch.Mid;
        left = mid + side;
        right = mid - side;
    }

    /// <summary>Forgets the filter memories (a seek).</summary>
    public void Reset() => low1 = low2 = 0;

    /// <summary>The filter memories, for a saved state.</summary>
    public (double Low1, double Low2) State
    {
        get => (low1, low2);
        set => (low1, low2) = value;
    }
}
