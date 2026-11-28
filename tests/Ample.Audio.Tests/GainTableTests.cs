using Ample.Audio.Engine;

namespace Ample.Audio.Tests;

/// <summary>The gain of hundredths of a decibel, now one multiplication per call, gives the same numbers as the exact computation for every hundredth from -60 to +48 dB.</summary>
public sealed class GainTableTests
{
    [Fact]
    public void Every_hundredth_of_a_decibel_gives_the_exact_gain()
    {
        const decimal Step = 1.1220184543019634355910389464m;
        const decimal X = 2.3025850929940456840179914547m / 2000m;
        decimal step = 1m, term = 1m;
        for (int n = 1; n <= 12; n++) { term = term * X / n; step += term; }
        decimal[] centi = new decimal[100];
        centi[0] = 1m;
        for (int i = 1; i < 100; i++) centi[i] = centi[i - 1] * step;

        for (int centiDb = -6000; centiDb <= FixedAudio.WideMaxDb * 100; centiDb++)
        {
            int part = ((centiDb % 100) + 100) % 100;
            if (part == 0) continue;   // whole decibels come from the table of whole decibels
            int db = (centiDb - part) / 100;
            decimal g = 1m;
            for (int i = 0; i < Math.Abs(db); i++) g = db > 0 ? g * Step : g / Step;   // the loop as it ran on every call before
            int expected = (int)Math.Round(32768m * g * centi[part], MidpointRounding.AwayFromZero);
            Assert.Equal(expected, FixedAudio.GainFromCentiDb(centiDb));
        }
    }
}
