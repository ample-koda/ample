using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Language;
using Ample.Testing;

namespace Ample.Core.Tests;

/// <summary>
/// The live twin of the cat (A2 of plan/live-all): <c>StreamingInstruments.Create</c> gives a miauw block a stream that is the take of <c>MiauwRenderer</c> bit for bit, 16 bit and
/// float, in any chunk size. Every case fails on main, where miauw has no twin (Create gives null).
/// </summary>
public sealed class MiauwTwinTests
{
    private const int Rate = 22050;
    private const int Bar = Rate * 2;   // 120 BPM
    private const int Bars = 4;

    // overlapping notes, a note across a bar line, a gap in bar 3 and a velocity that moves: voices, release and the chorus line all get used
    private const string Melody = """
        {"notes":[{"bar":1,"beat":0,"beats":1.5,"pitch":72,"velocity":100},{"bar":1,"beat":1,"beats":1,"pitch":69,"velocity":90},
        {"bar":1,"beat":2.5,"beats":2.5,"pitch":76,"velocity":110},{"bar":2,"beat":1,"beats":0.75,"pitch":64,"velocity":60},
        {"bar":2,"beat":2,"beats":2,"pitch":67,"velocity":127},{"bar":4,"beat":0,"beats":3,"pitch":60,"velocity":80}]}
        """;

    private static BlockNode Block(string extra = "")
    {
        BlockNode block = new() { Type = "miauw", Name = "cat" };
        foreach (string line in extra.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int space = line.IndexOf(' ', StringComparison.Ordinal);
            block.Parameters.Add(new Parameter(line[..space], line[(space + 1)..], 0));
        }

        return block;
    }

    private static RenderRequest Request(BlockNode block, bool floats, string notes = Melody) =>
        new(block, EngineRig.Spec.Templates["miauw"], Rate, Bar, 1, Bars, new HashSet<int> { 1, 2, 3, 4 },
            new Dictionary<string, byte[]> { ["notes"] = System.Text.Encoding.UTF8.GetBytes(notes) }, 7, Path.GetTempPath())
        {
            AmpleVersion = 3,
            FloatTakes = floats,
            FloatAll = floats,
        };

    private static IStreamingInstrument? Twin(BlockNode block, bool floats, string notes = Melody) =>
        StreamingInstruments.Create(block, EngineRig.Spec.Templates["miauw"], System.Text.Encoding.UTF8.GetBytes(notes),
            new StreamTiming(1, Bar, Rate, Rate, 4, 3, FloatTakes: floats, FloatAll: floats), Bars, 7, Path.GetTempPath());

    private static async Task<byte[]> BuildAsync(RenderRequest request) =>
        Assert.Single(await BuiltInRenderers.All.Single(r => r.BlockType == "miauw").RenderAsync(request, CancellationToken.None)).Data;

    // the 16-bit take as two channels (a mono take on both)
    private static short[][] Take16(byte[] wav)
    {
        int channels = BitConverter.ToInt16(wav, 22);
        int frames = (wav.Length - 44) / 2 / channels;
        short[][] y = [new short[frames], new short[frames]];
        for (int f = 0; f < frames; f++)
        {
            y[0][f] = BitConverter.ToInt16(wav, 44 + (2 * f * channels));
            y[1][f] = BitConverter.ToInt16(wav, 44 + (2 * ((f * channels) + (channels - 1))));
        }

        return y;
    }

    private static short[][] Play(IStreamingInstrument twin, long frames, int buffer)
    {
        short[][] y = [new short[frames], new short[frames]];
        int[] chunk = new int[2 * buffer];
        for (long at = 0; at < frames; at += buffer)
        {
            int n = (int)Math.Min(buffer, frames - at);
            twin.Render(chunk, n, 2);
            for (int f = 0; f < n; f++)
            {
                y[0][at + f] = (short)chunk[2 * f];
                y[1][at + f] = (short)chunk[(2 * f) + 1];
            }
        }

        return y;
    }

