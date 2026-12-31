using Ample.Audio.Streaming;
using Ample.Testing;

namespace Ample.Audio.Tests;

/// <summary>
/// The keys keep the gain of a normalize while its instrument gets other numbers (<see cref="NormalizeGuard"/>): what comes out is never louder than the measured take was with
/// that gain, whatever comes in and however long the buffers are.
/// </summary>
public sealed class NormalizeGuardTests
{
    private const int Rate = 44100;
    private const double Peak = 1000, Gain = 8, Ceiling = Peak * Gain / 32768;

    private static StreamingEffects.NormalizeStream Stream(bool held)
    {
        NormalizeGuard guard = new();
        if (held) guard.Hold();
        return new StreamingEffects.NormalizeStream(Gain, 2) { Floats = true, Guard = guard, Ceiling = Peak * Gain };
    }

    // a knob that is let go does not let go of a written change, and the other way round
    [Fact]
    public void Each_reason_holds_it_by_itself()
    {
        NormalizeGuard guard = new();
        guard.Hold();
        guard.Turn(true);
        guard.Turn(false);
        Assert.True(guard.Held);
        guard.Turn(true);
        guard.Release();
        Assert.True(guard.Held);
        guard.Turn(false);
        Assert.False(guard.Held);
    }

    // half as loud on the right
    private static float[] Sound(string kind, int frames)
    {
        float[] made = new float[frames * 2];
        for (int f = 0; f < frames; f++)
        {
            double sine = Math.Sin(2 * Math.PI * 110 * f / Rate), quiet = Peak / 32768 / 2;
            double left = kind switch
            {
                "attack" => f < 1920 ? quiet * sine : 0.9 * Math.Cos(2 * Math.PI * 110 * f / Rate),   // the loudest sample is the first of a buffer, of 128 and of 1920
                "opens" => sine * Math.Min(0.9, quiet * Math.Pow(10, f / (double)Rate * 2)),   // a filter that opens under a held note: 40 dB in a second
                _ => quiet * sine,
            };
            (made[f * 2], made[(f * 2) + 1]) = ((float)left, (float)(left / 2));
        }

        return made;
    }

    private static float[] Through(StreamingEffects.NormalizeStream stream, float[] sound, int buffer)
    {
        float[] made = [.. sound];
        for (int at = 0; at < made.Length; at += buffer * 2)
        {
            int n = Math.Min(buffer, (made.Length - at) / 2);
            stream.ProcessFloat(made.AsSpan(at, n * 2), n, at / 2);
        }

        return made;
    }

    [Theory]
    [InlineData("attack", 128)]
    [InlineData("attack", 1920)]
    [InlineData("opens", 128)]
    [InlineData("opens", 1920)]
    public void Nothing_comes_out_above_the_ceiling(string kind, int buffer)
    {
        float[] sound = Sound(kind, 2 * Rate);
        float[] made = Through(Stream(held: true), sound, buffer);
        Assert.InRange(made.Max(Math.Abs), Ceiling * 0.99, Ceiling * 1.000001);
        Assert.Equal(Through(Stream(held: true), sound, 441), made);   // the size of a buffer changes nothing
        for (int f = 0; f < made.Length / 2; f++) Assert.Equal(made[f * 2] / 2, made[(f * 2) + 1], 1e-6f);   // both sides fall together
        for (int f = 1; f < made.Length / 2 && kind == "opens"; f++)
        {
            Assert.True(Math.Abs(made[f * 2] - made[(f - 1) * 2]) < Ceiling * 0.02, $"a step at frame {f}");   // a sine of 110 Hz has 0.0157 of its top per frame
        }
    }

    // one loud chord does not make all that follows softer
    [Fact]
    public void Under_a_held_guard_the_gain_comes_back_after_a_rest()
    {
        StreamingEffects.NormalizeStream stream = Stream(held: true);
        float[] loud = Sound("attack", Rate)[(1920 * 2)..];
        _ = Through(stream, loud, 441);
        double low = stream.Gain;
        Assert.True(low < Gain / 10, $"the gain did not fall: {low}");
        _ = Through(stream, Sound("quiet", Rate / 2), 441);
        Assert.Equal(low, stream.Gain);
        _ = Through(stream, Sound("quiet", 7 * Rate), 441);   // 29 dB at 6 dB in a second
        Assert.Equal(Gain, stream.Gain);
        Assert.True(Through(stream, loud, 441).Max(Math.Abs) <= Ceiling * 1.000001, "the next chord is too loud");
    }

