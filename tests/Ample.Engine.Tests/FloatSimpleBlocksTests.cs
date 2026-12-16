using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>The simple blocks with a float path from ample 3 (reverse, cut, join): they keep every float sample, and in a 16-bit song they round as before.</summary>
public sealed class FloatSimpleBlocksTests
{
    private const int Rate = 8000, Frames = 800;

    // values that are not 16-bit steps and one above full scale
    private static float[] Samples() => [.. Enumerable.Range(0, Frames).Select(i => i == 5 ? 1.7f : (float)((i % 17) * 1e-6 + (i % 3 == 0 ? -3e-6 : 0)))];

    private static async Task<byte[]> RenderAsync(string type, BlockNode block, Dictionary<string, byte[]> inputs, FloatMode mode)
    {
        RenderRequest request = new(block, EngineRig.Spec.Templates[type], Rate, Frames, 1, 1, new HashSet<int> { 1 }, inputs, 0, Path.GetTempPath())
        {
            AmpleVersion = mode == FloatMode.All ? 4 : 3,
            FloatTakes = mode != FloatMode.None,
            FloatAll = mode == FloatMode.All,
        };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == type).RenderAsync(request, CancellationToken.None);
        return outputs.First(o => o.Role is "audio" or "out").Data;
    }

    [Fact]
    public async Task Reverse_keeps_every_float_sample_in_ample_3_and_rounds_in_ample_2()
    {
        float[] left = Samples(), right = [.. left.Select(v => -v)];
        byte[] input = FloatTake.Encode(left, right, Rate);
        BlockNode block = new() { Type = "reverse", Name = "r" };
        byte[] four = await RenderAsync("reverse", block, new Dictionary<string, byte[]> { ["in"] = input }, FloatMode.All);
        Assert.True(FloatTake.Is(four));
        Assert.Equal([.. left.Reverse()], FloatTake.Decode(four).Left);
        Assert.Equal([.. right.Reverse()], FloatTake.Decode(four).Right);
        byte[] three = await RenderAsync("reverse", block, new Dictionary<string, byte[]> { ["in"] = input }, FloatMode.Legacy);
        Assert.False(FloatTake.Is(three));
    }

    [Fact]
    public async Task Cut_keeps_the_float_samples_of_the_stretch_it_keeps()
    {
        float[] left = Samples();
        BlockNode block = new() { Type = "cut", Name = "c" };
        block.Parameters.Add(new Parameter("first", "0.05 s", 0));
        byte[] input = FloatTake.Encode(left, null, Rate);
        byte[] four = await RenderAsync("cut", block, new Dictionary<string, byte[]> { ["in"] = input }, FloatMode.All);
        Assert.True(FloatTake.Is(four));
        float[] kept = FloatTake.Decode(four).Left;
        Assert.Equal(left[..400], kept[..400]);
        Assert.All(kept[400..], v => Assert.Equal(0f, v));
    }

    [Fact]
    public async Task Join_puts_the_float_inputs_one_after_the_other_without_rounding()
    {
        float[] a = Samples()[..100], b = [.. Samples()[..50].Select(v => v * 2)];
        BlockNode block = new() { Type = "join", Name = "j" };
        block.Parameters.Add(new Parameter("seconds", "0.0125", 0));
        byte[] four = await RenderAsync("join", block, new Dictionary<string, byte[]> { ["in1"] = FloatTake.Encode(a, a, Rate), ["in2"] = FloatTake.Encode(b, b, Rate) }, FloatMode.All);
        float[] joined = FloatTake.Decode(four).Left;
        Assert.Equal(a, joined[..100]);
        Assert.Equal(b, joined[200..250]);   // 0.0125 s at 8000 Hz is 100 frames of gap
    }
}

/// <summary>Fade, crossfade, send, splitter, silence and shift keep float samples in ample 3 and round in ample 2.</summary>
public sealed class FloatFadeSendTests
{
    private const int Rate = 8000, Frames = 800;

    private static async Task<IReadOnlyList<RenderOutput>> RunAsync(string type, BlockNode block, Dictionary<string, byte[]> inputs, FloatMode mode)
    {
        RenderRequest request = new(block, EngineRig.Spec.Templates[type], Rate, Frames, 1, 1, new HashSet<int> { 1 }, inputs, 0, Path.GetTempPath())
        {
            AmpleVersion = mode == FloatMode.All ? 4 : 3,
            FloatTakes = mode != FloatMode.None,
            FloatAll = mode == FloatMode.All,
        };
        return await BuiltInRenderers.All.Single(r => r.BlockType == type).RenderAsync(request, CancellationToken.None);
    }

