using System.Globalization;
using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>A twin of added hits mixes a stretch at a time (<see cref="StreamingInstruments.BlockMix"/>): every sample is the one the frame-by-frame mix gives.</summary>
[Collection("Streaming block mix (process-wide static)")]
public sealed class PulseBlockMixTests
{
    [Theory]
    [InlineData("", false)]
    [InlineData("  mode hold\n  release 40 ms\n", false)]
    [InlineData("  gain 18 dB\n", false)]
    [InlineData("  mode hold\n  gain 6 dB\n", true)]
    public async Task A_sampler_mixed_in_stretches_is_the_frame_by_frame_mix_also_after_a_jump(string extra, bool stereo)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        // loud and long, so notes pile up on each other and the sum clips
        short[] file = new short[(stereo ? 2 : 1) * 90000];
        for (int i = 0; i < file.Length; i++) file[i] = (short)(30000 * Math.Sin(i * 0.031) * (1 - (i / (double)file.Length)));
        Directory.CreateDirectory(Path.Combine(rig.ProjectRoot, "samples"));
        File.WriteAllBytes(Path.Combine(rig.ProjectRoot, "samples", "x.wav"), stereo ? Stereo(file) : Wav.Encode(file, 44100));
        AmpleDocument doc = EngineRig.Parse(PulseSegmentPlannerTests.Header() + $"sampler inst at 1 for 4 {{\n  file samples/x.wav\n{extra}}}\n");
        string notes = "{\"notes\":[" + string.Join(",", Enumerable.Range(0, 60).Select(i =>
            string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{{\"bar\":{1 + (i / 15)},\"beat\":{(i % 15) * 0.27m},\"beats\":{0.1m + (i % 7 * 0.3m)},\"pitch\":{52 + (i * 5 % 19)}," +
                $"\"velocity\":{80 + (i % 40)}}}"))) + "]}";
        BlockNode block = doc.Blocks.Single(b => b.Name == "inst");

        int[] Played(bool blocks, long from)
        {
            StreamingInstruments.BlockMix = blocks;
            IStreamingInstrument twin = StreamingInstruments.Create(
                block, EngineRig.Spec.Templates["sampler"], System.Text.Encoding.UTF8.GetBytes(notes), Ample.Testing.TwinTimings.Sixteen(1, 88200, 44100, 44100), 4, 1, rig.ProjectRoot)!;
            Assert.True(((ISeekableInstrument)twin).SkipTo(from));
            List<int> all = [];
            int[] sizes = [1, 7, 512, 33, 4096, 15, 16, 17];
            for (int i = 0; all.Count < 2 * 150000; i++)
            {
                int[] buffer = new int[2 * sizes[i % sizes.Length]];
                twin.Render(buffer, sizes[i % sizes.Length], 2);
                all.AddRange(buffer);
            }

            return [.. all];
        }

        try
        {
            foreach (long from in new long[] { 0, 100001, 180000 })
            {
                int[] slow = Played(blocks: false, from);
                Assert.Contains(slow, v => v != 0);
                Assert.Equal(slow, Played(blocks: true, from));
            }
        }
        finally
        {
            StreamingInstruments.BlockMix = true;
        }
    }

    // a two-channel 16-bit WAV of the same samples, left and right in turn
    private static byte[] Stereo(short[] samples)
    {
        byte[] wav = Wav.Encode(samples, 44100);
        BitConverter.TryWriteBytes(wav.AsSpan(22), (short)2);
        BitConverter.TryWriteBytes(wav.AsSpan(28), 44100 * 4);
        BitConverter.TryWriteBytes(wav.AsSpan(32), (short)4);
        return wav;
    }

    private const string Head = "composition \"mix\" { ample 1  tempo 120  master-seed 7 }\n";

    [Theory]
    [InlineData("sampler", "  file samples/x.wav\n", false)]
    [InlineData("sampler", "  file samples/x.wav\n  mode hold\n  release 40 ms\n", false)]
    [InlineData("sampler", "  file samples/x.wav\n  gain 18 dB\n", false)]
    [InlineData("sampler", "  file samples/x.wav\n  mode hold\n  gain 6 dB\n", true)]
    [InlineData("bass", "  gain 9 dB\n", false)]
    [InlineData("piano", "  gain 12 dB\n", false)]
    [InlineData("drums", "  kit ample-legacy-v0.1.32\n  pattern beat-A\n", false)]
    public async Task Every_added_hits_twin_mixed_in_stretches_is_the_frame_by_frame_mix_also_after_a_restart(string type, string body, bool stereo)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        // loud and long, so notes pile up on each other and the sum clips
        short[] file = [.. Enumerable.Range(0, 90000).Select(i => (short)(30000 * Math.Sin(i * 0.031) * (1 - (i / 90000.0))))];
        Directory.CreateDirectory(Path.Combine(rig.ProjectRoot, "samples"));
        File.WriteAllBytes(
            Path.Combine(rig.ProjectRoot, "samples", "x.wav"),
            stereo ? StereoWav.Encode(new StereoBuffer(file, [.. file.Select(s => (short)(s / 3))]), 44100) : Wav.Encode(file, 44100));
        AmpleDocument doc = EngineRig.Parse(Head + $"{type} inst at 1 for 4 {{\n{body}}}\n");
        byte[]? notes = type == "drums" ? null : System.Text.Encoding.UTF8.GetBytes("{\"notes\":[" + string.Join(",", Enumerable.Range(0, 60).Select(i => string.Create(
            CultureInfo.InvariantCulture,
            $"{{\"bar\":{1 + (i / 15)},\"beat\":{(i % 15) * 0.27m},\"beats\":{0.1m + (i % 7 * 0.3m)},\"pitch\":{52 + (i * 5 % 19)},\"velocity\":{80 + (i % 40)}}}"))) + "]}");
        BlockNode block = doc.Blocks.Single(b => b.Name == "inst");

        // buffers of many sizes, some under a vector, some over the stretch of 512; the second pass after a restart (a loop)
        int[] Played(bool blocks)
        {
            StreamingInstruments.BlockMix = blocks;
            IStreamingInstrument twin = StreamingInstruments.Create(
                block, EngineRig.Spec.Templates[type], notes, Ample.Testing.TwinTimings.Sixteen(1, 88200, 44100, 44100), 4, 1, rig.ProjectRoot)!;
            List<int> all = [];
            int[] sizes = [1, 7, 512, 33, 4096, 15, 16, 17, 513];
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0, done = 0; done < 400000; done += sizes[i++ % sizes.Length])
                {
                    int[] buffer = new int[2 * sizes[i % sizes.Length]];
                    twin.Render(buffer, sizes[i % sizes.Length], 2);
                    all.AddRange(buffer);
                }

                twin.Restart();
            }

            return [.. all];
        }

        bool before = StreamingInstruments.BlockMix;
        try
        {
            int[] slow = Played(blocks: false);
            Assert.Contains(slow, v => v != 0);
            Assert.Equal(slow, Played(blocks: true));
        }
        finally
        {
            StreamingInstruments.BlockMix = before;
        }
    }
}
