using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The effects with a wave, a noise or a window of their own (tape, talkbox, galactic, mda-leslie, pitch repsycho, orbitkick) sound as the build right after a
/// jump and at a new lap (L-15): what depends only on the frame is worked out from the frame.
/// </summary>
public sealed class LiveJumpAndLapTests
{
    private const int Rate = 44100, Frames = 9 * Rate;

    // two notes a second with an echo of noise, from quiet to loud
    private static readonly float[] Left = Sound(110.3, 3), Right = Sound(165.7, 5), Voice = Sound(140.1, 9);

    private static float[] Sound(double hz, uint seed)
    {
        float[] x = new float[Frames];
        for (int i = 0; i < Frames; i++)
        {
            seed = ToTape9Core.XorShift(seed);
            double fall = Math.Exp(-(i % (Rate / 2)) / (Rate * 0.12)); // sample-math-ok: test input
            double wave = Math.Sin(2 * Math.PI * hz * i / Rate) + (0.4 * Math.Sin(2 * Math.PI * hz * 3.01 * i / Rate)); // sample-math-ok: test input
            x[i] = (float)(Math.Round(((0.5 * fall * wave) + (0.05 * fall * ((seed / 4294967296.0) - 0.5))) * 32000) / 32768.0);
        }

        return x;
    }

    private static BlockNode Block(string type, string lines, int version) => Parser.Parse(
        $"composition \"x\" {{ ample {version}  tempo 120  master-seed 7 }}\n\n{type} b {{\n{lines}}}\n", EngineRig.Spec).Blocks.Single(b => b.Name == "b");

    private static Func<string, string> Reader(BlockNode block, int version) => name => name == "math" ? MathReading.WordOf(block, version)
        : block.Parameters.LastOrDefault(p => p.Name == name)?.Value ?? EngineRig.Spec.Templates[block.Type].Parameters.GetValueOrDefault(name) ?? string.Empty;

    private static byte[] Encode(float[] l, float[] r, bool floats) => floats ? FloatTake.Encode(l, r, Rate)
        : StereoWav.Encode(new StereoBuffer([.. l.Select(v => (short)(v * 32768))], [.. r.Select(v => (short)(v * 32768))]), Rate);

    private static async Task<(float[] Left, float[] Right)> BuildAsync(BlockNode block, int version)
    {
        bool floats = version >= 3;
        Dictionary<string, byte[]> inputs = block.Type == "talkbox"
            ? new() { ["in"] = Encode(Left, Right, floats), ["modulator"] = Encode(Voice, Voice, floats) }
            : new() { ["in"] = Encode(Left, Right, floats) };
        RenderRequest request = new(
            block, EngineRig.Spec.Templates[block.Type], Rate, Frames / 9, 1, 9, new HashSet<int>(Enumerable.Range(1, 9)), inputs, 7, Path.GetTempPath())
        {
            AmpleVersion = version,
            FloatTakes = floats,
            FloatAll = floats,
        };
        byte[] built = (await BuiltInRenderers.All.Single(r => r.BlockType == block.Type).RenderAsync(request, CancellationToken.None)).First(o => o.Role == "out").Data;
        (float[] left, float[] right, _, _) = FloatTake.Decode(built);
        return (left, right);
    }

    private static IStreamingEffect Twin(BlockNode block, int version) => StreamingEffects.Create(
        block.Type, Reader(block, version), Rate, 2, keyed: block.Type == "talkbox", timing: new StreamTiming(1, Rate, Rate, Rate, 4, version, version >= 3, version >= 3))
        ?? throw new InvalidOperationException("no twin for " + block.Type);

    private static (float[] Left, float[] Right) Play(IStreamingEffect twin, bool floats, long from, long to)
    {
        float[] outLeft = new float[to - from], outRight = new float[to - from];
        int turn = 0;
        int[] sizes = [512, 333, 64, 1021];
        for (long at = from; at < to;)
        {
            int n = (int)Math.Min(sizes[turn++ % sizes.Length], to - at);
            float[] sound = new float[n * 2], key = new float[n * 2];
            for (int f = 0; f < n; f++)
            {
                (sound[f * 2], sound[(f * 2) + 1]) = (Left[at + f], Right[at + f]);
                key[f * 2] = key[(f * 2) + 1] = Voice[at + f];
            }

            if (floats && twin is IFloatStreamingEffect wide && wide.TakesFloat(true))
            {
                if (twin is IFloatKeyedStreamingEffect keyed) keyed.ProcessFloat(sound, key, n, at);
                else wide.ProcessFloat(sound, n, at);
            }
            else
            {
                int[] steps = [.. sound.Select(v => (int)(v * 32768))], keys = [.. key.Select(v => (int)(v * 32768))];
                if (twin is IKeyedStreamingEffect keyed) keyed.Process(steps, keys, n, at);
                else twin.Process(steps, n, at);
                for (int i = 0; i < steps.Length; i++) sound[i] = steps[i] / 32768f;
            }

            for (int f = 0; f < n; f++) (outLeft[at - from + f], outRight[at - from + f]) = (sound[f * 2], sound[(f * 2) + 1]);
            at += n;
        }

        return (outLeft, outRight);
    }