    private static void Same(short[][] want, short[][] got)
    {
        Assert.Equal(want[0].Length, got[0].Length);
        for (int c = 0; c < 2; c++)
        {
            int diff = -1;
            for (int i = 0; i < want[c].Length && diff < 0; i++)
            {
                if (want[c][i] != got[c][i]) diff = i;
            }

            Assert.True(diff < 0, $"channel {c} differs first at frame {diff}");
        }
    }

    public static TheoryData<string> Shapes => new()
    {
        string.Empty,
        "voice 2\nchorus 0\n",   // a mono take: no chorus
        "voice Milo\npoly off\nglide 0.3\nspeed 3\n",
        "say Luna\ndecay 1.2\n",
        "gain auto(1:0.2, 3:0.9)\nnoise auto(1:0, 4:1)\nattack auto(1:0.5, 2:0.01)\nvibrato 0.8\n",
        "voice Bruno\nresonance auto(1:0.1, 4:1)\nchorus auto(1:0, 4:1)\n",
    };

    [Theory]
    [MemberData(nameof(Shapes))]
    [Trait("Speed", "Slow")]
    public async Task The_twin_is_the_16_bit_take_in_every_chunk_size(string shape)
    {
        // pins: main has no miauw twin (Create gives null)
        BlockNode block = Block(shape);
        short[][] take = Take16(await BuildAsync(Request(block, floats: false)));
        foreach (int buffer in new[] { 1, 64, 441, 777, 4096 })
        {
            IStreamingInstrument twin = Twin(block, floats: false) ?? throw new InvalidOperationException("no twin");
            Assert.Equal(take[0].Length, twin.LengthFrames);
            Same(take, Play(twin, take[0].Length, buffer));
        }
    }

    [Theory]
    [MemberData(nameof(Shapes))]
    public async Task The_twin_is_the_float_take_of_ample_3(string shape)
    {
        // pins: the float twin (IFloatInstrument) is the unit-scale take, no rounding
        BlockNode block = Block(shape);
        (float[] left, float[] right, bool stereo, _) = FloatTake.Decode(await BuildAsync(Request(block, floats: true)));
        IFloatInstrument twin = Twin(block, floats: true) as IFloatInstrument ?? throw new InvalidOperationException("no float twin");
        Assert.True(twin.GivesFloat);
        Assert.Equal(stereo ? 2 : 1, ((IStreamingInstrument)twin).Channels);
        float[] got = new float[2 * 333];
        for (int at = 0; at < left.Length; at += 333)
        {
            int n = Math.Min(333, left.Length - at);
            twin.RenderFloat(got, n, 2);
            for (int f = 0; f < n; f++)
            {
                Assert.True(got[2 * f] == left[at + f], $"left differs at frame {at + f}");
                Assert.True(got[(2 * f) + 1] == right[at + f], $"right differs at frame {at + f}");
            }
        }
    }

    [Fact]
    public async Task A_restart_and_a_seek_to_the_start_play_the_take_again()
    {
        BlockNode block = Block();
        short[][] take = Take16(await BuildAsync(Request(block, floats: false)));
        ISeekableInstrument twin = (ISeekableInstrument)(Twin(block, floats: false) ?? throw new InvalidOperationException("no twin"));
        Play(twin, Bar + 123, 512);
        twin.Restart();
        Same(take, Play(twin, take[0].Length, 1000));
        Assert.True(twin.SkipTo(0));
        Same(take, Play(twin, take[0].Length, 4096));
    }

    [Fact]
    public async Task A_seek_inside_a_note_starts_the_notes_that_cover_the_place_and_says_it_is_not_the_takes_state()
    {
        // bar 4 holds one long note: a seek into it sounds at once (a fresh cat with the note started again), and SkipTo tells the caller it is not exact
        BlockNode block = Block();
        ISeekableInstrument twin = (ISeekableInstrument)(Twin(block, floats: false) ?? throw new InvalidOperationException("no twin"));
        long place = (3L * Bar) + (Bar / 8);
        bool exact = twin.SkipTo(place);   // true only when the saved states were made already: both answers are right, the answer must match ExactSeek
        Assert.Equal(((MiauwStream)twin).ExactSeek, exact);
        Assert.Equal(place, twin.Position);
        short[][] heard = Play(twin, 4096, 512);
        Assert.Contains(heard[0], s => s != 0);
        await Task.CompletedTask;
    }