    private static float[] Samples() => [.. Enumerable.Range(0, Frames).Select(i => i == 3 ? 1.9f : (i % 11) * 1e-6f)];

    [Fact]
    public async Task Fade_in_multiplies_the_float_samples_by_the_amount_and_keeps_the_rest_of_the_precision()
    {
        BlockNode block = new() { Type = "fade", Name = "f" };
        block.Parameters.Add(new Parameter("direction", "in", 0));
        block.Parameters.Add(new Parameter("start", "1 bars", 0));
        block.Parameters.Add(new Parameter("length", "1 bars", 0));
        block.Parameters.Add(new Parameter("shape", "linear", 0));
        float[] samples = Samples();
        byte[] four = (await RunAsync("fade", block, new Dictionary<string, byte[]> { ["in"] = FloatTake.Encode(samples, samples, Rate) }, FloatMode.All)).Single(o => o.Role == "out").Data;
        Assert.True(FloatTake.Is(four));
        float[] faded = FloatTake.Decode(four).Left;
        int[] amount = Fades.Amount(Fades.Parse("fadein(1 bars, 1 bars, linear)"), Rate, Frames, 1, Frames);
        Assert.Equal(samples[500] * (amount[500] / 32768f), faded[500]);
        Assert.Equal(samples[3] * (amount[3] / 32768f), faded[3]);
    }

    [Fact]
    public async Task Send_sums_float_inputs_and_scales_the_send_side_by_its_level()
    {
        BlockNode block = new() { Type = "send", Name = "s" };
        block.Parameters.Add(new Parameter("levels", "-6 dB", 0));
        float[] a = Samples();
        IReadOnlyList<RenderOutput> outputs = await RunAsync("send", block,
            new Dictionary<string, byte[]> { ["in1"] = FloatTake.Encode(a, null, Rate), ["in2"] = FloatTake.Encode(a, null, Rate) }, FloatMode.All);
        float[] through = FloatTake.Decode(outputs.Single(o => o.Role == "through").Data).Left;
        Assert.Equal(a[3] + a[3], through[3]);
        // "-6 dB" sets the first input; the second keeps its default -12 dB: 1.9 x (0.501 + 0.251), above full scale and not clipped
        Assert.InRange(FloatTake.Decode(outputs.Single(o => o.Role == "send").Data).Left[3], 1.42f, 1.44f);
    }

    [Fact]
    public async Task Splitter_gives_the_float_channels_and_silence_is_a_float_take()
    {
        float[] l = Samples(), r = [.. l.Select(v => -v)];
        IReadOnlyList<RenderOutput> outputs = await RunAsync("splitter", new BlockNode { Type = "splitter", Name = "p" },
            new Dictionary<string, byte[]> { ["in"] = FloatTake.Encode(l, r, Rate) }, FloatMode.All);
        Assert.Equal(l, FloatTake.Decode(outputs.Single(o => o.Role == "left").Data).Left);
        Assert.Equal(r, FloatTake.Decode(outputs.Single(o => o.Role == "right").Data).Left);
        IReadOnlyList<RenderOutput> silent = await RunAsync("silence", new BlockNode { Type = "silence", Name = "q" }, [], FloatMode.All);
        Assert.True(FloatTake.Is(silent.Single().Data));
    }

    [Fact]
    public async Task Shift_moves_float_samples_without_rounding()
    {
        BlockNode block = new() { Type = "shift", Name = "m" };
        block.Parameters.Add(new Parameter("seconds", "0.0125", 0));   // 100 frames
        float[] l = Samples();
        byte[] four = (await RunAsync("shift", block, new Dictionary<string, byte[]> { ["in"] = FloatTake.Encode(l, l, Rate) }, FloatMode.All)).Single(o => o.Role == "out").Data;
        float[] moved = FloatTake.Decode(four).Left;
        Assert.Equal(l[3], moved[103]);
        Assert.Equal(l[10], moved[110]);
    }
}

/// <summary>Real float in the integer-gain effects (plan/float-ample4, real float section).</summary>
public sealed class FloatDuckTests
{
    private const int Rate = 8000, Frames = 800;

