using System.Buffers.Binary;
using Ample.Audio.Engine;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Takes;

namespace Ample.Core.Tests;

/// <summary>
/// Plan D step 10b: a mixer or a bus is given only the part of an input that sounds, placed at its first frame. The mix must be the same bytes as with
/// the whole input, in float and in 16 bits, mono and stereo, with gains, pans, a bus curve and placements before, inside and after the range.
/// </summary>
public sealed class SoundingSpanTests
{
    private const int Rate = 44100;
    private const int Frames = Rate * 2;

    // silence, then a sound from frame start for length frames (a tail that fades to a tiny value at its end), then silence again
    private static float[] Burst(int total, int start, int length, double hz)
    {
        float[] x = new float[total];
        for (int i = 0; i < length && start + i < total; i++)
        {
            double fade = 1.0 - ((double)i / length);
            x[start + i] = (float)((0.3 * Math.Sin((2 * Math.PI * hz * i / Rate) + 0.5) * fade) + 1e-7); // sample-math-ok: test input
        }

        return x;
    }

    private static short[] Shorts(float[] x) => [.. x.Select(v => (short)Math.Round(v * 32767))];

    private static byte[] Take(bool floats, bool stereo, int total, int start, int length, double hz)
    {
        float[] left = Burst(total, start, length, hz), right = Burst(total, start + 7, length - 7, hz * 1.5);
        if (floats) return FloatTake.Encode(left, stereo ? right : null, Rate);
        return stereo ? StereoWav.Encode(new StereoBuffer(Shorts(left), Shorts(right)), Rate) : Wav.Encode(Shorts(left), Rate);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void The_sounding_part_is_the_frames_from_the_first_to_the_last_sample_that_is_not_zero(bool floats, bool stereo)
    {
        byte[] whole = Take(floats, stereo, Frames, 30000, 9000, 440);
        (byte[] part, long first) = SoundingSpan.Of(whole);
        int frameBytes = (stereo ? 2 : 1) * (floats ? 4 : 2);
        Assert.Equal(30000, first);
        Assert.Equal(whole.AsSpan(0, 40).ToArray()[..4], part[..4]);
        Assert.Equal(part.Length - 44, BinaryPrimitives.ReadInt32LittleEndian(part.AsSpan(40)));
        Assert.Equal(part.Length - 8, BinaryPrimitives.ReadInt32LittleEndian(part.AsSpan(4)));
        Assert.Equal(whole.AsSpan(20, 20).ToArray(), part.AsSpan(20, 20).ToArray());
        Assert.Equal(whole.AsSpan(44 + (30000 * frameBytes), part.Length - 44).ToArray(), part.AsSpan(44).ToArray());
        // the tail is kept to its last sample: the frame after the part is silent in every channel, the last frame of the part is not
        Assert.True(whole.AsSpan(44 + ((30000 * frameBytes) + part.Length - 44), frameBytes).IndexOfAnyExcept((byte)0) < 0);
        Assert.True(part.AsSpan(part.Length - frameBytes).IndexOfAnyExcept((byte)0) >= 0);
        Assert.True(part.AsSpan(44, frameBytes).IndexOfAnyExcept((byte)0) >= 0);
    }

    [Fact]
    public void A_take_with_little_silence_a_silent_take_and_a_negative_zero_are_handled()
    {
        byte[] busy = Take(true, false, Frames, 100, Frames - 300, 440);
        Assert.Same(busy, SoundingSpan.Of(busy).Take);
        Assert.Equal(0, SoundingSpan.Of(busy).FirstFrame);

        (byte[] silent, long at) = SoundingSpan.Of(FloatTake.Encode(new float[Frames], null, Rate));
        Assert.Equal(48, silent.Length);
        Assert.Equal(0, at);

        // -0.0 is a sample that is not +0 (its sign bit is set): it is kept, so a sum never loses its sign
        float[] x = new float[Frames];
        x[50000] = -0.0f;
        (byte[] signed, long from) = SoundingSpan.Of(FloatTake.Encode(x, null, Rate));
        Assert.Equal(50000, from);
        Assert.Equal(48, signed.Length);

        byte[] odd = [.. Take(true, false, Frames, 30000, 9000, 440), 0];
        Assert.Same(odd, SoundingSpan.Of(odd).Take);
    }

    [Fact]
    public void Trim_remembers_the_first_frame_of_the_array_it_made()
    {
        byte[] whole = Take(true, true, Frames, 12345, 4000, 440);
        byte[] part = SoundingSpan.Trim(whole);
        Assert.Equal(12345, SoundingSpan.FirstFrameOf(part));
        Assert.Equal(0, SoundingSpan.FirstFrameOf(whole));
        Assert.Equal(0, SoundingSpan.FirstFrameOf((byte[])part.Clone()));
    }

    public static TheoryData<string, bool, bool, long> Mixes()
    {
        TheoryData<string, bool, bool, long> data = [];
        foreach (string type in new[] { "mixer", "bus" })
        {
            foreach (bool floats in new[] { true, false })
            {
                foreach (bool stereo in new[] { true, false })
                {
                    foreach (long shift in new long[] { 0, 20000, -25000, -100000, Frames - 1000 })
                    {
                        data.Add(type, floats, stereo, shift);
                    }
                }
            }
        }

        return data;
    }

    private static async Task<byte[]> MixAsync(string type, bool floats, Dictionary<string, byte[]> inputs, Dictionary<string, InputPlacement> placements)
    {
        string body = type == "mixer" ? "  gains \"-3 -1.5 2 0\"\n  pan \"l 12 r c\"\n" : "  gains \"-3 -1.5 2 0\"\n  pan \"l 12 r c\"\n  gain auto(1:-6, 2:0)\n";
        string song = "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\n" + type + " b {\n" + body + "}\n\nmaster out {\n  from b.audio -> audio\n}\n";
        BlockNode block;
        using (SyntaxGate.Use(SyntaxGate.Implemented)) block = Parser.Parse(song, EngineRig.Spec).Blocks.Single(b => b.Name == "b");
        TemplateSpec spec = EngineRig.Spec.Templates[type];
        RenderRequest request = new(block, spec, Rate, Frames / 2, 1, 2, new HashSet<int> { 1, 2 }, inputs, 0, FloatEveryEffectTests.ProjectFolder.Value)
        {
            AmpleVersion = floats ? 4 : 1,
            FloatTakes = floats,
            FloatAll = floats,
            Placements = placements.Count > 0 ? placements : null,
        };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == type).RenderAsync(request, CancellationToken.None);
        return outputs[0].Data;
    }