    // rings: the first seconds in which the sound may differ from the build after a new lap, where the sound of the last lap still rings
    [Theory]
    [InlineData("tape", "", 0.2)]
    [InlineData("tape", "  flutter 90 %\n  flutter-speed 80 %\n  dust 40 %\n", 0.2)]
    [InlineData("tape", "  shape 90 %\n  head-bump 0 %\n", 0.05)]
    [InlineData("mda-leslie", "", 0.05)]
    [InlineData("mda-leslie", "  speed slow\n", 0.05)]
    [InlineData("talkbox", "  level raw\n", 0.1)]
    [InlineData("talkbox", "  level raw\n  limit on\n  ceiling -12\n", 0.6)]
    [InlineData("pitch", "  method repsycho\n  semitones -5\n", 0.3)]
    [InlineData("pitch", "  method repsycho\n  semitones -5\n  threshold -30\n", 0.8)]
    [InlineData("galactic", "  replace 100 %\n  bigness 20 %\n  detune 90 %\n", 2.5)]
    public async Task After_a_jump_and_at_a_new_lap_the_twin_is_the_build(string type, string lines, double rings)
    {
        foreach (int version in new[] { 1, 4 })
        {
            // the last bit of a float, or the last step of 16 bits: a head bump and a room fall for ever, ever quieter
            double same = type is "tape" or "galactic" ? version == 1 ? 1.01 / 32768 : 1e-6 : 0;
            BlockNode block = Block(type, lines, version);
            (float[] Left, float[] Right) built = await BuildAsync(block, version);
            int warm = StreamingEffects.MemoryOf(type, Reader(block, version), Rate);
            IStreamingEffect twin = Twin(block, version);
            Play(twin, version >= 3, 0, 7001);
            foreach (int to in new[] { (5 * Rate) + 77, Rate / 3 })
            {
                twin.Reset();
                int from = Math.Max(0, to - warm);
                double off = Off(Play(twin, version >= 3, from, to + (2 * Rate)), built, from, to);
                Assert.True(off <= same, $"ample {version}, a jump to frame {to}: {off} off");
            }

            foreach (int to in new[] { 0, (2 * Rate) + 131 })
            {
                double off = Off(Play(twin, version >= 3, to, to + (4 * Rate)), built, to, to + (int)(rings * Rate));
                Assert.True(off <= same, $"ample {version}, a lap from frame {to}: {off} off");
            }
        }
    }

    /// <summary>
    /// What cannot be worked out from the frame: the long room of galactic (its tail before the two seconds of a warm-up is missing after a jump, and the
    /// tail of the last lap rings on), and the kick of orbitkick, whose wave goes on from every kick before it. After a jump both stay near the build.
    /// </summary>
    [Theory]
    [InlineData("galactic", "", 0.05)]
    [InlineData("orbitkick", "", 0.05)]
    public async Task What_follows_all_the_sound_before_it_is_near_the_build_after_a_jump(string type, string lines, double near)
    {
        BlockNode block = Block(type, lines, 4);
        IStreamingEffect twin = Twin(block, 4);
        int to = (5 * Rate) + 77, from = to - StreamingEffects.MemoryOf(type, Reader(block, 4), Rate);
        double off = Off(Play(twin, true, from, to + (2 * Rate)), await BuildAsync(block, 4), from, to);
        Assert.InRange(off, 1e-6, near);
    }

    // the most a run that starts at frame `start` differs from the build, from frame `from` on
    private static double Off((float[] Left, float[] Right) run, (float[] Left, float[] Right) built, int start, int from)
    {
        double most = 0;
        for (int f = from - start; f < run.Left.Length; f++)
        {
            most = Math.Max(most, Math.Max(Math.Abs(run.Left[f] - built.Left[start + f]), Math.Abs(run.Right[f] - built.Right[start + f])));
        }

        return most;
    }