    private static async Task<byte[]> RenderAsync(FloatMode mode, byte[] input)
    {
        BlockNode block = new() { Type = "duck", Name = "d" };
        RenderRequest request = new(block, EngineRig.Spec.Templates["duck"], Rate, Frames, 1, 1, new HashSet<int> { 1 }, new Dictionary<string, byte[]> { ["in"] = input }, 0, Path.GetTempPath())
        {
            AmpleVersion = mode == FloatMode.All ? 4 : 3,
            FloatTakes = mode != FloatMode.None,
            FloatAll = mode == FloatMode.All,
        };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == "duck").RenderAsync(request, CancellationToken.None);
        return outputs.First(o => o.Role == "audio" || o.Role == "out").Data;
    }

    [Fact]
    public async Task A_quiet_float_signal_keeps_its_detail_and_a_peak_above_full_scale_is_never_clipped()
    {
        float[] x = [.. Enumerable.Range(0, Frames).Select(i => i == 5 ? 1.7f : 3e-6f * ((i % 7) + 1))];
        byte[] four = await RenderAsync(FloatMode.All, FloatTake.Encode(x, null, Rate));
        Assert.True(FloatTake.Is(four));
        float[] y = FloatTake.Decode(four).Left;
        Assert.Contains(y, v => v != 0f && Math.Abs(v) < 1e-4f);   // below one 16-bit step and not zero
        Assert.All(y, v => Assert.True(Math.Abs(v) <= 1.7f));
    }

    [Fact]
    public async Task In_a_16_bit_song_the_block_gives_a_16_bit_take()
    {
        byte[] sixteen = Wav.Encode([.. Enumerable.Range(0, Frames).Select(i => (short)(i % 100))], Rate);
        Assert.False(FloatTake.Is(await RenderAsync(FloatMode.None, sixteen)));
    }
}

/// <summary>Real float in pan, rewind, normalize, tape and deesser (plan/float-ample4, batch 1): a quiet signal and a +12 dB peak survive, a 16-bit song is unchanged.</summary>
public sealed class FloatBatchOneTests
{
    private const int Rate = 8000, Frames = 800;

    private static float[] Quiet() => [.. Enumerable.Range(0, Frames).Select(i => i == 5 ? 4.0f : (float)(3e-6 * Math.Sin(i * 0.37) + 1e-7))];

    private static async Task<byte[]> RenderAsync(string type, FloatMode mode, byte[] input, params (string Name, string Value)[] parameters)
    {
        BlockNode block = new() { Type = type, Name = "b" };
        foreach ((string name, string value) in parameters) block.Parameters.Add(new Parameter(name, value, 0));
        RenderRequest request = new(block, EngineRig.Spec.Templates[type], Rate, Frames, 1, 1, new HashSet<int> { 1 }, new Dictionary<string, byte[]> { ["in"] = input }, 0, Path.GetTempPath())
        {
            AmpleVersion = mode == FloatMode.All ? 4 : 3,
            FloatTakes = mode != FloatMode.None,
            FloatAll = mode == FloatMode.All,
        };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == type).RenderAsync(request, CancellationToken.None);
        return outputs.First(o => o.Role is "out" or "audio").Data;
    }

    [Fact]
    public async Task Pan_in_the_centre_keeps_a_quiet_signal_and_a_peak_of_12_dB_exactly()
    {
        float[] x = Quiet();
        byte[] four = await RenderAsync("pan", FloatMode.All, FloatTake.Encode(x, x, Rate), ("pan", "0"));
        Assert.True(FloatTake.Is(four));
        Assert.Equal(x, FloatTake.Decode(four).Left);
        Assert.Equal(x, FloatTake.Decode(four).Right);
    }

    [Fact]
    public async Task Rewind_without_events_gives_the_input_back_unrounded()
    {
        float[] x = Quiet();
        byte[] four = await RenderAsync("rewind", FloatMode.All, FloatTake.Encode(x, null, Rate));
        Assert.True(FloatTake.Is(four));
        Assert.Equal(x, FloatTake.Decode(four).Left);
    }

    [Fact]
    public async Task Normalize_brings_a_quiet_signal_to_the_peak_target_without_steps()
    {
        float[] x = [.. Quiet().Select(v => v == 4.0f ? 2e-3f : v)];   // a peak of -54 dBFS: 53 dB up, under max_gain 60
        byte[] four = await RenderAsync("normalize", FloatMode.All, FloatTake.Encode(x, null, Rate), ("mode", "peak"), ("peak", "-1"), ("max_gain", "60"));
        Assert.True(FloatTake.Is(four));
        float peak = FloatTake.Decode(four).Left.Max(Math.Abs);
        Assert.InRange(peak, 0.88f, 0.90f);
    }

    [Fact]
    public async Task Tape_writes_samples_that_are_not_16_bit_steps()
    {
        float[] x = Quiet();
        byte[] four = await RenderAsync("tape", FloatMode.All, FloatTake.Encode(x, x, Rate));
        Assert.True(FloatTake.Is(four));
        Assert.Contains(FloatTake.Decode(four).Left, v => v != 0f && Math.Abs(v * 32768f - MathF.Round(v * 32768f)) > 1e-3f);
    }

    [Fact]
    public async Task Deesser_below_its_threshold_passes_a_quiet_signal_within_a_float_step()
    {
        float[] x = [.. Quiet().Select(v => v == 4.0f ? 1e-6f : v)];
        byte[] four = await RenderAsync("deesser", FloatMode.All, FloatTake.Encode(x, null, Rate));
        Assert.True(FloatTake.Is(four));
        float[] y = FloatTake.Decode(four).Left;
        for (int i = 0; i < x.Length; i++) Assert.True(Math.Abs(y[i] - x[i]) <= 1e-9f + (Math.Abs(x[i]) * 1e-5f));
    }

    [Theory]
    [InlineData("pan")]
    [InlineData("rewind")]
    [InlineData("normalize")]
    [InlineData("tape")]
    [InlineData("deesser")]
    public async Task In_a_16_bit_song_the_block_gives_a_16_bit_take(string type)
    {
        byte[] sixteen = Wav.Encode([.. Enumerable.Range(0, Frames).Select(i => (short)((i % 100) * 20))], Rate);
        Assert.False(FloatTake.Is(await RenderAsync(type, FloatMode.None, sixteen)));
    }
}

