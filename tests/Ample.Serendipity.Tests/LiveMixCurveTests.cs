using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Docs;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The curves of a mixer, a bus and a send in the live sum of Fuse and Pulse (plan/nectar/handover/channel-curves.md): bit for bit the take of the
/// build, in pulls of any size, after a jump and after a turn that
/// is taken back.
/// </summary>
public sealed class LiveMixCurveTests
{
    private const int Rate = 16000;   // one bar is one second
    private const int Bars = 3;
    private const int Frames = Bars * Rate;
    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
    private static readonly StreamTiming Timing = new(1, Rate, Rate, Rate, 4, 2, true, false);

    // a sound that says where it is: another number at every frame, so a frame that is one off is seen
    private static short At(int input, long frame) => (short)(((frame * (37 + input) + (input * 5000)) % 24000) - 12000);

    private sealed class Tone(int input) : IFuseInput
    {
        private long frame;

        public int Channels => 2;

        public TakeStream? FirstTake => null;

        public int SampleRate => Rate;

        public int Contiguous() => (int)(Frames - frame);

        public long NextFrame() => frame;

        public int Pull(Span<int> into, int frames)
        {
            for (int f = 0; f < frames; f++) into[2 * f] = into[(2 * f) + 1] = At(input, frame + f);
            frame = (frame + frames) % Frames;
            return frames;
        }

        public void ReadyNow()
        {
        }

        public void RetireAll()
        {
        }

        public void SeekTo(long to) => frame = to;
    }

    private static BlockNode Block(string type, string[] parameters)
    {
        BlockNode block = new() { Type = type, Name = "scene" };
        foreach (string line in parameters) block.Parameters.Add(new Parameter(line[..line.IndexOf(' ', StringComparison.Ordinal)], line[(line.IndexOf(' ', StringComparison.Ordinal) + 1)..], 0));
        return block;
    }

    private static async Task<byte[]> BuiltAsync(BlockNode block, bool floats, string role)
    {
        Dictionary<string, byte[]> inputs = [];
        foreach (int k in new[] { 1, 2 })
        {
            short[] side = [.. Enumerable.Range(0, Frames).Select(f => At(k, f))];
            inputs["in" + k] = StereoWav.Encode(new StereoBuffer(side, side), Rate);
        }

        RenderRequest request = new(block, Spec.Templates[block.Type], Rate, Rate, 1, Bars, new HashSet<int>(Enumerable.Range(1, Bars)), inputs, 1, System.IO.Path.GetTempPath())
        {
            AmpleVersion = floats ? 3 : 1,
            FloatTakes = floats,
            FloatAll = floats,
        };
        return (await BuiltInRenderers.All.Single(r => r.BlockType == block.Type).RenderAsync(request, CancellationToken.None)).Single(o => o.Role == role).Data;
    }

    private static (IFuseInput Sum, Action<BlockNode, Func<string, string?>?> Turn) Live(BlockNode block, bool floats)
    {
        Dictionary<string, FuseChainVoice> voices = new() { ["in1"] = new(new Tone(1), []), ["in2"] = new(new Tone(2), []) };
        if (block.Type == "send")
        {
            SendSource send = new(block, voices, sendOutput: true, floats: floats, timing: Timing);
            return (send, send.Turn);
        }

        MixSource mix = new(block, voices, floatTakes: floats, timing: Timing);
        return (mix, mix.Turn);
    }

    // the frames [from, to) in pulls of odd sizes, never over the lap
    private static int[] Pull(IFuseInput sum, int from, int to)
    {
        int[] all = new int[(to - from) * 2], sizes = [1, 377, 1024, 96, 4001];
        for (int at = from, i = 0; at < to; i++)
        {
            int n = Math.Min(sizes[i % sizes.Length], to - at);
            Assert.Equal(n, sum.Pull(all.AsSpan((at - from) * 2, n * 2), n));
            at += n;
        }

        return all;
    }

