using Ample.Audio.Engine;

namespace Ample.Audio.Tests;

/// <summary>The mda-piano block against numbers worked out by hand from the formulas of mdaPiano.cpp.</summary>
public sealed class MdaPianoTests
{
    private const int Rate = 44100;

    // the knobs of the keys of the song this port was matched on (muffle 78.4 %, velocity-muffle 25.1 %, width 50 %, detune 24.6 %)
    private static readonly MdaPianoRenderer.Knobs Keys = new(0.5f, 0.5f, 0.5f, 0f, 0.784f, 0.251f, 0.376f, 0.5f, 0f, 0.5f, 0.246f, 0.5f);

    private static (float[] Left, float[] Right) Play(MdaPianoRenderer.Knobs knobs, int note, int velocity, int held, int length)
    {
        float[] l = new float[length], r = new float[length];
        MdaPianoRenderer.Render(knobs, [(0L, (long)held, note, velocity)], Rate, l, r);
        return (l, r);
    }

    private static double Rms(float[] a, float[] b, int from, int count)
    {
        double sum = 0;
        for (int i = from; i < from + count; i++) sum += (a[i] * (double)a[i]) + (b[i] * (double)b[i]);
        return Math.Sqrt(sum / count);
    }

    [Fact]
    public void The_same_notes_give_the_same_samples()
    {
        (float[] l1, float[] r1) = Play(Keys, 77, 127, Rate, 2 * Rate);
        (float[] l2, float[] r2) = Play(Keys, 77, 127, Rate, 2 * Rate);
        Assert.Equal(l1, l2);
        Assert.Equal(r1, r2);
        Assert.True(Rms(l1, r1, 0, Rate) > 0.01);
    }

    [Theory]
    [InlineData(2.0)]
    [InlineData(0.0078 * 127)]
    [InlineData(0.0078)]
    [InlineData(1.0)]
    public void The_logarithm_is_the_logarithm(double x)
    {
        Assert.Equal(Math.Log(x), MdaPianoRenderer.Ln(x), 14);
    }

    [Fact]
    public void Velocity_127_against_64_is_the_power_of_the_sensitivity()
    {
        // with velocity-muffle 0 the filter does not depend on velocity, so the whole note scales by env = (0.5 + s) * (0.0078 v)^s, s = 1 + 2 * 0.376 = 1.752
        MdaPianoRenderer.Knobs knobs = Keys with { VelocityMuffle = 0f };
        (float[] l1, float[] r1) = Play(knobs, 77, 127, Rate, Rate);
        (float[] l2, float[] r2) = Play(knobs, 77, 64, Rate, Rate);
        double measured = 20 * Math.Log10(Rms(l1, r1, 0, Rate) / Rms(l2, r2, 0, Rate));
        Assert.Equal(20 * 1.752 * Math.Log10(127.0 / 64), measured, 2);   // 10.43 dB
    }

    [Fact]
    public void A_held_note_decays_at_the_rate_of_the_decay_knob()
    {
        // decay 50 %: d = 1, per second exp(-0.6 + 0.033 * 77 - 1) nepers = 22.26 dB at note 77
        (float[] l, float[] r) = Play(Keys, 77, 127, 3 * Rate, 3 * Rate);
        double drop = 20 * Math.Log10(Rms(l, r, Rate / 2, Rate / 10) / Rms(l, r, (3 * Rate) / 2, Rate / 10));
        Assert.InRange(drop, 22.26 - 0.6, 22.26 + 0.6);
    }

    [Fact]
    public void A_note_off_releases_below_note_94_and_not_from_94_on()
    {
        // release 50 %: exp(2 + 0.017 * 77 - 1) nepers per second = 87.0 dB/s at note 77
        (float[] l, float[] r) = Play(Keys, 77, 127, Rate / 2, 2 * Rate);
        double drop = 20 * Math.Log10(Rms(l, r, (Rate / 2) + 2205, 2205) / Rms(l, r, Rate / 2 + 6615, 2205));
        Assert.InRange(drop, (87.0 * 0.1) - 0.6, (87.0 * 0.1) + 0.6);
        (float[] hl, float[] hr) = Play(Keys, 94, 127, Rate / 2, 2 * Rate);
        (float[] kl, float[] kr) = Play(Keys, 94, 127, 2 * Rate, 2 * Rate);
        Assert.Equal(kl, hl);
        Assert.Equal(kr, hr);
    }

    [Fact]
    public void Rounding_to_nearest_moves_the_step_where_truncation_drops_more_than_half()
    {
        // note 77: 65536 * 0.5 * exp(0.05776226505 * (1 - 3.5 * 0.077 * 0.246^2)) = 34683.80, so truncate plays 34683 and nearest 34684;
        // note 75 (30908.07) plays the same step both ways
        (float[] t77, _) = Play(Keys, 77, 127, Rate, Rate);
        (float[] n77, _) = Play(Keys with { Nearest = true }, 77, 127, Rate, Rate);
        Assert.NotEqual(t77, n77);
        (float[] t75, _) = Play(Keys, 75, 127, Rate, Rate);
        (float[] n75, _) = Play(Keys with { Nearest = true }, 75, 127, Rate, Rate);
        Assert.Equal(t75, n75);
    }

    [Fact]
    public void Width_0_gives_the_same_left_and_right()
    {
        (float[] l, float[] r) = Play(Keys with { Width = 0f }, 77, 127, Rate, Rate);
        Assert.Equal(l, r);
        (float[] wl, float[] wr) = Play(Keys, 77, 127, Rate, Rate);
        Assert.NotEqual(wl, wr);
    }
}