/// <summary>Real float in the 1.x gate and limiter (plan/float-ample4, batch 2).</summary>
public sealed class FloatBatchTwoTests
{
    private const int Rate = 8000, Frames = 800;

    private static async Task<byte[]> RenderAsync(string type, FloatMode mode, byte[] input)
    {
        BlockNode block = new() { Type = type, Name = "b" };
        RenderRequest request = new(block, EngineRig.Spec.Templates[type], Rate, Frames, 1, 1, new HashSet<int> { 1 }, new Dictionary<string, byte[]> { ["in"] = input }, 0, Path.GetTempPath())
        {
            AmpleVersion = mode == FloatMode.All ? 4 : 3,
            FloatTakes = mode != FloatMode.None,
            FloatAll = mode == FloatMode.All,
        };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == type).RenderAsync(request, CancellationToken.None);
        return outputs.First(o => o.Role is "out" or "audio").Data;
    }

    [Fact]
    public async Task Limiter_holds_a_peak_of_12_dB_to_its_ceiling_and_leaves_the_quiet_part_alone()
    {
        float[] x = [.. Enumerable.Range(0, Frames).Select(i => i == 700 ? 4.0f : 3e-6f)];
        byte[] four = await RenderAsync("limiter", FloatMode.All, FloatTake.Encode(x, null, Rate));
        Assert.True(FloatTake.Is(four));
        float[] y = FloatTake.Decode(four).Left;
        Assert.True(y.Max(Math.Abs) <= 0.9f);
        Assert.Equal(3e-6f, y[10]);   // far before the look-ahead window: the gain is exactly 1
    }

    [Fact]
    public async Task Gate_lets_a_loud_signal_through_at_full_level_even_above_full_scale()
    {
        float[] x = [.. Enumerable.Repeat(4.0f, Frames)];
        byte[] four = await RenderAsync("gate", FloatMode.All, FloatTake.Encode(x, null, Rate));
        Assert.True(FloatTake.Is(four));
        Assert.InRange(FloatTake.Decode(four).Left[Frames - 1], 3.99f, 4.0f);
    }

    [Theory]
    [InlineData("limiter")]
    [InlineData("gate")]
    public async Task In_a_16_bit_song_the_block_gives_a_16_bit_take(string type)
    {
        byte[] sixteen = Wav.Encode([.. Enumerable.Range(0, Frames).Select(i => (short)((i % 100) * 20))], Rate);
        Assert.False(FloatTake.Is(await RenderAsync(type, FloatMode.None, sixteen)));
    }
}

