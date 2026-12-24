using System.Text;
using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The live twin of the sampler 2.0 (plan instrument-depth ID15): the hits of the take played live give the samples of the take, for a mono and a stereo file,
/// with a pan (one pass per side), loops, slices, choke, the envelope, filters and the matrix, in any buffer size and after a jump.
/// </summary>
public sealed class SamplerTwoTwinTests
{
    private const int Rate = 8000;
    private const int Bar = Rate * 2;   // 4 beats at 120

    private static readonly byte[] Notes = Encoding.UTF8.GetBytes(
        "{\"notes\":[{\"bar\":1,\"beat\":0,\"beats\":1.5,\"pitch\":60,\"velocity\":100},{\"bar\":1,\"beat\":1,\"beats\":2,\"pitch\":64,\"velocity\":80},"
        + "{\"bar\":1,\"beat\":3,\"beats\":3,\"pitch\":62,\"velocity\":120},{\"bar\":2,\"beat\":2.5,\"beats\":0.5,\"pitch\":61,\"velocity\":60}]}");

    private static string Song(string body) =>
        "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\nmidi-clip m at 1 for 2 {\n  chords Am\n}\n\n"
        + "sampler lead {\n  from m.notes -> notes\n  file hit.wav\n" + body + "}\n\nmaster out {\n  from lead.audio -> audio\n}\n";

    private static BlockNode Block(string body)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        AmpleDocument doc = Parser.Parse(Song(body), EngineRig.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        return doc.Blocks.Single(b => b.Name == "lead");
    }

