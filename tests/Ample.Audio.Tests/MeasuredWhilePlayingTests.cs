using Ample.Audio.Streaming;
using Ample.Testing;

namespace Ample.Audio.Tests;

/// <summary>
/// The blocks that need a measurement of their whole input, while the song plays: another loudness of a normalize with limit on is worked out next to the sound,
/// and a denoise whose input has no take yet (Pulse) passes the sound until the noise floor is learnt.
/// </summary>
public sealed class MeasuredWhilePlayingTests
{
    private const int Rate = 44100;

    private static short[] Noise(int frames, int level) => [.. Enumerable.Range(0, frames).Select(i => (short)((i * 7919L % ((2 * level) + 1)) - level))];

    private static int[] Stereo(short[] mono) => [.. mono.SelectMany(v => new[] { (int)v, v })];

    private static Func<string, string> Loud(string loudness) => name => name switch { "mode" => "loudness", "limit" => "on", "loudness" => loudness, _ => string.Empty };

    [Fact]
    public void Another_loudness_plays_at_once_and_ends_on_the_gain_of_the_build()
    {
        short[] sound = Noise(3 * Rate, 6000);
        for (int i = 0; i < sound.Length; i += 9000) sound[i] = 30000;   // peaks: the limiter has work
        Ample.Audio.Engine.SampleMath math = Ample.Audio.Engine.SampleMath.Legacy;
        NormalizeAnalysis measured = StreamingEffects.Analyse([sound, sound], Rate, math, Loud("-14"));
        Assert.True(StreamingEffects.Normalize(Loud("-14"), measured, 2).Exact);

        IStreamingEffect turned = StreamingEffects.Normalize(Loud("-8"), measured, 2);
        int[] first = Stereo(sound);
        turned.Process(first, sound.Length);
        Assert.Contains(first, v => v != 0);
        Assert.True(SpinWait.SpinUntil(() => turned.Exact, TimeSpan.FromSeconds(60)), "the gain of the new loudness never landed");   // test-pattern-ok: a hang limit
        turned.Process(Stereo(sound), sound.Length);   // the move to it

        IStreamingEffect known = StreamingEffects.Normalize(Loud("-8"), measured, 2);   // now it is known: the gain of the build from the first frame
        Assert.True(known.Exact);
        int[] a = Stereo(sound), b = Stereo(sound);
        turned.Reset();
        turned.Process(a, sound.Length);
        known.Process(b, sound.Length);
        Assert.Equal(b, a);
        Assert.All(b, v => Assert.InRange(v, -32440, 32440));   // the ceiling of -0.1 dB
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_denoise_passes_the_sound_until_the_floor_is_learnt_and_then_takes_the_noise_away(bool floats)
    {
        StreamTiming timing = new(1, Rate, Rate, Rate, 4, 4, floats, floats);
        short[] noise = Noise(4 * Rate, 300);
        NormalizeLater later = new();
        IStreamingEffect stream = StreamingEffects.DenoiseLater(_ => string.Empty, later, Rate, 2, timing);
        Assert.False(stream.Exact);
        int late = stream.LatencyFrames;
        double[] Play(int from, int to)
        {
            int[] steps = Stereo(noise[from..to]);
            if (floats)
            {
                float[] sound = [.. steps.Select(v => v / 32768f)];
                ((IFloatStreamingEffect)stream).ProcessFloat(sound, to - from, from);
                return [.. sound.Select(v => v * 32768.0)];
            }

            stream.Process(steps, to - from, from);
            return [.. steps.Select(v => (double)v)];
        }

        double[] before = Play(0, Rate);
        for (int i = late + 4096; i < Rate; i++) Assert.InRange(before[2 * i] - noise[i - late], -1.01, 1.01);   // the sound itself, one look-ahead later

        later.Land(new NormalizeAnalysis(0, null)
        {
            Denoise = floats
                ? new DenoiseInput([[.. noise.Select(v => v / 32768f)], [.. noise.Select(v => v / 32768f)]], Rate)
                : new DenoiseInput([noise, noise], Rate),
        });
        Assert.True(stream.Exact);
        double[] after = Play(Rate, 4 * Rate);
        double Level(double[] sound, int from) => Math.Sqrt(sound[(2 * from)..].Average(v => v * v));
        Assert.True(Level(after, 2 * Rate) < Level(before, Rate / 2) / 2, "the noise is at least 6 dB down once its floor is known");
        double jump = Enumerable.Range(1, Rate).Max(i => Math.Abs(after[2 * i] - after[2 * (i - 1)]));
        Assert.True(jump <= 620, $"no click where the floor lands: the largest step is {jump}, the noise itself steps up to 600");
    }

    [Theory]
    [InlineData("shift", "7", false)]
    [InlineData("bands", "9", false)]
    [InlineData("bands", "9", false, true)]   // the first measurement fails in a way nobody counted on: the next one is still made
    [InlineData("low", "auto(1:100, 3:900)", false)]
    [InlineData("gain", "-9", true)]   // the gain and the mix are put on what was measured: right at once
    [InlineData("mix", "auto(1:100, 3:20)", true)]
    public void A_vocoder_with_another_value_plays_at_once_and_ends_on_the_scales_of_that_value(string name, string value, bool atOnce, bool fails = false)
    {
        const int Frames = 2 * Rate;
        StreamTiming timing = TwinTimings.Sixteen(1, Rate / 2, Rate, Rate);
        short[] carrier = [.. Enumerable.Range(0, Frames).Select(i => (short)((i * 110 % Rate * 16000L / Rate) - 8000))];
        short[] voice = [.. Noise(Frames, 7000).Select((v, i) => (short)(i / 3000 % 2 * v))];
        string Before(string n) => string.Empty;
        string After(string n) => n == name ? value : string.Empty;
        VocoderInput Measure(Func<string, string> text, VocoderAgain? again) => VocoderInput.Measure([voice], [carrier, carrier], Rate, text, 0, timing, again);
        int measurements = 0;
        VocoderInput measured = Measure(Before, new VocoderAgain(
            text => fails && Interlocked.Increment(ref measurements) == 1 ? throw new NotSupportedException("a measurement that fails") : Measure(text, null)));
        int[] Play(IStreamingEffect effect)
        {
            int[] sound = Stereo(carrier), key = Stereo(voice);
            effect.Reset();
            for (int at = 0; at < Frames; at += 441) ((IKeyedStreamingEffect)effect).Process(sound.AsSpan(2 * at, 882), key.AsSpan(2 * at, 882), 441, at);
            return sound;
        }

        if (fails)
        {
            _ = StreamingEffects.Vocoder(n => n == name ? "11" : string.Empty, measured, 2, timing);
            Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref measurements) == 1, TimeSpan.FromSeconds(60)), "nothing was measured");   // test-pattern-ok: a hang limit
        }

        IStreamingEffect turned = StreamingEffects.Vocoder(After, measured, 2, timing)!;
        if (atOnce) Assert.True(turned.Exact);
        else Assert.Contains(Play(turned), v => Math.Abs(v) > 500);   // heard, on the scales there are
        Assert.True(SpinWait.SpinUntil(() => turned.Exact, TimeSpan.FromSeconds(60)), "the scales of the new value never landed");   // test-pattern-ok: a hang limit
        _ = Play(turned);
        int[] made = Play(StreamingEffects.Vocoder(After, Measure(After, null), 2, timing)!);
        Assert.Equal(made, Play(turned));
        Assert.NotEqual(made, Play(StreamingEffects.Vocoder(Before, measured, 2, timing)!));
    }

    [Fact]
    public void Of_the_values_asked_for_during_a_measurement_only_the_newest_are_measured()
    {
        using ManualResetEventSlim open = new();
        int runs = 0;
        short[] sound = Noise(2000, 5000);
        VocoderAgain again = new(text =>
        {
            Interlocked.Increment(ref runs);
            open.Wait();
            return VocoderInput.Measure([sound], [sound], Rate, text, 0);
        });
        VocoderInput input = VocoderInput.Measure([sound], [sound], Rate, _ => string.Empty, 0, null, again);
        IStreamingEffect[] turned = [.. Enumerable.Range(1, 12).Select(i =>
        {
            string shift = i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return StreamingEffects.Vocoder(n => n == "shift" ? shift : string.Empty, input, 2)!;
        })];
        open.Set();
        Assert.True(SpinWait.SpinUntil(() => turned[^1].Exact, TimeSpan.FromSeconds(60)));   // test-pattern-ok: a hang limit
        Assert.InRange(runs, 1, 2);
    }

    [Theory]
    [InlineData("tremolo", "rate", "auto(1:1.5, 9:7)")]
    [InlineData("ringmod", "wobble_rate", "auto(1:1.5, 9:7)")]
    public void A_twin_whose_rate_moves_says_when_its_counts_reach_a_place_late_in_the_song(string type, string name, string value)
    {
        StreamTiming timing = new(1, 2 * Rate, Rate, Rate, 4, 4, true, true);
        IStreamingEffect? Make(string moving) => StreamingEffects.Create(type, n => n == name ? moving : string.Empty, Rate, 2, timing: timing);
        const long Late = 4L * 60 * Rate;
        Assert.NotNull(StreamingEffects.WithPlaces(() => Make(value), out PlacesAhead ahead));
        Assert.False(ahead.Reach(Late));   // four minutes of counts are not there yet at the moment the twin is made
        Assert.True(SpinWait.SpinUntil(() => ahead.Reach(Late), TimeSpan.FromSeconds(60)));   // test-pattern-ok: a hang limit
    }

    [Fact]
    public void A_steady_ring_mod_tone_far_into_the_song_is_the_tone_walked_from_the_start()
    {
        StreamTiming timing = TwinTimings.Sixteen(1, 2 * Rate, Rate, Rate);
        const int Late = 5000 * 512;   // 58 seconds
        int[] At(bool jump)
        {
            IStreamingEffect effect = StreamingEffects.WithPlaces(
                () => StreamingEffects.Create("ringmod", n => n == "frequency" ? "317.3 Hz" : string.Empty, Rate, 2, timing: timing), out PlacesAhead ahead)!;
            if (jump) Assert.True(SpinWait.SpinUntil(() => ahead.Reach(Late), TimeSpan.FromSeconds(60)));   // test-pattern-ok: a hang limit
            int[] sound = new int[2 * 512];
            for (int at = jump ? Late : 0; at <= Late; at += 512)
            {
                Array.Fill(sound, 9000);
                effect.Process(sound, 512, at);
            }

            return sound;
        }

        int[] walked = At(false);
        Assert.Equal(walked, At(true));
        Assert.True(walked.Distinct().Count() > 50);
    }

    [Fact]
    public void Of_the_counts_of_a_dragged_curve_the_one_asked_for_and_the_newest_go_first()
    {
        StreamTiming timing = new(1, 2 * Rate, Rate, Rate, 4, 4, true, true);
        List<(IStreamingEffect Twin, PlacesAhead Ahead)> steps = [];
        for (int i = 0; i < 24; i++)
        {
            string value = $"auto(1:1.{i + 10}, 9:6)";
            IStreamingEffect twin = StreamingEffects.WithPlaces(
                () => StreamingEffects.Create("ringmod", n => n == "wobble_rate" ? value : string.Empty, Rate, 2, timing: timing), out PlacesAhead ahead)!;
            steps.Add((twin, ahead));
        }

        steps[3].Ahead.Ask();

        const long Late = 9L * 60 * Rate;
        Assert.True(SpinWait.SpinUntil(() => steps[3].Ahead.Reach(Late) && steps[^1].Ahead.Reach(Late), TimeSpan.FromSeconds(60)));   // test-pattern-ok: a hang limit
        Assert.Contains(steps, s => !s.Ahead.Reach(Late));
    }
}