/// <summary>Real float in the 1.x compressor (plan/float-ample4, batch 2).</summary>
public sealed class FloatCompressorTests
{
    private const int Rate = 8000, Frames = 800;

    private static async Task<byte[]> RenderAsync(FloatMode mode, byte[] input)
    {
        BlockNode block = new() { Type = "compressor", Name = "c" };
        RenderRequest request = new(block, EngineRig.Spec.Templates["compressor"], Rate, Frames, 1, 1, new HashSet<int> { 1 }, new Dictionary<string, byte[]> { ["in"] = input }, 0, Path.GetTempPath())
        {
            AmpleVersion = mode == FloatMode.All ? 4 : 3,
            FloatTakes = mode != FloatMode.None,
            FloatAll = mode == FloatMode.All,
        };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == "compressor").RenderAsync(request, CancellationToken.None);
        return outputs.First(o => o.Role is "out" or "audio").Data;
    }

    [Fact]
    public async Task A_quiet_signal_below_the_threshold_comes_back_unchanged_and_unrounded()
    {
        float[] x = [.. Enumerable.Range(0, Frames).Select(i => (float)(3e-6 * Math.Sin(i * 0.37) + 1e-7))];
        byte[] four = await RenderAsync(FloatMode.All, FloatTake.Encode(x, null, Rate));
        Assert.True(FloatTake.Is(four));
        float[] y = FloatTake.Decode(four).Left;
        for (int i = 0; i < x.Length; i++) Assert.True(Math.Abs(y[i] - x[i]) <= Math.Abs(x[i]) * 1e-5f + 1e-12f);
    }

    [Fact]
    public async Task A_loud_signal_above_full_scale_is_reduced_and_not_clipped()
    {
        float[] x = [.. Enumerable.Repeat(4.0f, Frames)];
        byte[] four = await RenderAsync(FloatMode.All, FloatTake.Encode(x, null, Rate));
        float last = FloatTake.Decode(four).Left[Frames - 1];
        Assert.InRange(last, 0.5f, 3.9f);
    }

    [Fact]
    public async Task In_a_16_bit_song_the_block_gives_a_16_bit_take()
    {
        byte[] sixteen = Wav.Encode([.. Enumerable.Range(0, Frames).Select(i => (short)((i % 100) * 20))], Rate);
        Assert.False(FloatTake.Is(await RenderAsync(FloatMode.None, sixteen)));
    }
}

/// <summary>Real float in the 1.x eq (plan/float-ample4, batch 2).</summary>
public sealed class FloatEqTests
{
    private const int Rate = 8000, Frames = 800;

    private static async Task<byte[]> RenderAsync(FloatMode mode, byte[] input)
    {
        BlockNode block = new() { Type = "eq", Name = "e" };
        RenderRequest request = new(block, EngineRig.Spec.Templates["eq"], Rate, Frames, 1, 1, new HashSet<int> { 1 }, new Dictionary<string, byte[]> { ["in"] = input }, 0, Path.GetTempPath())
        {
            AmpleVersion = mode == FloatMode.All ? 4 : 3,
            FloatTakes = mode != FloatMode.None,
            FloatAll = mode == FloatMode.All,
        };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == "eq").RenderAsync(request, CancellationToken.None);
        return outputs.First(o => o.Role is "out" or "audio").Data;
    }

    [Fact]
    public async Task A_flat_eq_returns_a_quiet_signal_and_a_peak_of_12_dB_within_a_float_step()
    {
        float[] x = [.. Enumerable.Range(0, Frames).Select(i => i == 5 ? 4.0f : (float)(3e-6 * Math.Sin(i * 0.37)))];
        byte[] four = await RenderAsync(FloatMode.All, FloatTake.Encode(x, null, Rate));
        Assert.True(FloatTake.Is(four));
        float[] y = FloatTake.Decode(four).Left;
        for (int i = 0; i < x.Length; i++) Assert.True(Math.Abs(y[i] - x[i]) <= (Math.Abs(x[i]) * 1e-5f) + 1e-12f);
    }

    [Fact]
    public async Task In_a_16_bit_song_the_block_gives_a_16_bit_take()
    {
        byte[] sixteen = Wav.Encode([.. Enumerable.Range(0, Frames).Select(i => (short)((i % 100) * 20))], Rate);
        Assert.False(FloatTake.Is(await RenderAsync(FloatMode.None, sixteen)));
    }
}

