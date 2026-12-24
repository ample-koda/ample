using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The tape block (Airwindows ToTape9 and TapeDust). The hashes come from ToTape9 compiled from its own sources with g++ (the double path
/// processDoubleReplacing, its generators started at <see cref="ToTape9Core.SeedLeft"/> and <see cref="ToTape9Core.SeedRight"/>): FNV-1a 64 over
/// the output rounded to 16 bits, left then right, low byte first. The browser twin checks the same hashes (web/lib/test/tape-core.test.mjs).
/// </summary>
[Trait("Category", "Effects")]
public sealed class TapeTests
{
    private const int Rate = 44100;

    // the driver's signal: a rising sweep on the left, 97 Hz on the right, 16-bit, plus half a step so it is never 0
    private static (double Left, double Right) Input(int rate, int i)
    {
        double t = (double)i / rate;
        return ((Math.Truncate(0.6 * 32767 * Math.Sin(2 * Math.PI * 220 * t * (1 + t))) / 32768) + (1.0 / 65536),
            (Math.Truncate(0.9 * 32767 * Math.Sin(2 * Math.PI * 97 * t)) / 32768) + (1.0 / 65536));
    }

    private static string Hash(ToTape9Core tape, TapeDustCore? dust, int rate, int frames)
    {
        ulong h = 0xcbf29ce484222325;
        void Add(double v)
        {
            ushort u = unchecked((ushort)FixedAudio.Clip((long)Math.Round(v * 32768)));
            h = (h ^ (byte)u) * 0x100000001b3;
            h = (h ^ (byte)(u >> 8)) * 0x100000001b3;
        }

        for (int i = 0; i < frames; i++)
        {
            (double l, double r) = Input(rate, i);
            if (dust is not null) (l, r) = dust.Next(l, r);
            (double a, double b) = tape.Next(l, r);
            Add(a);
            Add(b);
        }

        return h.ToString("x16", System.Globalization.CultureInfo.InvariantCulture);
    }

    [Theory]
    [InlineData(44100, new[] { 0.5, 0.5, 0.5, 0.5, 0.5, 0.5, 0.5, 0.5, 0.5 }, "2198837b64b2de44")]
    [InlineData(44100, new[] { 0.8, 0.3, 0.7, 0.9, 0.8, 0.2, 0.9, 0.3, 0.6 }, "f22f87efeb7a3cdf")]   // under-bias, deep flutter, strong head bump
    [InlineData(48000, new[] { 0.7, 0.6, 0.3, 0.8, 0.9, 0.35, 0.7, 0.9, 0.55 }, "62bf060d3493f7a4")]
    [InlineData(44100, new[] { 1.0, 1, 1, 1, 1, 0, 1, 1, 1 }, "922fd14ad47e283a")]   // every knob at an end: the clipper works hard
    public void The_core_gives_the_16_bit_samples_of_the_compiled_plugin(int rate, double[] knobs, string expected) =>
        Assert.Equal(expected, Hash(new ToTape9Core(rate, knobs), null, rate, rate));

    [Fact]
    public void Dust_in_front_matches_the_browser_twin()
    {
        // printed from web/lib/tape-core.mjs (TapeDustCore 0.6 in front of the default tape)
        Assert.Equal("c569b302630aac64", Hash(new ToTape9Core(Rate, [.. Enumerable.Repeat(0.5, 9)]), new TapeDustCore(0.6), Rate, Rate));
    }

    [Fact]
    public void Dust_0_hands_the_sound_on_unchanged()
    {
        TapeDustCore dust = new(0);
        for (int i = 0; i < 2000; i++)
        {
            (double l, double r) = Input(Rate, i);
            Assert.Equal((l, r), dust.Next(l, r));
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Reset_starts_the_tape_as_a_new_one_and_retune_keeps_the_state()
    {
        double[] knobs = [0.8, 0.3, 0.7, 0.9, 0.8, 0.2, 0.9, 0.3, 0.6];
        ToTape9Core used = new(Rate, knobs);
        _ = Hash(used, null, Rate, 5000);
        used.Reset();
        Assert.Equal(Hash(new ToTape9Core(Rate, knobs), null, Rate, Rate), Hash(used, null, Rate, Rate));

        // a retune to the same knobs changes nothing; to other knobs it changes the sound but not the place of the flutter
        ToTape9Core a = new(Rate, knobs), b = new(Rate, knobs);
        Assert.True(b.Retune(new ToTape9Core(Rate, knobs)));
        Assert.Equal(Hash(a, null, Rate, 3000), Hash(b, null, Rate, 3000));
        Assert.True(b.Retune(new ToTape9Core(Rate, [.. Enumerable.Repeat(0.5, 9)])));
        Assert.NotEqual(Hash(a, null, Rate, 3000), Hash(b, null, Rate, 3000));
        Assert.False(b.Retune(new ToTape9Core(48000, knobs)));
    }

    // the renderer, with parameters written as in a song
    private static async Task<(short[] Left, short[] Right)> RenderAsync(Dictionary<string, string> parameters, short[] input)
    {
        BlockNode block = new() { Type = "tape", Name = "t" };
        foreach ((string name, string value) in parameters) block.Parameters.Add(new Parameter(name, value, 0));
        Dictionary<string, byte[]> inputs = new() { ["in"] = Wav.Encode(input, Rate) };
        RenderRequest request = new(block, EngineRig.Spec.Templates["tape"], Rate, Rate, 1, 1, new HashSet<int> { 1 }, inputs, 1, Path.GetTempPath());
        IReadOnlyList<RenderOutput> outputs = await ExtraEffects.All.Single(r => r.BlockType == "tape").RenderAsync(request, CancellationToken.None);
        (StereoBuffer channels, _) = ChannelAudio.Decode(outputs.Single(o => o.Role == "out").Data);
        return (channels.Left, channels.Right);
    }

    private static short[] Tone()
    {
        short[] x = new short[Rate];
        for (int i = 0; i < x.Length; i++) x[i] = (short)Math.Round(12000 * Math.Sin(2 * Math.PI * 110 * i / Rate));
        return x;
    }

    [Fact]
    public async Task Writing_every_default_equals_leaving_the_options_out()
    {
        (short[] l0, short[] r0) = await RenderAsync(new(), Tone());
        Dictionary<string, string> all = new() { ["enabled"] = "on", ["dust"] = "0 %" };
        foreach ((string name, double value) in TapeRenderer.Knobs) all[name] = $"{value} %";
        (short[] l1, short[] r1) = await RenderAsync(all, Tone());
        Assert.Equal(l0, l1);
        Assert.Equal(r0, r1);
        Assert.Contains(l0, v => v != 0);
    }

    [Theory]
    [InlineData("input", "80 %")]
    [InlineData("tilt", "80 %")]
    [InlineData("shape", "20 %")]
    [InlineData("flutter", "90 %")]
    [InlineData("flutter-speed", "90 %")]
    [InlineData("bias", "20 %")]
    [InlineData("head-bump", "90 %")]
    [InlineData("head-frequency", "90 %")]
    [InlineData("output", "40 %")]
    [InlineData("dust", "50 %")]
    public async Task Every_option_changes_the_output(string name, string value)
    {
        (short[] l0, short[] r0) = await RenderAsync(new(), Tone());
        (short[] l1, short[] r1) = await RenderAsync(new() { [name] = value }, Tone());
        Assert.True(!l0.SequenceEqual(l1) || !r0.SequenceEqual(r1), $"{name} {value} left the output as it was");
    }

    [Fact]
    public async Task Off_passes_the_sound_through()
    {
        BlockNode off = new() { Type = "tape", Name = "t" };
        off.Parameters.Add(new Parameter("enabled", "off", 0));
        byte[] input = Wav.Encode(Tone(), Rate);
        RenderRequest request = new(
            off, EngineRig.Spec.Templates["tape"], Rate, Rate, 1, 1, new HashSet<int> { 1 }, new Dictionary<string, byte[]> { ["in"] = input }, 1, Path.GetTempPath());
        IReadOnlyList<RenderOutput> outputs = await ExtraEffects.All.Single(x => x.BlockType == "tape").RenderAsync(request, CancellationToken.None);
        Assert.Equal(input, outputs.Single(o => o.Role == "out").Data);
    }
}