    [Theory]
    [InlineData("tape", "  flutter 100 %\n  flutter-speed 100 %\n", 0.02)]
    [InlineData("tape", "", 0.002)]
    [InlineData("galactic", "  detune 100 %\n", 0.002)]
    [InlineData("mda-leslie", "", 0.002)]
    [InlineData("talkbox", "  level raw\n", 0.001)]
    public void A_held_note_does_not_click_at_a_new_lap(string type, string lines, double most)
    {
        IStreamingEffect twin = Twin(Block(type, lines, 4), 4);
        float[] all = new float[Rate * 4 * 2];
        for (int at = 0; at < Rate * 4; at += 441)
        {
            for (int f = at; f < at + 441; f++) all[f * 2] = all[(f * 2) + 1] = (float)(0.4 * Math.Sin(2 * Math.PI * 200 * f / Rate)); // sample-math-ok: test input
            float[] key = all.AsSpan(at * 2, 882).ToArray();

            // the note goes on, the place jumps every second: far into the song, back near its start, and there again
            int lap = at / Rate;
            long take = lap == 0 ? at : (lap == 2 ? 31 : (600L * Rate) + 77) + (at % Rate);
            if (twin is IFloatKeyedStreamingEffect keyed) keyed.ProcessFloat(all.AsSpan(at * 2, 882), key, 441, take);
            else ((IFloatStreamingEffect)twin).ProcessFloat(all.AsSpan(at * 2, 882), 441, take);
        }

        for (int f = Rate - 5; f < all.Length / 2; f++)
        {
            double bend = Math.Abs(all[f * 2] - (2 * all[(f - 1) * 2]) + all[(f - 2) * 2]);
            Assert.True(bend < most, $"a click of {bend} at frame {f}");
        }
    }

    [Fact]
    public void A_knob_of_the_flutter_turned_while_it_plays_is_in_place_at_the_next_lap()
    {
        // twelve seconds with one flutter, then another one: the places kept for the first are not used for the second
        IStreamingEffect turned = Twin(Block("tape", "  flutter 80 %\n", 4), 4), fresh = Twin(Block("tape", "  flutter 80 %\n  flutter-speed 90 %\n", 4), 4);
        Silent(turned, 0, 12 * Rate);
        Assert.True(((IRetunableEffect)turned).TryRetune(Twin(Block("tape", "  flutter 80 %\n  flutter-speed 90 %\n", 4), 4)));
        Silent(turned, 12 * Rate, 20 * Rate);
        Silent(fresh, 0, 14 * Rate);
        Silent(turned, 13 * Rate, 14 * Rate);
        Assert.Equal(Play(fresh, 14 * Rate), Play(turned, 14 * Rate));

        static void Silent(IStreamingEffect twin, long from, long to)
        {
            float[] nothing = new float[2 * 900];
            for (long at = from; at < to; at += 900)
            {
                Array.Clear(nothing);
                ((IFloatStreamingEffect)twin).ProcessFloat(nothing, 900, at);
            }
        }

        static float[] Play(IStreamingEffect twin, long at)
        {
            float[] sound = [.. Enumerable.Range(0, 2 * 4000).Select(i => Left[i])];
            ((IFloatStreamingEffect)twin).ProcessFloat(sound, 4000, at);
            return sound;
        }
    }

    [Fact]
    public void A_run_worked_out_at_once_has_the_bits_of_one_frame_after_the_other()
    {
        Random random = new(5);
        for (int turn = 0; turn < 400; turn++)
        {
            double x = turn % 3 == 0 ? 0 : random.NextDouble() * 4;
            double step = Math.Pow(10, -1 - (random.NextDouble() * 5)); // sample-math-ok: test input
            if (turn % 4 == 0) step = BitConverter.Int64BitsToDouble((BitConverter.DoubleToInt64Bits(step) & ~0xFFFL) | (1L << random.Next(12)));   // halfway steps
            long times = random.Next(200_000), done = 0;
            double sum = x;
            while (done < times && sum + step <= Math.PI * 2)
            {
                sum += step;
                done++;
            }

            Assert.Equal(BitConverter.DoubleToInt64Bits(sum), BitConverter.DoubleToInt64Bits(ExactRun.Add(x, step, times, Math.PI * 2, out long made)));
            Assert.Equal(done, made);
        }

        Assert.Equal((7.0, 5L), (ExactRun.Add(7, 0, 5, 9, out long still), still));
        uint state = 0x9E3779B9;
        for (int i = 0; i <= 5000; i++)
        {
            Assert.Equal(state, ExactRun.XorShift(0x9E3779B9, i));
            state = ToTape9Core.XorShift(state);
        }
    }
}