/// <summary>Real float in the filter 2.0 (model clean, plan/float-ample4, batch 3).</summary>
public sealed class FloatFilterCleanModelTests
{
    private const int Rate = 8000, Frames = 800;

    private static async Task<byte[]> RenderAsync(FloatMode mode, byte[] input)
    {
        BlockNode block = new() { Type = "filter", Name = "f" };
        block.Parameters.Add(new Parameter("model", "clean", 0));
        RenderRequest request = new(block, EngineRig.Spec.Templates["filter"], Rate, Frames, 1, 1, new HashSet<int> { 1 }, new Dictionary<string, byte[]> { ["in"] = input }, 0, Path.GetTempPath())
        {
            AmpleVersion = mode == FloatMode.All ? 4 : 3,
            FloatTakes = mode != FloatMode.None,
            FloatAll = mode == FloatMode.All,
        };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == "filter").RenderAsync(request, CancellationToken.None);
        return outputs.First(o => o.Role is "out" or "audio").Data;
    }

    [Fact]
    public async Task A_lowpass_passes_a_constant_above_full_scale_and_a_quiet_one_without_steps()
    {
        byte[] loud = await RenderAsync(FloatMode.All, FloatTake.Encode([.. Enumerable.Repeat(4.0f, Frames)], null, Rate));
        Assert.True(FloatTake.Is(loud));
        Assert.InRange(FloatTake.Decode(loud).Left[Frames - 1], 3.5f, 4.5f);
        byte[] quiet = await RenderAsync(FloatMode.All, FloatTake.Encode([.. Enumerable.Repeat(3e-6f, Frames)], null, Rate));
        float last = FloatTake.Decode(quiet).Left[Frames - 1];
        Assert.InRange(last, 2e-6f, 4e-6f);
    }

    [Fact]
    public async Task In_a_16_bit_song_the_block_gives_a_16_bit_take()
    {
        byte[] sixteen = Wav.Encode([.. Enumerable.Range(0, Frames).Select(i => (short)((i % 100) * 20))], Rate);
        Assert.False(FloatTake.Is(await RenderAsync(FloatMode.None, sixteen)));
    }
}

/// <summary>Real float in the bitcrusher (plan/float-ample4, batch 3): its own grid is the only step.</summary>
public sealed class FloatBitcrusherTests
{
    private const int Rate = 8000, Frames = 800;

    private static async Task<byte[]> RenderAsync(FloatMode mode, byte[] input)
    {
        BlockNode block = new() { Type = "bitcrusher", Name = "b" };
        block.Parameters.Add(new Parameter("bits", "8", 0));
        RenderRequest request = new(block, EngineRig.Spec.Templates["bitcrusher"], Rate, Frames, 1, 1, new HashSet<int> { 1 }, new Dictionary<string, byte[]> { ["in"] = input }, 0, Path.GetTempPath())
        {
            AmpleVersion = mode == FloatMode.All ? 4 : 3,
            FloatTakes = mode != FloatMode.None,
            FloatAll = mode == FloatMode.All,
        };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == "bitcrusher").RenderAsync(request, CancellationToken.None);
        return outputs.First(o => o.Role is "out" or "audio").Data;
    }

    [Fact]
    public async Task The_output_sits_on_the_grid_of_8_bits_and_a_peak_above_full_scale_stays()
    {
        float[] x = [.. Enumerable.Range(0, Frames).Select(i => i == 5 ? 1.5f : 3e-6f)];
        byte[] four = await RenderAsync(FloatMode.All, FloatTake.Encode(x, null, Rate));
        Assert.True(FloatTake.Is(four));
        float[] y = FloatTake.Decode(four).Left;
        Assert.Equal(MathF.Floor(1.5f * 32768f / 256f) * 256f / 32768f, y[5]);
        Assert.Equal(0f, y[10]);
    }

    [Fact]
    public async Task In_a_16_bit_song_the_block_gives_a_16_bit_take()
    {
        byte[] sixteen = Wav.Encode([.. Enumerable.Range(0, Frames).Select(i => (short)((i % 100) * 20))], Rate);
        Assert.False(FloatTake.Is(await RenderAsync(FloatMode.None, sixteen)));
    }
}

/// <summary>import-amplet in ample 3 (plan/float-ample4): a float inner take stays float, an older inner take keeps its samples, a 16-bit song is as before.</summary>
public sealed class FloatImportAmpletTests
{
    private const int Rate = 8000, Frames = 800;

