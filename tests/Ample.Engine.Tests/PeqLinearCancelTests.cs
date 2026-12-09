using Ample.Audio.Engine;

namespace Ample.Core.Tests;

/// <summary>External review 5, finding 19: the fixed linear-phase filter obeys the cancellation token.</summary>
public sealed class PeqLinearCancelTests
{
    [Fact]
    public void The_fixed_linear_filter_stops_when_it_is_cancelled()
    {
        double[] x = new double[200_000];
        double[] kernel = new double[1025];
        kernel[512] = 1;
        using CancellationTokenSource source = new();
        source.Cancel();
        Assert.Throws<OperationCanceledException>(() => PeqLinear.Filter(x, kernel, source.Token));
        Assert.Equal(x.Length, PeqLinear.Filter(x, kernel).Length);
    }
}