    // a file of a second with two different channels (a stereo file is played once per channel)
    private static string Project(bool stereo)
    {
        string root = Path.Combine(Path.GetTempPath(), "ample-sampler-twin-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        short[] left = [.. Enumerable.Range(0, Rate).Select(i => (short)(((i * 37 % 4000) - 2000) * 6 * (Rate - i) / Rate))];
        short[] right = [.. Enumerable.Range(0, Rate).Select(i => (short)(((i * 53 % 3000) - 1500) * 7 * (Rate - i) / Rate))];
        File.WriteAllBytes(Path.Combine(root, "hit.wav"), stereo ? StereoWav.Encode(new StereoBuffer(left, right), Rate) : Wav.Encode(left, Rate));
        return root;
    }

    private static async Task<StereoBuffer> Take(BlockNode block, string root)
    {
        RenderRequest request = new(
            block, EngineRig.Spec.Templates["sampler"], Rate, Bar, 1, 2, new HashSet<int> { 1, 2 }, new Dictionary<string, byte[]> { ["notes"] = Notes }, 5, root)
        {
            BeatsPerBar = 4,
        };
        IBlockRenderer renderer = BuiltInRenderers.All.First(r => r.BlockType == "sampler");
        return ChannelAudio.Decode((await renderer.RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "audio").Data).Buffer;
    }

    private static IStreamingInstrument Twin(BlockNode block, string root) =>
        StreamingInstruments.Create(block, EngineRig.Spec.Templates["sampler"], Notes, Ample.Testing.TwinTimings.Sixteen(1, Bar, Rate, Rate), 2, 5, root)
        ?? throw new InvalidOperationException("no twin: " + StreamingInstruments.TakeReason(block, root));

    private static (short[] Left, short[] Right) Play(IStreamingInstrument twin, long frames, int size)
    {
        short[] l = new short[frames], r = new short[frames];
        int[] buffer = new int[2 * 4096];
        for (long done = 0; done < frames;)
        {
            int n = (int)Math.Min(frames - done, size);
            twin.Render(buffer, n, 2);
            for (int i = 0; i < n; i++)
            {
                l[done + i] = (short)buffer[2 * i];
                r[done + i] = (short)buffer[(2 * i) + 1];
            }

            done += n;
        }

        return (l, r);
    }

    public static TheoryData<string, bool> Patches()
    {
        string[] bodies =
        [
            "  amp { attack 10 ms  decay 100 ms  sustain 50 %  release 80 ms }\n  filter 1 { type lowpass  cutoff 1500 Hz  resonance 30 % }\n"
            + "  lfo 1 { rate 4 Hz }\n  mod 1 { from lfo1  to filter1.cutoff  amount 30 % }\n",
            "  amp { pan 50 % }\n  lfo 1 { rate 3 Hz }\n  mod 1 { from lfo1  to amp.pan  amount 60 % }\n",
            "  mode hold\n  loop { mode forward  start 100 ms  end 200 ms }\n  amp { release 50 ms }\n",
            "  slices { count 4  first-key 60 }\n  choke { self on }\n",
            "  play { fit 1/2  reverse on }\n  mod 1 { from constant  to amp.pitch  amount 25 % }\n",
            "  play { start 100 ms }\n  amp { velocity 100 % }\n",
            ShaperMod,
            "  tracking { formant keep  tune 30 cents }\n  loop { mode forward  start 100 ms  end 300 ms }\n",
            // what a new note does to the one before it, and the loop of a held key (FN-06, FN-07)
            "  mode hold\n  amp { release 200 ms }\n  voice { new-note cut }\n",
            "  voice { new-note fade  fade-out 120 ms }\n",
            "  voice { new-note off  duplicate sample  duplicate-action cut }\n  amp { release 300 ms }\n",
            "  mode hold\n  amp { release 400 ms }\n  sustain-loop { mode ping-pong  start 50 ms  end 120 ms }\n  loop { mode forward  start 200 ms  end 300 ms }\n",
        ];
        TheoryData<string, bool> data = [];
        foreach (string body in bodies)
        {
            data.Add(body, false);
            data.Add(body, true);
        }

        return data;
    }

    // a shaper written at mix 0 that a slot opens, its drive and bias moved too
    private const string ShaperMod = "  shaper { type soft  drive 6 dB  mix 0 % }\n  lfo 1 { rate 3 Hz }\n  mod 1 { from lfo1  to shaper.mix  amount 80 % }\n"
        + "  mod 2 { from constant  to shaper.drive  amount 40 % }\n  mod 3 { from lfo1  to shaper.bias  amount 20 % }\n";

    [Fact]
    public async Task A_sampler_moves_its_formants_unless_it_is_told_to_keep_them()
    {
        string root = Project(false);
        try
        {
            StereoBuffer plain = await Take(Block("  tracking { tune 30 cents }\n"), root);
            StereoBuffer move = await Take(Block("  tracking { tune 30 cents  formant move }\n"), root);
            StereoBuffer keep = await Take(Block("  tracking { tune 30 cents  formant keep }\n"), root);
            Assert.Equal(plain.Left, move.Left);
            Assert.NotEqual(plain.Left, keep.Left);
            Assert.Contains(keep.Left, s => Math.Abs(s) > 1000);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Psola_keeps_the_length_and_the_formant_of_a_pulse_train()
    {
        // a pulse train at 200 Hz through a resonance at 1500 Hz: up a fifth, the pulses come closer and the ringing keeps its frequency
        const int rate = 44100;
        short[] voice = new short[rate / 2];
        double y1 = 0, y2 = 0, w = 2 * Math.PI * 1500 / rate, rr = 0.995;
        for (int i = 0; i < voice.Length; i++)
        {
            double x = i % (rate / 200) == 0 ? 6000 : 0, y = x + (2 * rr * Math.Cos(w) * y1) - (rr * rr * y2);
            y2 = y1;
            y1 = y;
            voice[i] = FixedAudio.Clip((long)Math.Round(y));
        }

        int[] shifted = TimeStretch.PitchShift([.. voice.Select(v => (int)v)], 700, rate, TimeStretch.MethodVoice);
        Assert.Equal(voice.Length, shifted.Length);
        Assert.InRange(Crossings(shifted[4410..17640]) / Crossings(voice.Select(v => (int)v).ToArray()[4410..17640]), 0.9, 1.1);
    }

    // zero crossings per sample: the ringing of the resonance sets them, not the pulse rate
    private static double Crossings(int[] x) => Enumerable.Range(1, x.Length - 1).Count(i => (x[i - 1] < 0) != (x[i] < 0)) / (double)x.Length;

    [Fact]
    public async Task The_matrix_moves_the_drive_bias_and_mix_of_the_shaper()
    {
        string root = Project(false);
        try
        {
            StereoBuffer moved = await Take(Block(ShaperMod), root);
            StereoBuffer still = await Take(Block("  shaper { type soft  drive 6 dB  mix 0 % }\n  lfo 1 { rate 3 Hz }\n"), root);
            Assert.NotEqual(still.Left, moved.Left);
            foreach (string slot in new[] { "mod 2", "mod 3" })
            {
                string without = string.Join('\n', ShaperMod.Split('\n').Where(l => !l.Contains(slot, StringComparison.Ordinal)));
                Assert.NotEqual((await Take(Block(without), root)).Left, moved.Left);
            }

            // without a shaper section the destinations are refused
            string bare = ShaperMod.Replace("  shaper { type soft  drive 6 dB  mix 0 % }\n", string.Empty, StringComparison.Ordinal);
            Exception e = await Assert.ThrowsAnyAsync<Exception>(() => Take(Block(bare), root));
            Assert.Contains("shaper.mix", e.Message, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [MemberData(nameof(Patches))]
    public async Task The_twin_gives_the_samples_of_the_take(string body, bool stereo)
    {
        string root = Project(stereo);
        try
        {
            BlockNode block = Block(body);
            StereoBuffer take = await Take(block, root);
            IStreamingInstrument twin = Twin(block, root);
            (short[] l, short[] r) = Play(twin, take.Left.Length, 333);
            Assert.Equal(take.Left, l);
            Assert.Equal(take.Right, r);
            Assert.Contains(l, s => Math.Abs(s) > 1000);
            Assert.Null(StreamingInstruments.TakeReason(block, root));

            // after a jump into the second note the twin goes on with the take from there
            ISeekableInstrument seek = (ISeekableInstrument)Twin(block, root);
            long middle = (Bar / 2) + 333;
            Assert.True(seek.SkipTo(middle));
            Assert.Equal(take.Right[(int)middle..], Play(seek, take.Left.Length - middle, 500).Right);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void A_sampler_that_reads_its_choke_input_plays_its_take_and_says_why()
    {
        string text = Song("  from cut.notes -> choke\n  choke { }\n").Replace(
            "sampler lead", "midi-clip cut at 1 for 2 {\n  chords C\n}\n\nsampler lead", StringComparison.Ordinal);
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        AmpleDocument doc = Parser.Parse(text, EngineRig.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        BlockNode block = doc.Blocks.Single(b => b.Name == "lead");
        Assert.Null(StreamingInstruments.Create(block, EngineRig.Spec.Templates["sampler"], Notes, Ample.Testing.TwinTimings.Sixteen(1, Bar, Rate, Rate), 2, 5, Path.GetTempPath()));
        Assert.Contains("choke", StreamingInstruments.TakeReason(block, Path.GetTempPath()), StringComparison.Ordinal);
    }
}