    private static async Task<byte[]> RenderAsync(FloatMode mode, byte[] song)
    {
        BlockNode block = new() { Type = "import-amplet", Name = "i" };
        RenderRequest request = new(block, EngineRig.Spec.Templates["import-amplet"], Rate, Frames, 1, 1,
            new HashSet<int> { 1 }, new Dictionary<string, byte[]> { ["song"] = song }, 0, Path.GetTempPath())
        {
            AmpleVersion = mode == FloatMode.All ? 4 : 3,
            FloatTakes = mode != FloatMode.None,
            FloatAll = mode == FloatMode.All,
        };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == "import-amplet").RenderAsync(request, CancellationToken.None);
        return outputs.First(o => o.Role is "audio" or "out").Data;
    }

    [Fact]
    public async Task A_float_inner_take_keeps_a_signal_at_minus_90_dBFS_and_a_peak_above_full_scale()
    {
        float[] x = [.. Enumerable.Range(0, Frames).Select(i => i == 5 ? 4.0f : (float)(3e-6 * Math.Sin(i * 0.37)))];
        byte[] four = await RenderAsync(FloatMode.All, FloatTake.Encode(x, x, Rate));
        Assert.True(FloatTake.Is(four));
        Assert.Equal(x, FloatTake.Decode(four).Left);
        Assert.Equal(x, FloatTake.Decode(four).Right);
    }

    [Fact]
    public async Task A_16_bit_inner_take_gives_the_same_samples_as_the_inner_song_alone()
    {
        short[] samples = [.. Enumerable.Range(0, Frames).Select(i => (short)((i * 37 % 2000) - 1000))];
        byte[] four = await RenderAsync(FloatMode.All, Wav.Encode(samples, Rate));
        Assert.True(FloatTake.Is(four));
        Assert.Equal([.. samples.Select(v => v / 32768f)], FloatTake.Decode(four).Left);
        Assert.False(FloatTake.Decode(four).Stereo);
    }

    [Fact]
    public async Task In_a_16_bit_song_the_take_is_as_before()
    {
        short[] samples = [.. Enumerable.Range(0, Frames).Select(i => (short)((i * 37 % 2000) - 1000))];
        byte[] three = await RenderAsync(FloatMode.None, Wav.Encode(samples, Rate));
        Assert.Equal(Wav.Encode(samples, Rate), three);
    }
    private static async Task<IReadOnlyList<RenderOutput>> RenderPairAsync(FloatMode mode, byte[] left, byte[] right, int bars, string? part = null)
    {
        BlockNode block = new() { Type = "import-amplet", Name = "i" };
        Dictionary<string, byte[]> inputs = new() { ["song"] = left, ["right"] = right };
        if (part is not null) inputs["part"] = System.Text.Encoding.UTF8.GetBytes(part);
        RenderRequest request = new(block, EngineRig.Spec.Templates["import-amplet"], Rate, Frames, 1, bars,
            new HashSet<int> { 1 }, inputs, 0, Path.GetTempPath())
        {
            AmpleVersion = mode == FloatMode.All ? 4 : 3,
            FloatTakes = mode != FloatMode.None,
            FloatAll = mode == FloatMode.All,
        };
        return await BuiltInRenderers.All.Single(r => r.BlockType == "import-amplet").RenderAsync(request, CancellationToken.None);
    }

    [Theory]
    [InlineData(300, 900)]
    [InlineData(900, 300)]
    public async Task A_float_pair_keeps_the_length_of_each_side(int leftFrames, int rightFrames)
    {
        float[] l = [.. Enumerable.Range(0, leftFrames).Select(i => 0.5f + (i * 1e-4f))], r = [.. Enumerable.Range(0, rightFrames).Select(i => -0.25f - (i * 1e-4f))];
        byte[] audio = (await RenderPairAsync(FloatMode.All, FloatTake.Encode(l, null, Rate), FloatTake.Encode(r, null, Rate), 2)).First(o => o.Role == "audio").Data;
        (float[] left, float[] right, _, _) = FloatTake.Decode(audio);
        Assert.Equal(2 * Frames, left.Length);
        Assert.Equal(l, left[..leftFrames]);
        Assert.Equal(r, right[..rightFrames]);
        Assert.All(left[leftFrames..], v => Assert.Equal(0f, v));
        Assert.All(right[rightFrames..], v => Assert.Equal(0f, v));
    }

    [Fact]
    public async Task A_float_pair_part_cuts_each_side_at_its_own_end()
    {
        // the part fields: first bar, end bar (exclusive), tempo times 1000, meter; here bar 2 of a song at 120 bpm in 4/4
        string part = "2 3 120000 4 4";
        long bar = FixedAudio.SamplesPerBar(Rate, 120000, 4, 4);
        float[] longL = [.. Enumerable.Range(0, (int)bar + 700).Select(i => 0.5f + (i * 1e-5f))], longR = [.. Enumerable.Range(0, (int)bar + 900).Select(i => -0.25f - (i * 1e-5f))];
        byte[] audio = (await RenderPairAsync(FloatMode.All, FloatTake.Encode(longL, null, Rate), FloatTake.Encode(longR, null, Rate), 2, part)).First(o => o.Role == "audio").Data;
        (float[] left, float[] right, _, _) = FloatTake.Decode(audio);
        Assert.Equal(longL[(int)bar..], left[..700]);
        Assert.Equal(longR[(int)bar..], right[..900]);
        Assert.All(left[700..], v => Assert.Equal(0f, v));
        Assert.All(right[900..], v => Assert.Equal(0f, v));
    }

    [Theory]
    [InlineData(300, 900)]
    [InlineData(900, 300)]
    public async Task A_16_bit_pair_keeps_the_length_of_each_side(int leftFrames, int rightFrames)
    {
        short[] l = [.. Enumerable.Range(0, leftFrames).Select(i => (short)(1000 + i))], r = [.. Enumerable.Range(0, rightFrames).Select(i => (short)(-2000 - i))];
        byte[] audio = (await RenderPairAsync(FloatMode.None, Wav.Encode(l, Rate), Wav.Encode(r, Rate), 2)).First(o => o.Role == "audio").Data;
        (StereoBuffer both, _) = ChannelAudio.Decode(audio);
        Assert.Equal(l, both.Left[..leftFrames]);
        Assert.Equal(r, both.Right[..rightFrames]);
        Assert.All(both.Left[leftFrames..], v => Assert.Equal(0, v));
        Assert.All(both.Right[rightFrames..], v => Assert.Equal(0, v));
    }
}