    private static void Same(byte[] built, int[] live, int from, bool floats, string what)
    {
        if (floats)
        {
            FloatTake.FloatView view = new(built);
            for (int f = 0; f < live.Length / 2; f++)
            {
                float left = BitConverter.Int32BitsToSingle(live[2 * f]), right = BitConverter.Int32BitsToSingle(live[(2 * f) + 1]);
                Assert.True(left == view.Left(from + f) && right == view.Right(from + f), $"{what}: frame {from + f}: live {left} {right}, build {view.Left(from + f)} {view.Right(from + f)}");
            }

            return;
        }

        (StereoBuffer take, _) = ChannelAudio.Decode(built);
        for (int f = 0; f < live.Length / 2; f++)
        {
            Assert.True(live[2 * f] == take.Left[from + f] && live[(2 * f) + 1] == take.Right[from + f],
                $"{what}: frame {from + f}: live {live[2 * f]} {live[(2 * f) + 1]}, build {take.Left[from + f]} {take.Right[from + f]}");
        }
    }

    public static TheoryData<string, string[]> Cases => new()
    {
        { "mixer", ["gains 0 -3", "gain2 auto(1:0, 3:-12.5)"] },
        { "mixer", ["pan2 auto(1:-32, 2.5:20)", "gain1 lfo(2, -18, 0)"] },
        { "mixer", ["gain2 auto(1:0, 3:-12)", "mutes off on"] },
        { "mixer", ["fader auto(1:100, 3:20)", "fader-curve nectar", "pan c -7"] },
        { "bus", ["gain auto(1:-12, 3:0)", "gain1 auto(1:-3, 2:0)"] },
        { "bus", ["gain fadein(1, 2)", "fader 42.19 %"] },
        { "bus", ["gain auto(1:0, 4:-20)", "fader auto(1:20, 3:100)", "channels mono"] },
        { "bus", ["mute on", "gain auto(1:0, 4:-20)"] },
        { "send", ["levels -6 -9", "level2 auto(1:-60, 3:0)"] },
        { "send", ["level1 auto(0.5s:0, 1.5s:-20)", "level2 -3 dB"] },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task The_live_sum_is_the_take_of_the_build(string type, string[] parameters)
    {
        BlockNode block = Block(type, parameters);
        bool mono = parameters.Contains("channels mono");
        foreach (bool floats in new[] { false, true })
        {
            byte[] built = await BuiltAsync(block, floats, type == "send" ? "send" : "mix");
            (IFuseInput sum, _) = Live(block, floats);
            Assert.Equal(floats, sum.GiveFloat());
            string what = $"{type} {string.Join(", ", parameters)}, floats {floats}";
            Same(built, Pull(sum, 0, Frames), 0, floats, what);
            Same(built, Pull(sum, 0, 5000), 0, floats, what + ", the next lap");
            sum.SeekTo(20_011);
            Same(built, Pull(sum, 20_011, 40_000), 20_011, floats, what + ", after a jump");
            sum.SeekTo(3);
            Same(built, Pull(sum, 3, 9000), 3, floats, what + (mono ? ", mono" : string.Empty) + ", after a jump back");
        }
    }

    [Fact]
    public async Task A_value_that_is_turned_over_a_curve_holds_and_the_curve_comes_back()
    {
        BlockNode block = Block("mixer", ["gains 0 0", "gain2 auto(1:0, 3:-12)"]);
        (IFuseInput sum, Action<BlockNode, Func<string, string?>?> turn) = Live(block, true);
        sum.GiveFloat();
        Pull(sum, 0, 1000);
        turn(block, name => name == "gain2" ? "-6 dB" : name == "gains" ? "0 0" : null);
        Pull(sum, 1000, 2000);   // the ramp of the turn
        BlockNode held = Block("mixer", ["gains 0 -6"]);
        Same(await BuiltAsync(held, true, "mix"), Pull(sum, 2000, 6000), 2000, true, "held");
        turn(block, null);
        Pull(sum, 6000, 7000);
        Same(await BuiltAsync(block, true, "mix"), Pull(sum, 7000, 12_000), 7000, true, "the curve again");
    }

    [Fact]
    public void Nothing_is_asked_of_memory_while_a_curve_plays()
    {
        (IFuseInput sum, _) = Live(Block("bus", ["gain auto(1:-12, 3:0)", "gain1 lfo(2, -18, 0)", "pan2 auto(1:-32, 3:32)", "fader auto(1:100, 3:50)"]), true);
        sum.GiveFloat();
        int[] buffer = new int[480 * 2];
        for (int i = 0; i < 20; i++) sum.Pull(buffer, 480);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 40; i++) sum.Pull(buffer, 480);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
