using Ample.Audio.Stk;

namespace Ample.Audio.Tests;

/// <summary>
/// STK's Iir resizes its input and output vectors to zeros when an order changes. No model changes an order after the filter has played (the
/// reference cases cannot see it), so the filter itself is checked here: after a new order it plays as a new filter with those coefficients.
/// </summary>
public sealed class StkIirTests
{
    private static double[] Play(StkIir filter, int count)
    {
        double[] y = new double[count];
        for (int i = 0; i < count; i++) y[i] = filter.Tick(i % 7 == 0 ? 1.0 : -0.25 * (i % 3));
        return y;
    }

    [Theory]
    [InlineData(new[] { 0.2, 0.3, 0.1 }, new[] { 1.0, -0.5 })]   // the numerator grows: the inputs start again from zero
    [InlineData(new[] { 0.4 }, new[] { 1.0, -0.3, 0.2, 0.1 })]   // the denominator grows: the outputs start again from zero
    public void A_new_order_starts_from_zero_state(double[] b, double[] a)
    {
        StkIir played = new();
        played.SetCoefficients([0.5, 0.25], [1.0, -0.2, 0.1]);
        Play(played, 50);
        played.SetCoefficients(b, a);
        StkIir fresh = new();
        fresh.SetCoefficients(b, a);
        Assert.Equal(Play(fresh, 50), Play(played, 50));
    }

    [Fact]
    public void The_same_order_keeps_the_state()
    {
        StkIir played = new();
        played.SetCoefficients([0.5, 0.25], [1.0, -0.2]);
        Play(played, 50);
        played.SetCoefficients([0.4, 0.2], [1.0, -0.1]);
        StkIir fresh = new();
        fresh.SetCoefficients([0.4, 0.2], [1.0, -0.1]);
        Assert.NotEqual(Play(fresh, 50), Play(played, 50));
    }
}