/// <summary>Real float in the distortion 1.x (plan/float-ample4): the oversampled shaping in double, nothing rounded or clipped.</summary>
public sealed class FloatDistortionTests
{
    private const int Rate = 8000, Frames = 800;

    private static async Task<byte[]> RenderAsync(FloatMode mode, byte[] input)
    {
        BlockNode block = new() { Type = "distortion", Name = "d" };
        block.Parameters.Add(new Parameter("drive", "0", 0));
        RenderRequest request = new(block, EngineRig.Spec.Templates["distortion"], Rate, Frames, 1, 1, new HashSet<int> { 1 }, new Dictionary<string, byte[]> { ["in"] = input }, 0, Path.GetTempPath())
        {
            AmpleVersion = mode == FloatMode.All ? 4 : 3,
            FloatTakes = mode != FloatMode.None,
            FloatAll = mode == FloatMode.All,
        };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == "distortion").RenderAsync(request, CancellationToken.None);
        return outputs.First(o => o.Role is "out" or "audio").Data;
    }

    [Fact]
    public async Task A_quiet_level_is_kept_and_a_peak_above_full_scale_is_shaped_without_a_clip()
    {
        byte[] quiet = await RenderAsync(FloatMode.All, FloatTake.Encode([.. Enumerable.Range(0, Frames).Select(_ => 1e-5f)], null, Rate));
        Assert.True(FloatTake.Is(quiet));
        float last = FloatTake.Decode(quiet).Left[Frames - 1];
        Assert.InRange(last, 0.90e-5f, 0.96e-5f);   // 0.33 of a 16-bit step would have rounded to 0; drive 0 shapes a little (the 16-bit take turns 1000 into 911)
        byte[] loud = await RenderAsync(FloatMode.All, FloatTake.Encode([.. Enumerable.Range(0, Frames).Select(_ => 1.5f)], null, Rate));
        Assert.InRange(FloatTake.Decode(loud).Left[Frames - 1], 0.55f, 0.65f);
    }

    [Fact]
    public async Task In_a_16_bit_song_the_block_gives_a_16_bit_take()
    {
        byte[] sixteen = Wav.Encode([.. Enumerable.Range(0, Frames).Select(i => (short)((i % 100) * 20))], Rate);
        Assert.False(FloatTake.Is(await RenderAsync(FloatMode.None, sixteen)));
    }
}
