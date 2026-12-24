using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The level and the pan of one input of a mixer or bus as a curve (gain2, pan2; plan/nectar/handover/channel-curves.md). The numbers per sample are in spec-tests/nectar/channel-curves.json; the JS
/// twin (web/lib/test/mix-channels.test.mjs) has the same file.
/// </summary>
public sealed class ChannelCurveTests
{
    private const int Rate = 16000;   // one bar is one second

    private static readonly JsonElement Shared = JsonDocument.Parse(File.ReadAllText(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "spec-tests", "nectar", "channel-curves.json"))).RootElement;

    private static Func<string, string?> Values(JsonElement parameters) => name => parameters.TryGetProperty(name, out JsonElement value) ? value.GetString() : null;

    private static async Task<byte[]> MixAsync(string type, Dictionary<string, string> parameters, int version = 1, int firstBar = 1, int bars = 2)
    {
        BlockNode block = new() { Type = type, Name = "scene" };
        foreach ((string name, string value) in parameters) block.Parameters.Add(new Parameter(name, value, 0));
        byte[] constant = Wav.Encode([.. Enumerable.Repeat((short)8000, bars * Rate)], Rate);
        Dictionary<string, byte[]> inputs = new() { ["in1"] = constant, ["in2"] = constant };
        RenderRequest request = new(block, EngineRig.Spec.Templates[type], Rate, Rate, firstBar, bars, new HashSet<int>(Enumerable.Range(firstBar, bars)), inputs, 1, Path.GetTempPath())
        {
            AmpleVersion = version,
            FloatTakes = version >= 2,
        };
        return (await BuiltInRenderers.All.Single(r => r.BlockType == type).RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "mix").Data;
    }

    [Fact]
    public void The_numbers_per_sample_are_those_of_the_shared_file()
    {
        int bar = Shared.GetProperty("samplesPerBar").GetInt32(), rate = Shared.GetProperty("rate").GetInt32();
        foreach (JsonElement c in Shared.GetProperty("cases").EnumerateArray())
        {
            string name = c.GetProperty("name").GetString()!;
            int input = c.GetProperty("input").GetInt32();
            long origin = (long)(c.GetProperty("firstBar").GetInt32() - 1) * bar;
            ChannelCurves curves = ChannelCurves.Of(Values(c.GetProperty("params")), bar, rate)!;
            long[] at = [.. c.GetProperty("at").EnumerateArray().Select(e => e.GetInt64())];
            void Check(string side, Func<long, int> value)
            {
                if (c.TryGetProperty(side, out JsonElement want)) Assert.True(want.EnumerateArray().Select(e => e.GetInt32()).SequenceEqual(at.Select(i => value(origin + i))), $"{name}: {side}");
            }

            Check("gain", i => curves.Gain(input, i, -1));
            Check("left", i => curves.Left(input, i, -1));
            Check("right", i => curves.Right(input, i, -1));
            if (c.TryGetProperty("gain", out JsonElement first)) Assert.Equal(first[0].GetInt32(), curves.Gain(input, origin + at[0], -1));   // a jump back reads the place it lands on
        }
    }

    [Fact]
    public void The_levels_of_a_send_and_the_gain_of_a_whole_mix_are_those_of_the_shared_file()
    {
        int bar = Shared.GetProperty("samplesPerBar").GetInt32(), rate = Shared.GetProperty("rate").GetInt32();
        Ample.Audio.Streaming.StreamTiming timing = new(1, bar, rate, rate, 4, 2, true, false);
        static int[] Numbers(JsonElement list) => [.. list.EnumerateArray().Select(e => e.GetInt32())];
        foreach (JsonElement c in Shared.GetProperty("sends").EnumerateArray())
        {
            Func<string, string?> values = Values(c.GetProperty("params"));
            int input = c.GetProperty("input").GetInt32();
            long origin = (long)(c.GetProperty("firstBar").GetInt32() - 1) * bar;
            ChannelCurves? moving = ChannelCurves.OfSend(values, bar, rate);
            int still = ChannelCurves.StillSend(values, MixChannels.Items(values("levels")), input);
            Assert.Equal(Numbers(c.GetProperty("level")), Numbers(c.GetProperty("at")).Select(i => moving?.Gain(input, origin + i, still) ?? still));
        }

        foreach (JsonElement c in Shared.GetProperty("wholes").EnumerateArray())
        {
            string type = c.GetProperty("type").GetString()!;
            Func<string, string?> values = Values(c.GetProperty("params"));
            long origin = (long)(c.GetProperty("firstBar").GetInt32() - 1) * bar;
            Ample.Audio.Streaming.MixMotion motion = Ample.Audio.Streaming.MixMotion.Of(type, values, timing, out string? why)!;
            Assert.Null(why);
            int? gain = motion.GainMoves ? null : type == "bus" ? FixedAudio.GainFromCentiDb(Decibels.Hundredths(values("gain"), 0)) : 32768;
            int? fader = motion.FaderMoves ? null : MixFader.Fixed(values("fader"), values("fader-curve"));
            Assert.Equal(Numbers(c.GetProperty("whole")), Numbers(c.GetProperty("at")).Select(i => motion.Whole(origin + i, gain, fader)));
        }
    }

    [Fact]
    public void What_counts_for_an_input_and_the_names_are_those_of_the_shared_file()
    {
        foreach (JsonElement c in Shared.GetProperty("texts").EnumerateArray())
        {
            foreach (string kind in new[] { "gain", "pan", "level" })
            {
                if (!c.TryGetProperty(kind, out JsonElement want)) continue;
                Assert.Equal(want.EnumerateArray().Select(e => e.GetString()), Enumerable.Range(1, want.GetArrayLength()).Select(k => MixChannels.Text(Values(c.GetProperty("params")), kind, k)));
            }
        }

        foreach (JsonElement c in Shared.GetProperty("names").EnumerateArray())
        {
            (string Kind, int Input)? want = c[1].ValueKind == JsonValueKind.Null ? null : (c[1].GetString()!, c[2].GetInt32());
            Assert.Equal(want, MixChannels.Of(c[0].GetString()));
        }

        foreach (JsonElement text in Shared.GetProperty("refused").EnumerateArray())
        {
            Assert.Throws<AmpleException>(() => ChannelCurves.Of(name => name == "gain2" ? text.GetString() : null, 1000, 1000));
        }
    }

    [Theory]
    [InlineData("mixer", 1)]
    [InlineData("mixer", 2)]
    [InlineData("bus", 1)]
    [InlineData("bus", 2)]
    public async Task A_plain_own_value_is_the_same_as_that_item_of_the_list(string type, int version)
    {
        Assert.Equal(await MixAsync(type, new() { ["gains"] = "0 -6", ["pan"] = "l c" }, version), await MixAsync(type, new() { ["gain2"] = "-6 dB", ["pan1"] = "-32" }, version));
        // the own value goes before the item
        Assert.Equal(await MixAsync(type, new() { ["gains"] = "0 -6" }, version), await MixAsync(type, new() { ["gains"] = "0 -20", ["gain2"] = "-6 dB" }, version));
    }

    [Theory]
    [InlineData("mixer", 1)]
    [InlineData("mixer", 2)]
    [InlineData("bus", 1)]
    [InlineData("bus", 2)]
    public async Task A_flat_curve_is_the_same_as_the_value_and_a_mute_goes_before_it(string type, int version)
    {
        Assert.Equal(await MixAsync(type, new() { ["gains"] = "0 -6" }, version), await MixAsync(type, new() { ["gain2"] = "auto(1:-6, 3:-6)" }, version));
        Assert.Equal(await MixAsync(type, new() { ["pan"] = "c -12" }, version), await MixAsync(type, new() { ["pan2"] = "auto(1:-12, 3:-12)" }, version));
        Assert.Equal(await MixAsync(type, new() { ["mutes"] = "off on" }, version), await MixAsync(type, new() { ["mutes"] = "off on", ["gain2"] = "auto(1:0, 3:-6)" }, version));
        Assert.Equal(await MixAsync(type, new() { ["solos"] = "on off" }, version), await MixAsync(type, new() { ["solos"] = "on off", ["gain2"] = "auto(1:0, 3:-6)" }, version));
    }

    [Theory]
    [InlineData("mixer", 1)]
    [InlineData("bus", 2)]
    public async Task A_control_moves_the_level_and_the_pan_of_one_input(string type, int version)
    {
        // Build works a control out before the block renders: the parameter is then ctl:gain2 and its points are whole decibels
        using IDisposable scope = ControlBinding.Use(new Dictionary<string, IReadOnlyList<(long Sample, int Value)>>
        {
            ["ctl:gain2"] = [(0, -6), (2 * Rate, -6)],
            ["ctl:pan2"] = [(0, -12), (2 * Rate, -12)]
        });
        Assert.Equal(await MixAsync(type, new() { ["gains"] = "0 -6", ["pan"] = "c -12" }, version), await MixAsync(type, new() { ["gain2"] = "ctl:gain2", ["pan2"] = "ctl:pan2" }, version));
    }

    [Fact]
    public void A_live_sum_leaves_a_control_to_the_take()
    {
        Ample.Audio.Streaming.StreamTiming timing = new(1, Rate, Rate, Rate, 4, 2, true, false);
        Assert.Null(Ample.Audio.Streaming.MixMotion.Of("mixer", name => name == "gain2" ? "-6 + 12 * sweep.level" : null, timing, out string? why));
        Assert.Equal("a control moves its gain2", why);
        Assert.Null(Ample.Audio.Streaming.SendMotion.Of(name => name == "level1" ? "-30 * sweep.level" : null, timing, out why));
        Assert.Equal("a control moves its level1", why);
    }

    [Fact]
    public async Task A_level_that_moves_gives_the_samples_worked_out_by_hand()
    {
        // input 1 at 0 dB gives 8000. Input 2 goes from 0 dB (32768) to -6 dB (16423) over bar 1: a quarter in it is 28682, and 8000 * 28682 / 32768 = 7002.4
        short[] mix = Wav.Decode(await MixAsync("mixer", new() { ["gain2"] = "auto(1:0, 2:-6)" })).Samples;
        Assert.Equal(16000, mix[0]);
        Assert.Equal(8000 + 7002, mix[4000]);
        Assert.Equal(8000 + 4009, mix[Rate]);   // 8000 * 16423 / 32768 = 4009.5
        // the take of bar 2 alone reads the curve from bar 2 of the song
        Assert.Equal(8000 + 4009, Wav.Decode(await MixAsync("mixer", new() { ["gain2"] = "auto(1:0, 2:-6)" }, firstBar: 2, bars: 1)).Samples[0]);
    }
}