    [Theory]
    [MemberData(nameof(Mixes))]
    public async Task A_mix_of_the_sounding_parts_is_the_mix_of_the_whole_inputs(string type, bool floats, bool stereo, long shift)
    {
        Dictionary<string, byte[]> whole = new()
        {
            ["in1"] = Take(floats, stereo, Frames, 30000, 9000, 440),
            ["in2"] = Take(floats, false, Frames + 5000, Frames - 4000, 9000, 230.7),
            ["in3"] = floats ? FloatTake.Encode(new float[Frames], null, Rate) : Wav.Encode(new short[Frames], Rate),
            ["in4"] = Take(floats, stereo, Frames, 1, Frames - 30000, 97.3),
        };
        Dictionary<string, InputPlacement> placed = shift == 0 ? [] : new() { ["in1"] = new InputPlacement(shift), ["in4"] = new InputPlacement(-shift / 2) };
        byte[] expected = await MixAsync(type, floats, whole, placed);

        Dictionary<string, byte[]> parts = [];
        Dictionary<string, InputPlacement> moved = [];
        long trimmed = 0;
        foreach ((string slot, byte[] take) in whole)
        {
            (byte[] part, long first) = SoundingSpan.Of(take);
            parts[slot] = part;
            trimmed += take.Length - part.Length;
            long at = (placed.TryGetValue(slot, out InputPlacement? p) ? p.OffsetSamples : 0) + first;
            if (at != 0) moved[slot] = new InputPlacement(at);
        }

        Assert.True(trimmed > 0, "nothing was trimmed: the test proves nothing");
        Assert.Equal(expected, await MixAsync(type, floats, parts, moved));
    }
}

/// <summary>The build hands a mixer the sounding part of each input at the right frame: the mix is the inputs added where they really sound.</summary>
public sealed class SoundingSpanBuildTests
{
    private const int Bar = PulseSegmentPlannerTests.Bar;

    private static double[] Left(EngineRig rig, BuildReport report, string block)
    {
        BlockResult result = report.Blocks.Single(b => b.Block == block);
        Assert.True(result.TakeId is not null, $"{block}: {result.Status} {result.Message}");
        TakeRecord take = rig.Bank.GetTake(result.TakeId!);
        using Stream data = rig.Bank.OpenData(take.Data.First(d => d.Role is "audio" or "mix" or "out").DataId);
        using MemoryStream ms = new();
        data.CopyTo(ms);
        return FloatTake.DecodeScaled(ms.ToArray()).Left;
    }

    [Fact]
    public async Task A_mixer_adds_a_placed_input_and_an_input_on_the_songs_time_where_they_sound()
    {
        string song = "composition \"sounding\" { ample 3  tempo 120  master-seed 7 }\n"
            + "midi-clip a at 3 for 2 {\n  notes 1:2:1:60:100\n}\n"
            + "midi-clip b at 1 for 6 {\n  notes 4:1:1:67:100\n}\n"
            + "synth late at 3 for 2 {\n  wave saw\n  from a.notes -> notes\n}\n"
            + "synth whole {\n  wave square\n  from b.notes -> notes\n}\n"
            + "mixer inner {\n  from whole.audio -> audio1\n}\n"
            + "mixer sum {\n  from late.audio -> audio1\n  from inner.audio -> audio2\n}\n"
            + "master final {\n  from sum.audio -> audio\n}\n";
        using EngineRig rig = await EngineRig.CreateAsync();
        BuildReport report = await rig.Engine.BuildAsync(EngineRig.Parse(song));
        double[] late = Left(rig, report, "late"), whole = Left(rig, report, "inner"), sum = Left(rig, report, "sum");
        Assert.Contains(late, v => Math.Abs(v) > 300);
        Assert.Contains(whole, v => Math.Abs(v) > 300);
        Assert.True(late[0] == 0 && whole[0] == 0, "the inputs start silent, so the build trims them");
        for (int i = 0; i < sum.Length; i++)
        {
            int at = i - (2 * Bar);
            double want = (at >= 0 && at < late.Length ? late[at] : 0) + (i < whole.Length ? whole[i] : 0);
            Assert.True(Math.Abs(sum[i] - want) <= 1e-3 + (1e-6 * Math.Abs(want)), $"frame {i}: {sum[i]} against {want}");
        }
    }
}
