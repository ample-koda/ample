using Ample.Audio.Engine;
using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>The float take of ample 2 (owner, 2026-12-08): read by 16-bit blocks as the nearest step, placed and given channels without rounding,
/// and rounded once by the master with TPDF dither that is the same for a range and the whole song.</summary>
[Trait("Category", "Engine")]
public sealed class FloatTakeTests
{
    private const int Rate = 8000;
    private const int PerBar = 400;

    private static float[] Sine(int frames, double hz, double level) => [.. Enumerable.Range(0, frames).Select(i => (float)(level * Math.Sin(2 * Math.PI * hz * i / Rate)))];

    [Fact]
    public void A_float_take_keeps_every_sample_and_a_16_bit_reader_gets_the_nearest_step()
    {
        float[] left = [0f, 0.5f / 32768, -1.5f / 32768, 0.25f, -1.25f, 2f, 1e-7f];
        float[] right = [.. left.Select(v => -v)];
        byte[] mono = FloatTake.Encode(left, null, Rate), stereo = FloatTake.Encode(left, right, Rate);

        Assert.True(FloatTake.Is(mono));
        Assert.False(FloatTake.Is(Wav.Encode([1, 2], Rate)));
        Assert.Equal(left, FloatTake.Decode(mono).Left);
        Assert.Equal(right, FloatTake.Decode(stereo).Right);
        short[] expected = [0, 1, -2, 8192, short.MinValue, short.MaxValue, 0];
        Assert.Equal(expected, Wav.Decode(mono).Samples);
        Assert.Equal(expected, StereoWav.Decode(stereo).Buffer.Left);
        Assert.Equal([.. expected.Select(v => v == short.MinValue ? short.MaxValue : v == short.MaxValue ? short.MinValue : (short)-v)], StereoWav.Decode(stereo).Buffer.Right);
    }

    [Fact]
    public void A_16_bit_take_reads_as_float_exactly()
    {
        short[] samples = [0, 1, -1, short.MaxValue, short.MinValue, 1234];
        Assert.Equal([.. samples.Select(v => v / 32768f)], FloatTake.Decode(Wav.Encode(samples, Rate)).Left);
    }

    [Fact]
    public void Placing_a_float_take_moves_it_without_rounding()
    {
        float[] clip = Sine(600, 440, 0.001);
        byte[] placed = BlockTiming.Place(FloatTake.Encode(clip, null, Rate), 2, new BarRange(1, 4), PerBar);

        Assert.True(FloatTake.Is(placed));
        float[] left = FloatTake.Decode(placed).Left;
        Assert.Equal(4 * PerBar, left.Length);
        Assert.Equal(clip, left[PerBar..(PerBar + 600)]);
        Assert.All(left[..PerBar], v => Assert.Equal(0f, v));
    }

    [Theory]
    [InlineData("mono")]
    [InlineData("stereo")]
    public void Channels_mono_or_stereo_keep_a_float_take_float(string mode)
    {
        float[] l = Sine(100, 300, 0.0001), r = Sine(100, 500, 0.0003);
        byte[] input = mode == "mono" ? FloatTake.Encode(l, r, Rate) : FloatTake.Encode(l, null, Rate);
        byte[] output = ChannelMode.Apply([new RenderOutput("audio", input)], mode)[0].Data;

        Assert.True(FloatTake.Is(output));
        (float[] left, float[] right, bool stereo, _) = FloatTake.Decode(output);
        Assert.Equal(mode == "stereo", stereo);
        Assert.Equal(mode == "mono" ? [.. l.Select((v, i) => (float)((v + (double)r[i]) / 2))] : l, left);
        if (stereo) Assert.Equal(l, right);
    }

    [Fact]
    public void The_dither_is_two_uniform_values_and_keeps_digital_silence()
    {
        float[] quiet = [.. Enumerable.Repeat(0.25f / 32768, 20000)];
        short[] dithered = FloatTake.Dither(quiet, 0, 0, 0);
        // x + d + 0.5 with d in (-1, 1) and x a quarter step: the step is 0 or 1, never further
        Assert.All(dithered, v => Assert.InRange(v, (short)-1, (short)1));
        double mean = dithered.Average(v => (double)v);
        Assert.InRange(mean, 0.2, 0.3);   // TPDF dither keeps the mean of the signal (0.25 step)
        Assert.All(FloatTake.Dither(new float[1000], 7, 1, 123), v => Assert.Equal(0, v));
    }

