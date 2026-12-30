using Ample.Audio.Engine;
using Ample.Audio.Voice;

namespace Ample.Audio.Tests;

/// <summary>What a voice does not work out again for every sample gives the number it gave before, bit for bit.</summary>
public sealed class VoiceCostTests
{
    private const int Rate = 48000;

    [Fact]
    public void The_sine_and_the_cosine_alone_are_those_of_the_pair()
    {
        foreach (double x in Enumerable.Range(-4000, 8001).Select(i => i * 0.0137).Concat([1e6, -1e6, 1e12, double.NaN, double.PositiveInfinity]))
        {
            (double sin, double cos) = EngineMath.SinCos(x);
            Assert.Equal(BitConverter.DoubleToInt64Bits(sin), BitConverter.DoubleToInt64Bits(EngineMath.Sin(x)));
            Assert.Equal(BitConverter.DoubleToInt64Bits(cos), BitConverter.DoubleToInt64Bits(EngineMath.Cos(x)));
        }
    }

    [Fact]
    public void The_velocity_of_a_key_is_the_velocity_curve()
    {
        for (int v = 0; v < 128; v++) Assert.Equal(EnvelopeSpec.NectarVelocity(v / 127.0), EnvelopeSpec.NectarVelocity(v));
    }

    [Theory]
    [InlineData("nectar")]
    [InlineData("octaves")]
    public void A_cutoff_that_moves_and_stands_still_is_the_cutoff_worked_out_anew(string law)
    {
        FilterSpec spec = new("lowpass", "clean", 12, 1200, 20) { EnvelopeLaw = law, EnvelopeAmount = 40, KeyTracking = 50, Velocity = 30 };
        Filters.CutoffBefore before = new();
        for (int i = 0; i < 400; i++)
        {
            // each of the values changes at its own pace, and stands still in between
            double written = 400 + (100 * (i / 7)), envelope = i / 13 / 31.0;
            int note = 40 + (i / 50), velocity = 1 + (i / 90 * 30);
            Assert.Equal(Filters.CutoffFor(spec, written, note, velocity, envelope, Rate), Filters.CutoffFor(spec, written, note, velocity, envelope, Rate, ref before));
        }
    }

    [Theory]
    [InlineData("linear")]
    [InlineData("exponential")]
    [InlineData("logarithmic")]
    [InlineData("s-curve")]
    public void A_release_is_exactly_silent_from_where_the_voice_ends(string curve)
    {
        foreach (double tension in new[] { 0, 0.3, 0.5, 1 })
        {
            foreach (int note in new[] { 24, 60, 100 })
            {
                EnvelopeSpec e = new(Release: 33.3, ReleaseCurve: curve, Tension: tension, KeyScaling: 0.4);
                long silent = Envelope.SilentAfter(e, note, Rate) ?? throw new InvalidOperationException("no end");
                Assert.Equal(0, Envelope.Level(e, 30000 + silent, 30000, Rate, 100, note));
                Assert.Equal(0, Envelope.Level(e, 30000 + (4 * silent), 30000, Rate, 100, note));
                Assert.True(Envelope.Level(e, 30000 + silent - 2, 30000, Rate, 100, note) > 0);
            }
        }
    }

    [Fact]
    public void Two_envelopes_with_another_tension_by_turns_keep_their_own_curve()
    {
        double soft = Envelope.Shape("exponential", 0.4, 0.1), sharp = Envelope.Shape("logarithmic", 0.4, 0.9);
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(soft, Envelope.Shape("exponential", 0.4, 0.1));
            Assert.Equal(sharp, Envelope.Shape("logarithmic", 0.4, 0.9));
        }

        Assert.Equal((1 - EngineMath.Exp(-1.9 * 0.4)) / (1 - EngineMath.Exp(-1.9)), soft, 14);
    }

    [Fact]
    public void A_note_end_with_a_tail_has_no_silent_place() => Assert.Null(Envelope.SilentAfter(new EnvelopeSpec(NoteEnd: "nectar"), 60, Rate));
}
