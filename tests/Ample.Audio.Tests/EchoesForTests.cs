using Ample.Audio.Streaming;

namespace Ample.Audio.Tests;

/// <summary>#2515: the planning length of a feedback loop is counted in the engine's own maths and is the least count that falls below the floor.</summary>
public sealed class EchoesForTests
{
    [Theory]
    [InlineData(0.001)]
    [InlineData(0.01)]
    public void Every_feedback_gives_the_least_echo_count_below_the_floor(double floor)
    {
        Assert.Equal(1, StreamingEffects.EchoesFor(0, floor));
        for (int feedback = 1; feedback <= 90; feedback++)
        {
            int echoes = StreamingEffects.EchoesFor(feedback, floor);
            // the least n with g^n at or below the floor, counted by multiplication; on an exact power (10 % to -60 dB is 3) rounding may go either way
            int Least(double limit)
            {
                double level = 1;
                int n = 0;
                while (level > limit) { level *= feedback / 100.0; n++; }
                return n;
            }

            Assert.InRange(echoes - 1, Least(floor * (1 + 1e-9)), Least(floor * (1 - 1e-9)));
        }

        Assert.Equal(StreamingEffects.EchoesFor(90, floor), StreamingEffects.EchoesFor(99, floor));   // capped at 90 %
    }
}