    [Fact]
    public void A_sound_that_stays_under_the_ceiling_keeps_the_whole_gain()
    {
        float[] sound = Sound("quiet", Rate);
        Assert.Equal(Through(Stream(held: false), sound, 512), Through(Stream(held: true), sound, 512));
    }

    // a measured normalize is the build: the guard is there, and does nothing until the instrument changes
    [Fact]
    public void Until_it_is_held_the_normalize_is_the_one_without_a_guard()
    {
        static string Values(string name) => name switch { "mode" => "loudness", "loudness" => "-14", "max_gain" => "48", "peak" => "-1", _ => string.Empty };
        NormalizeAnalysis analysis = new(Peak, -40);
        int[] sound = [.. Sound("attack", Rate).Select(v => (int)(v * 32767))], plain = [.. sound], guarded = [.. sound];
        StreamingEffects.Normalize(Values, analysis, 2).Process(plain, Rate);
        NormalizeGuard guard = new();
        IStreamingEffect stream = StreamingEffects.Normalize(Values, analysis with { Guard = guard }, 2);
        stream.Process(guarded, Rate);
        Assert.Equal(plain, guarded);
        guard.Hold();
        int[] held = [.. sound];
        stream.Process(held, Rate);
        Assert.True(held.Max(Math.Abs) < plain.Max(Math.Abs), "the guard does nothing");
    }

    // an echo before the normalize rings on with the loud sound after the knob is back, and its first one can come later than the sound
    [Fact]
    public void What_still_rings_after_the_guard_is_let_go_stays_under_the_ceiling()
    {
        NormalizeGuard guard = new();
        StreamingEffects.NormalizeStream stream = new(Gain, 2) { Floats = true, Guard = guard, Ceiling = Peak * Gain };
        float[] loud = Sound("attack", Rate)[(1920 * 2)..];
        guard.Turn(true);
        Assert.InRange(Through(stream, loud, 441).Max(Math.Abs), Ceiling * 0.99, Ceiling * 1.000001);
        guard.Turn(false);
        foreach (double after in new[] { 0.1, 1, 4 })
        {
            double before = stream.Gain;
            for (int i = 0; i < (int)(after * 100); i++)
            {
                _ = Through(stream, Sound("quiet", 441), 441);
                Assert.InRange(stream.Gain / before, 1, 1.025);   // 0.2 dB in 10 ms at most: no step
                before = stream.Gain;
            }

            Assert.True(Through(stream, loud, 441).Max(Math.Abs) <= Ceiling * 1.000001, $"an echo after {after} s is too loud");
        }

        _ = Through(stream, Sound("quiet", Rate * (StreamingEffects.NormalizeStream.LookSeconds + 1)), 441);
        Assert.Equal(Gain, stream.Gain);
        Assert.Equal(Through(new(Gain, 2) { Floats = true }, loud, 441), Through(stream, loud, 441));   // the build again, to the bit
    }

    [Fact]
    public void A_guard_that_is_let_go_gives_the_whole_gain_back()
    {
        NormalizeGuard guard = new();
        StreamingEffects.NormalizeStream stream = new(Gain, 2) { Floats = true, Guard = guard, Ceiling = Peak * Gain };
        guard.Hold();
        _ = Through(stream, Sound("attack", Rate), 512);
        Assert.True(stream.Gain < Gain / 2, $"the gain did not fall: {stream.Gain}");
        guard.Release();
        _ = Through(stream, Sound("quiet", 2 * Rate), 512);   // 29 dB at 20 dB in a second, after 50 ms
        Assert.Equal(Gain, stream.Gain);
    }

    // a measurement that landed while the bar still runs: held before the bar line, the gain comes down once and not twice
    [Fact]
    public void A_gain_that_still_moves_to_its_measurement_is_not_taken_down_twice()
    {
        NormalizeGuard guard = new();
        guard.Hold();
        StreamingEffects.NormalizeStream stream = new(1, 2, TwinTimings.Sixteen(1, 10_000, Rate, Rate), provisional: true) { Guard = guard, Ceiling = 500 };
        stream.Process(new int[200], 100);
        stream.Retarget(0.5);
        int[] sound = [.. Enumerable.Repeat(1000, 2 * 20_000)];
        stream.Process(sound, 20_000);
        Assert.All(sound, s => Assert.Equal(500, s));
    }

    [Fact]
    public void The_guard_makes_no_garbage_on_the_audio_thread()
    {
        StreamingEffects.NormalizeStream stream = Stream(held: true);
        float[] sound = Sound("opens", 512);
        Assert.Null(AudioThreadBytes.Steady(200, _ => stream.ProcessFloat(sound, 512, 0)));
    }
}