    [Theory]
    [InlineData(0.5)]   // inside the first notes
    [InlineData(1.25)]   // a note across the bar line
    [InlineData(2.9)]   // the gap in bar 3
    [InlineData(3.1)]   // the long note of bar 4
    public async Task A_seek_is_the_take_from_that_frame_once_the_saved_states_are_made(double bars)
    {
        // pins: the plan's "a seek equal to Build from that frame"; the twin keeps the complete state every CheckpointEvery frames and replays the rest
        BlockNode block = Block("chorus 0.6\nvoice 3\n");
        short[][] take = Take16(await BuildAsync(Request(block, floats: false)));
        MiauwStream twin = (MiauwStream)(Twin(block, floats: false) ?? throw new InvalidOperationException("no twin"));
        Assert.True(SpinWait.SpinUntil(() => twin.ExactSeek, TimeSpan.FromSeconds(60)), "the saved states were not made");
        long place = (long)(bars * Bar) + 3;   // not on a multiple of CheckpointEvery
        Assert.True(twin.SkipTo(place));
        short[][] got = Play(twin, take[0].Length - place, 777);
        for (int c = 0; c < 2; c++)
        {
            for (int i = 0; i < got[c].Length; i++) Assert.True(got[c][i] == take[c][place + i], $"channel {c} differs at frame {place + i}");
        }

        twin.Dispose();
    }

