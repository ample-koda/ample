namespace Ample.Serendipity.Tests;

/// <summary>R3: Koda moves with the music.</summary>
public sealed class KodaVibeTests
{
    private static void Run(KodaVibe vibe, double ms, Func<double, double> level)
    {
        for (double t = 0; t < ms; t += 16) vibe.Step(level(t), 16);
    }

    [Fact]
    public void Beats_give_a_pace_and_silence_stops_the_movement()
    {
        KodaVibe vibe = new();
        Run(vibe, 4000, t => t % 400 < 32 ? 0.9 : 0.05);
        Assert.True(vibe.Active);
        Assert.True(vibe.Amp > 0.9);
        Assert.InRange(vibe.Period, 360, 440);

        Run(vibe, 3000, _ => 0);
        Assert.False(vibe.Active);
        Assert.True(vibe.Amp < 0.01);
    }

    [Fact]
    public void A_busy_Koda_sways_less()
    {
        KodaVibe vibe = new();
        Run(vibe, 1200, t => t % 500 < 32 ? 0.9 : 0.05);
        vibe.Step(0.9, 16);
        (double lift, double squash, double lean) = vibe.Pose(soft: false);
        (double softLift, double softSquash, double softLean) = vibe.Pose(soft: true);
        Assert.True(Math.Abs(softLift) <= Math.Abs(lift));
        Assert.True(softSquash <= squash);
        Assert.True(Math.Abs(softLean) <= Math.Abs(lean));
    }

    [Fact]
    public void A_dancing_face_goes_back_to_happy_between_the_others()
    {
        Assert.Equal(KodaEmotion.Excited, KodaLayer.DanceFace(KodaEmotion.Happy, 0.1));
        Assert.Equal(KodaEmotion.InLove, KodaLayer.DanceFace(KodaEmotion.Happy, 0.9));
        Assert.Equal(KodaEmotion.Happy, KodaLayer.DanceFace(KodaEmotion.InLove, 0.1));
    }
}