    [Fact]
    public void A_range_gets_the_dither_of_the_same_frames_of_the_whole_song()
    {
        float[] whole = Sine(4 * PerBar, 440, 0.0003);
        short[] all = FloatTake.Dither(whole, 5, 1, 0);
        short[] range = FloatTake.Dither(whole.AsSpan(2 * PerBar), 5, 1, 2 * PerBar);
        Assert.Equal(all[(2 * PerBar)..], range);
        Assert.NotEqual(all, FloatTake.Dither(whole, 5, 0, 0));   // the two sides get their own noise
    }

    [Fact]
    public async Task The_master_rounds_a_float_mix_once_and_a_16_bit_mix_as_before()
    {
        BlockNode block = new() { Type = "master", Name = "master" };
        IBlockRenderer master = BuiltInRenderers.All.First(r => r.BlockType == "master");
        async Task<byte[]> Master(byte[] mix) => (await master.RenderAsync(
            new RenderRequest(block, EngineRig.Spec.Templates["master"], Rate, PerBar, 1, 4, new HashSet<int>([1, 2, 3, 4]), new Dictionary<string, byte[]> { ["mix"] = mix }, 0, Path.GetTempPath()),
            CancellationToken.None)).First(o => o.Role == "master").Data;

        // a quiet sine in float: the master's 16 bits carry it with dither, not a rounded copy of a rounded take
        float[] quiet = Sine(4 * PerBar, 440, 2.0 / 32768);
        byte[] fromFloat = await Master(FloatTake.Encode(quiet, null, Rate));
        Assert.False(FloatTake.Is(fromFloat));
        short[] heard = Wav.Decode(fromFloat).Samples;
        Assert.Equal(FloatTake.Dither(FloatMaster.Limit(-100, Rate, quiet)[0], 0, 0, 0), heard);
        Assert.NotEqual([.. quiet.Select(FloatTake.Round)], heard);

        // a 16-bit mix goes through the 16-bit limiter as before
        short[] plain = [.. Enumerable.Range(0, 4 * PerBar).Select(i => (short)((i * 97 % 20000) - 10000))];
        Assert.Equal(AudioEffects.LimitAudio(Wav.Encode(plain, Rate), -100), await Master(Wav.Encode(plain, Rate)));
    }

    /// <summary>The input of the shared case (also in web/lib/test/float-take.test.mjs): only additions, multiplications and divisions, rounded to float.</summary>
    internal static float[] SharedInput(int frames, double amplitude, int step) => [.. Enumerable.Range(0, frames).Select(i => (float)((((long)i * step % 20001) - 10000) / 10000.0 * amplitude))];

    [Fact]
    public void The_master_of_the_shared_case_gives_the_samples_the_browser_twin_gives()
    {
        float[] left = SharedInput(9000, 1.7, 7919), right = SharedInput(9000, 0.0004, 104729);
        float[][] limited = FloatMaster.Limit(-150, 44100, left, right);
        short[] l = FloatTake.Dither(limited[0], 0, 0, 44100), r = FloatTake.Dither(limited[1], 0, 1, 44100);
        byte[] bytes = new byte[(l.Length + r.Length) * 2];
        Buffer.BlockCopy(l, 0, bytes, 0, l.Length * 2);
        Buffer.BlockCopy(r, 0, bytes, l.Length * 2, r.Length * 2);
        // the same number is in web/lib/test/float-take.test.mjs
        Assert.Equal(SharedHash, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant());
    }

    private const string SharedHash = "844779dfe36e8aa08d5c7d8ec58404dbeed97427206cec5c654b521b8d25c9c2";

    [Fact]
    public void The_float_limiter_holds_the_ceiling_of_the_16_bit_limiter()
    {
        float[] loud = Sine(4 * PerBar, 220, 1.6);
        float[] limited = FloatMaster.Limit(-100, Rate, loud)[0];
        double ceiling = 32767.0 * FixedAudio.GainFromCentiDb(-100) / 32768 / 32768;
        Assert.True(limited.Max(Math.Abs) <= ceiling + 1e-6, $"peak {limited.Max(Math.Abs)} over {ceiling}");
        Assert.True(limited.Max(Math.Abs) > ceiling * 0.95);
    }

    [Fact]
    public void The_frames_of_a_float_take_read_from_the_header_are_the_frames_it_decodes_to()
    {
        float[] samples = [.. Enumerable.Range(0, 777).Select(i => i / 1000f)];
        byte[] mono = FloatTake.Encode(samples, null, 44100), stereo = FloatTake.Encode(samples, samples, 44100);
        Assert.Equal(777, Wav.Frames(mono));
        Assert.Equal(777, Wav.Decode(mono).Samples.Length);
        Assert.Equal(777, Wav.Frames(stereo));
        Assert.Equal(777, StereoWav.Frames(stereo));
        Assert.Equal(777, StereoWav.Decode(stereo).Buffer.Length);
    }
}