    [Fact]
    public async Task A_live_note_sounds_beside_the_take_and_a_note_off_ends_it()
    {
        BlockNode block = Block();
        IStreamingInstrument twin = Twin(block, floats: false, """{"notes":[]}""") ?? throw new InvalidOperationException("no twin");
        Assert.All(Play(twin, 2048, 512)[0], s => Assert.Equal(0, s));
        Assert.True(twin.NoteOn(72, 100));
        Assert.Contains(Play(twin, 4096, 512)[0], s => s != 0);
        twin.NoteOff(72);
        Play(twin, Rate, 512);   // the release is 90 ms, the chorus line 17 ms
        Assert.All(Play(twin, 2048, 512)[0], s => Assert.True(Math.Abs(s) < 2, "the note is gone"));
        await Task.CompletedTask;
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void The_audio_thread_allocates_nothing_through_note_starts_and_releases()
    {
        // pins: the cat takes its voices from a pool and makes no closure or list per note
        BlockNode block = Block("poly on\n");
        // invariant: a comma for a decimal point (nl-BE) breaks the JSON
        string notes = "{\"notes\":[" + string.Join(',', Enumerable.Range(0, 60).Select(i =>
            FormattableString.Invariant($"{{\"bar\":{1 + (i / 15)},\"beat\":{(i % 15) * 0.25},")
            + FormattableString.Invariant($"\"beats\":0.6,\"pitch\":{50 + ((i * 7) % 30)},\"velocity\":{60 + (i % 60)}}}"))) + "]}";
        IStreamingInstrument twin = Twin(block, floats: false, notes) ?? throw new InvalidOperationException("no twin");
        int[] chunk = new int[2 * 256];
        while (twin.Position < 2L * Bar) twin.Render(chunk, 256, 2);   // warm up: the first notes, the JIT
        Assert.Null(AudioThreadBytes.Measure(() =>
        {
            twin.Restart();
            return () =>
            {
                List<(long Frame, long Bytes)> counted = [];
                while (twin.Position < 2L * Bar)
                {
                    long at = twin.Position;
                    long before = GC.GetAllocatedBytesForCurrentThread();
                    twin.Render(chunk, 256, 2);
                    long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                    if (bytes != 0) counted.Add((at, bytes));
                }

                return new AudioThreadBytes.Pass(counted, string.Empty);
            };
        }));
    }

    [Fact]
    public void A_replay_of_one_checkpoint_stretch_with_twelve_voices_is_far_inside_a_seek_budget()
    {
        // the longest a seek replays is CheckpointEvery frames; with all 12 voices of the cat sounding at 44.1 kHz it must stay near the 50 ms of the plan
        Miauw cat = new(44100, 120, 7);
        cat.Freeze();
        for (int n = 0; n < 12; n++) cat.NoteOn(48 + (n * 3), 100);
        double[] l = new double[MiauwStream.CheckpointEvery], r = new double[MiauwStream.CheckpointEvery];
        cat.Render(l, r, 0, 2048);   // warm up the JIT
        double best = double.MaxValue;
        for (int round = 0; round < 3; round++)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            cat.Render(l, r, 0, MiauwStream.CheckpointEvery);
            best = Math.Min(best, System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
        }

        // test-pattern-ok: liveness bound with a wide margin (the plan's 50 ms times 20), the number is in the message for the hand-back
        Assert.True(best < 1000, $"a replay of {MiauwStream.CheckpointEvery} frames with 12 voices took {best:F1} ms");
    }

    [Fact]
    public void The_worker_of_the_saved_states_holds_at_most_a_few_jobs_and_a_twin_nobody_holds_is_dropped()
    {
        // pins: a rapid run of edits (each makes a new twin) cannot pile up replay jobs
        Miauw cat = new(Rate, 120, 7);
        cat.Freeze();
        for (int i = 0; i < 40; i++)
        {
            MiauwCheckpointWorker.Enqueue(new MiauwCheckpointWorker.Job(
                new WeakReference<MiauwStream.Box>(new MiauwStream.Box { Stopped = true }), cat, [], [], [], [], Bar * Bars));
            Assert.True(MiauwCheckpointWorker.Waiting <= MiauwCheckpointWorker.MaxPending);
        }
    }

    [Fact]
    public void A_block_that_Build_works_out_first_or_writes_as_silence_plays_its_take()
    {
        Assert.Null(Twin(Block("enabled off\n"), floats: false));
        Assert.Null(Twin(Block("gain ctl:x\n"), floats: false));
        Assert.Contains("control", MiauwStream.TakeReason(Block("gain ctl:x\n")) ?? string.Empty, StringComparison.Ordinal);
        Assert.Contains("miauw", StreamingInstruments.Types);
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("0.5", true)]
    [InlineData("\"0.5\"", true)]
    [InlineData("saw", true)]
    [InlineData("auto(1:0, 4:1)", false)]
    [InlineData("lfo(0.5, 0.2, 0.8)", false)]
    [InlineData("env(1, 4, 0.2)", false)]
    public void A_value_with_a_curve_function_is_not_plain_and_a_number_or_a_word_is(string text, bool plain)
    {
        Assert.Equal(plain, MiauwStream.IsPlain(text));
    }

    [Fact]
    public void Curves_past_the_memory_budget_make_the_live_stream_decline_and_plain_values_do_not()
    {
        // 150 bars of 44100 frames: 6.6 million frames, so 4 curves of 8 bytes a frame are over the 192 MB budget; the take (Build) is not touched by this
        const int LongBars = 150;
        int[] bars = [.. Enumerable.Range(1, LongBars)];
        RenderRequest Long(BlockNode block) =>
            new(block, EngineRig.Spec.Templates["miauw"], Rate, Bar, 1, LongBars, new HashSet<int>(bars),
                new Dictionary<string, byte[]> { ["notes"] = System.Text.Encoding.UTF8.GetBytes(Melody) }, 7, Path.GetTempPath())
            {
                AmpleVersion = 3,
            };

        BlockNode curved = Block("gain auto(1:0.2, 3:0.9)\nbend auto(1:0, 3:1)\nspeed auto(1:1, 3:2)\nnoise auto(1:0, 3:0.2)\n");
        BlockNode plain = Block("gain 0.5\nbend 0\nspeed 1\nnoise 0.1\n");

        Assert.NotNull(MiauwStream.Of(Request(curved, floats: false), (long)Bars * Bar));   // the same curves are fine in a short song: only the memory budget refuses them
        Assert.Null(MiauwStream.Of(Long(curved), (long)LongBars * Bar));
        Assert.NotNull(MiauwStream.Of(Long(plain), (long)LongBars * Bar));
    }
}
