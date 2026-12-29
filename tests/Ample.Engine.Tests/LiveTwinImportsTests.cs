using System.Buffers.Binary;
using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Takes;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// The live twins of import-audio and midi against the take Build writes, in 16 bit (ample 2, and a file of ample 3 that has no float path) and in float (ample 3):
/// the same samples, frame by frame. Files are made in the test: a 24-bit WAV, a 16-bit WAV at the song's rate and at another rate, a small MIDI file and a plain font.
/// </summary>
public sealed class LiveTwinImportsTests
{
    private const int Bars = 2;

    private static string Song(int ample, string block) =>
        $"composition \"twin\" {{ ample {ample}  tempo 120  master-seed 7 }}\n" + block + "master master {\n  from inst.audio -> audio\n}\n";

    // a chord that is not at the same level in both channels
    private static double Signal(int i, int rate, int channel) =>
        0.4 * Math.Sin(2 * Math.PI * (channel == 0 ? 220.0 : 330.0) * i / rate) + (0.2 * Math.Sin(2 * Math.PI * 1234.5 * i / rate));

    private static byte[] Wav(int bits, int channels, int rate, int seconds)
    {
        int frames = rate * seconds, width = bits / 8, data = frames * channels * width;
        byte[] b = new byte[44 + data];
        "RIFF"u8.CopyTo(b);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(4), 36 + data);
        "WAVEfmt "u8.CopyTo(b.AsSpan(8));
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(16), 16);
        BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(20), 1);
        BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(22), (short)channels);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(24), rate);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(28), rate * channels * width);
        BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(32), (short)(channels * width));
        BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(34), (short)bits);
        "data"u8.CopyTo(b.AsSpan(36));
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(40), data);
        for (int i = 0; i < frames; i++)
        {
            for (int c = 0; c < channels; c++)
            {
                int at = 44 + (((i * channels) + c) * width);
                double v = Signal(i, rate, c);
                if (bits == 16) BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(at), (short)Math.Round(v * 32767));
                else
                {
                    int x = (int)Math.Round(v * 8388607);
                    b[at] = (byte)x;
                    b[at + 1] = (byte)(x >> 8);
                    b[at + 2] = (byte)(x >> 16);
                }
            }
        }

        return b;
    }

    // a small format 0 MIDI file at 480 ppq: C4 for a beat, then E4 and G4 for two beats
    private static byte[] SmallMid()
    {
        byte[] body =
        [
            0, 0x90, 60, 100, 0x83, 0x60, 0x80, 60, 0, 0, 0x90, 64, 110, 0x87, 0x40, 0x80, 64, 0, 0, 0x90, 67, 110, 0x87, 0x40, 0x80, 67, 0, 0, 0xFF, 0x2F, 0,
        ];
        List<byte> file = [.. "MThd"u8.ToArray(), 0, 0, 0, 6, 0, 0, 0, 1, 0x01, 0xE0, .. "MTrk"u8.ToArray(), 0, 0, 0, (byte)body.Length, .. body];
        return [.. file];
    }

    private static async Task<(BlockNode Node, AmpleDocument Doc, byte[] Take, string Root, EngineRig Rig)> BuildAsync(int ample, string block, Func<string, Task> files)
    {
        EngineRig rig = await EngineRig.CreateAsync();
        await files(rig.ProjectRoot);
        AmpleDocument doc = EngineRig.Parse(Song(ample, block));
        BuildReport report = await rig.Engine.BuildAsync(doc);
        BlockResult result = report.Blocks.Single(b => b.Block == "inst");
        Assert.True(result.TakeId is not null, $"inst: {result.Status} {result.Message}");
        TakeRecord take = rig.Bank.GetTake(result.TakeId!);
        using Stream data = rig.Bank.OpenData(take.Data.First(d => d.Role is "mix" or "audio" or "out").DataId);
        using MemoryStream ms = new();
        data.CopyTo(ms);
        return (AmpleVersions.ForBuild(doc).Blocks.Single(b => b.Name == "inst"), doc, ms.ToArray(), rig.ProjectRoot, rig);
    }

    private static IStreamingInstrument TwinOf(AmpleDocument doc, BlockNode node, string root, int bars = Bars)
    {
        StreamTiming timing = new(1, P.Bar, P.Rate, P.Rate, 4, AmpleVersions.Of(doc), false, AmpleVersions.Of(doc) >= 3);
        return StreamingInstruments.Create(node, EngineRig.Spec.Templates[node.Type], null, timing, bars, BuildEngine.SongSeed(doc, node), root)
            ?? throw new InvalidOperationException(node.Type + ": no twin");
    }

    // the twin against the take, every frame of the block, pulled in odd sizes: floats for a float take, else the 16-bit samples
    private static void SameAsTake(IStreamingInstrument twin, byte[] take, bool expectFloat, string what, int bars = Bars)
    {
        Assert.Equal(expectFloat, FloatTake.Is(take));
        int frames = bars * P.Bar;
        float[]? gotFloat = null;
        int[]? gotInt = null;
        if (expectFloat)
        {
            IFloatInstrument floating = Assert.IsAssignableFrom<IFloatInstrument>(twin);
            Assert.True(floating.GivesFloat, what);
            gotFloat = new float[frames * 2];
            for (int at = 0; at < frames; at += 997) floating.RenderFloat(gotFloat.AsSpan(at * 2, Math.Min(997, frames - at) * 2), Math.Min(997, frames - at), 2);
        }
        else
        {
            if (twin is IFloatInstrument f) Assert.False(f.GivesFloat, what);
            gotInt = new int[frames * 2];
            for (int at = 0; at < frames; at += 997) twin.Render(gotInt.AsSpan(at * 2, Math.Min(997, frames - at) * 2), Math.Min(997, frames - at), 2);
        }

        double loudest = 0;
        if (expectFloat)
        {
            (float[] left, float[] right, bool stereo, _) = FloatTake.Decode(take);
            Assert.Equal(frames, left.Length);
            for (int i = 0; i < frames; i++)
            {
                loudest = Math.Max(loudest, Math.Abs(left[i]));
                Assert.True(gotFloat![i * 2] == left[i], $"{what} left at {i}: {gotFloat[i * 2]} against {left[i]}");
                Assert.True(gotFloat[(i * 2) + 1] == (stereo ? right[i] : left[i]), $"{what} right at {i}");
            }
        }
        else
        {
            bool stereo = ChannelAudio.IsStereo(take);
            short[] left, right;
            if (stereo)
            {
                StereoBuffer buffer = StereoWav.Decode(take).Buffer;
                (left, right) = (buffer.Left, buffer.Right);
            }
            else
            {
                left = right = Ample.Audio.Engine.Wav.Decode(take).Samples;
            }

            Assert.Equal(frames, left.Length);
            for (int i = 0; i < frames; i++)
            {
                loudest = Math.Max(loudest, Math.Abs((double)left[i]));
                Assert.True(gotInt![i * 2] == left[i], $"{what} left at {i}: {gotInt[i * 2]} against {left[i]}");
                Assert.True(gotInt[(i * 2) + 1] == right[i], $"{what} right at {i}: {gotInt[(i * 2) + 1]} against {right[i]}");
            }
        }

        Assert.True(loudest > 0.001, what + " is silent");
    }

    // (name, WAV bits, channels, file rate, extra block lines, ample, a float take)
    public static TheoryData<string, int, int, int, string, int, bool> Imports() => new()
    {
        { "24-bit stereo", 24, 2, 44100, "", 3, true },
        { "24-bit mono, start and end and offset", 24, 1, 44100, "  start 0.25\n  end 2.5\n  offset 0.3\n", 3, true },
        { "24-bit stereo, negative offset in beats", 24, 2, 44100, "  offset \"-1 beat\"\n", 3, true },
        { "24-bit in ample 2", 24, 2, 44100, "", 2, false },
        { "16-bit mono at ample 3 (no float path)", 16, 1, 44100, "", 3, false },
        { "16-bit stereo at ample 2", 16, 2, 44100, "  offset 0.5\n", 2, false },
        { "16-bit at another rate (resampled)", 16, 1, 22050, "", 3, false },
        { "24-bit loop (the 16-bit path)", 24, 2, 44100, "  loop on\n  crossfade 0.05\n", 3, false },
    };

    [Theory]
    [MemberData(nameof(Imports))]
    [Trait("Speed", "Slow")]
    public async Task Import_audio_twin_plays_the_take(string what, int bits, int channels, int rate, string lines, int ample, bool floatTake)
    {
        string block = $"import-audio inst at 1 for {Bars} {{\n  file samples/a.wav\n{lines}}}\n";
        (BlockNode node, AmpleDocument doc, byte[] take, string root, EngineRig rig) = await BuildAsync(ample, block, async r =>
        {
            Directory.CreateDirectory(Path.Combine(r, "samples"));
            await File.WriteAllBytesAsync(Path.Combine(r, "samples", "a.wav"), Wav(bits, channels, rate, 3));
        });
        using (rig) SameAsTake(TwinOf(doc, node, root), take, floatTake, what);
    }

    // three clips over eight bars, the first on bar 3: a file that is longer than a clip, with and without beginning again, looped, and in float
    [Theory]
    [InlineData("", 3, 24, true)]
    [InlineData("  placements restart\n", 3, 24, true)]
    [InlineData("  placements restart\n", 3, 16, false)]
    [InlineData("  placements restart\n  loop on\n  crossfade 0.05\n", 3, 16, false)]
    [InlineData("  placements restart\n  offset 0.3\n", 2, 16, false)]
    [Trait("Speed", "Slow")]
    public async Task Import_audio_twin_with_several_clips_plays_the_take(string lines, int ample, int bits, bool floatTake)
    {
        string block = $"import-audio inst at 3 for 2, 6 for 1, 8 for 3 {{\n  file samples/a.wav\n{lines}}}\n";
        (BlockNode node, AmpleDocument doc, byte[] take, string root, EngineRig rig) = await BuildAsync(ample, block, async r =>
        {
            Directory.CreateDirectory(Path.Combine(r, "samples"));
            await File.WriteAllBytesAsync(Path.Combine(r, "samples", "a.wav"), Wav(bits, 2, 44100, 5));
        });
        using (rig) SameAsTake(TwinOf(doc, node, root, 8), take, floatTake, "several clips " + lines, 8);
    }

    [Fact]
    public async Task Import_audio_twin_does_not_read_the_file_while_it_plays()
    {
        string block = $"import-audio inst at 1 for {Bars} {{\n  file samples/a.wav\n}}\n";
        (BlockNode node, AmpleDocument doc, byte[] take, string root, EngineRig rig) = await BuildAsync(3, block, async r =>
        {
            Directory.CreateDirectory(Path.Combine(r, "samples"));
            await File.WriteAllBytesAsync(Path.Combine(r, "samples", "a.wav"), Wav(24, 2, 44100, 3));
        });
        using (rig)
        {
            IStreamingInstrument twin = TwinOf(doc, node, root);
            File.Delete(Path.Combine(root, "samples", "a.wav"));   // loaded when the twin was made: playing needs no file
            SameAsTake(twin, take, true, "after the file is gone");
        }
    }

    [Theory]
    [InlineData(3, true)]
    [InlineData(2, false)]
    public async Task Midi_twin_plays_the_take(int ample, bool floatTake)
    {
        string block = $"midi inst at 1 for {Bars} {{\n  file \"tune.mid\"\n}}\n";
        (BlockNode node, AmpleDocument doc, byte[] take, string root, EngineRig rig) = await BuildAsync(ample, block, async r =>
        {
            MiniGmPack.Install(r);
            await File.WriteAllBytesAsync(Path.Combine(r, "tune.mid"), SmallMid());
        });
        using (rig) SameAsTake(TwinOf(doc, node, root), take, floatTake, "midi at ample " + ample);
    }
}
