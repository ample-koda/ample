using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// A4 of plan/live-all: the live twin of the speech block. Every word of words mode and every utterance of text mode is a unit;
/// the twin is the build's take bit for bit, an edit of one word makes that word only,
/// a gain change makes none, and the audio thread only copies. Each case fails on main (there is no SpeechUnitMemo and no SpeechStream).
/// </summary>
public sealed class SpeechStreamTests
{
    private const int Rate = 22050;
    private const int Bar = Rate * 2;
    private const int Bars = 2;

    private const string Notes = """
        {"notes":[{"bar":1,"beat":0,"beats":1,"pitch":60,"velocity":100},{"bar":1,"beat":1.5,"beats":1,"pitch":64,"velocity":90},
        {"bar":2,"beat":0,"beats":2,"pitch":67,"velocity":110}]}
        """;

    private static BlockNode Block(string text, string extra = "")
    {
        BlockNode block = new() { Type = "speech", Name = "voice" };
        block.Parameters.Add(new Parameter("mode", "words", 0));
        block.Parameters.Add(new Parameter("engine", "retro", 0));
        block.Parameters.Add(new Parameter("text", "\"" + text + "\"", 0));
        foreach (string line in extra.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int space = line.IndexOf(' ', StringComparison.Ordinal);
            block.Parameters.Add(new Parameter(line[..space], line[(space + 1)..], 0));
        }

        return block;
    }

    private static RenderRequest Request(BlockNode block, bool floats = false) =>
        new(block, EngineRig.Spec.Templates["speech"], Rate, Bar, 1, Bars, new HashSet<int> { 1, 2 },
            new Dictionary<string, byte[]> { ["notes"] = System.Text.Encoding.UTF8.GetBytes(Notes) }, 5, Path.GetTempPath())
        {
            AmpleVersion = 3,
            FloatTakes = floats,
            FloatAll = floats,
        };

    private static async Task<byte[]> BuildAsync(RenderRequest request) =>
        (await BuiltInRenderers.All.Single(r => r.BlockType == "speech").RenderAsync(request, CancellationToken.None)).First(o => o.Role is "out" or "audio").Data;

    private static SpeechStream Ready(RenderRequest request, SpeechUnitMemo memo)
    {
        SpeechStream stream = SpeechStream.Of(request, memo) ?? throw new InvalidOperationException("no twin");
        Assert.True(SpinWait.SpinUntil(() => stream.Ready || stream.Failed, TimeSpan.FromSeconds(120)), "the take was not made");
        Assert.False(stream.Failed);
        return stream;
    }

    private static short[] Play(SpeechStream stream, int buffer)
    {
        stream.Restart();
        short[] y = new short[stream.LengthFrames];
        int[] chunk = new int[buffer];
        for (int at = 0; at < y.Length; at += buffer)
        {
            int n = Math.Min(buffer, y.Length - at);
            stream.Render(chunk, n, 1);
            for (int f = 0; f < n; f++) y[at + f] = (short)chunk[f];
        }

        return y;
    }

    [Fact]
    public async Task The_twin_is_the_16_bit_take_in_any_chunk_size_and_a_seek_is_exact()
    {
        RenderRequest request = Request(Block("one two three"));
        byte[] wav = await BuildAsync(request);
        short[] take = new short[(wav.Length - 44) / 2];
        for (int i = 0; i < take.Length; i++) take[i] = BitConverter.ToInt16(wav, 44 + (2 * i));
        Assert.Contains(take, s => s != 0);
        using SpeechStream stream = Ready(request, new SpeechUnitMemo());
        foreach (int buffer in new[] { 1, 64, 441, 4096 }) Assert.Equal(take, Play(stream, buffer));
        Assert.True(stream.SkipTo(Bar + 777));
        int[] one = new int[100];
        stream.Render(one, 100, 1);
        Assert.Equal(take.Skip(Bar + 777).Take(100).Select(s => (int)s), one);
    }

    [Fact]
    public async Task The_twin_is_the_float_take_of_ample_3()
    {
        RenderRequest request = Request(Block("one two three"), floats: true);
        (float[] want, _, _, _) = FloatTake.Decode(await BuildAsync(request));
        using SpeechStream stream = Ready(request, new SpeechUnitMemo());
        Assert.True(stream.GivesFloat);
        float[] got = new float[want.Length];
        stream.RenderFloat(got, want.Length, 1);
        Assert.Equal(want, got);
    }

    [Fact]
    public async Task An_edit_of_one_word_makes_that_word_only_and_a_gain_change_makes_none()
    {
        SpeechUnitMemo memo = new();
        using (Ready(Request(Block("one two three")), memo))
        {
        }

        Assert.Equal(3, memo.Renders);
        Assert.Equal(0, memo.Hits);

        RenderRequest edited = Request(Block("one four three"));
        using (SpeechStream stream = Ready(edited, memo))
        {
            Assert.Equal(4, memo.Renders);   // the new word only
            Assert.Equal(2, memo.Hits);
            // the memo changes nothing in the bytes: the take is what a build with no memo gives
            byte[] wav = await BuildAsync(edited);
            short[] want = new short[(wav.Length - 44) / 2];
            for (int i = 0; i < want.Length; i++) want[i] = BitConverter.ToInt16(wav, 44 + (2 * i));
            Assert.Equal(want, Play(stream, 512));
        }

        RenderRequest quieter = Request(Block("one four three", "gain -6 dB\n"));
        using (SpeechStream stream = Ready(quieter, memo))
        {
            Assert.Equal(4, memo.Renders);
            Assert.Equal(5, memo.Hits);
            byte[] wav = await BuildAsync(quieter);
            Assert.Equal(BitConverter.ToInt16(wav, 44 + (2 * 30000)), (short)Play(stream, 512)[30000]);
        }

        // another pitch of one word is another unit (the note moved)
        string moved = Notes.Replace("\"pitch\":64", "\"pitch\":71", StringComparison.Ordinal);
        RenderRequest higher = Request(Block("one four three")) with { Inputs = new Dictionary<string, byte[]> { ["notes"] = System.Text.Encoding.UTF8.GetBytes(moved) } };
        using (Ready(higher, memo))
        {
        }

        Assert.Equal(5, memo.Renders);
    }

    [Fact]
    public void The_memory_of_the_memo_is_bounded()
    {
        SpeechUnitMemo memo = new(maxBytes: 1000);
        for (int i = 0; i < 20; i++) memo.Put("k" + i, new SpeechUnit(new short[100], [], 0));
        Assert.True(memo.Bytes <= 1000);
        Assert.False(memo.TryGet("k0", out _));
        Assert.True(memo.TryGet("k19", out _));
    }

    private static async Task<short[][]> TakeAsync(RenderRequest request)
    {
        // what BuildEngine keeps: the renderer, the levels of the clip, then its bend
        IReadOnlyList<RenderOutput> made = await BuiltInRenderers.All.Single(r => r.BlockType == "speech").RenderAsync(request, CancellationToken.None);
        byte[] data = PitchBend.Apply(ClipControls.Apply(made, request, CancellationToken.None), request, CancellationToken.None).First(o => o.Role is "out" or "audio").Data;
        (StereoBuffer sound, _) = ChannelAudio.Decode(data);
        return ChannelAudio.IsStereo(data) ? [sound.Left, sound.Right] : [sound.Left];
    }

    private static short[][] PlayStereo(SpeechStream stream, int frames)
    {
        int[] both = new int[2 * frames];
        stream.Render(both, frames, 2);
        return [[.. both.Where((_, i) => i % 2 == 0).Select(v => (short)v)], [.. both.Where((_, i) => i % 2 == 1).Select(v => (short)v)]];
    }

    public static TheoryData<string, string> Voices() => new()
    {
        { "text", "engine retro" }, { "text", "engine humanico" }, { "text", "engine flite" }, { "text", "engine flite\npitch_range auto(1:0, 2:80)\npause_scale auto(1:1, 2:3)" },
        { "text", "engine flite\ngain auto(1:-30, 2:0)\nlevel peak" }, { "text", "engine flite\nlevel matched\nbrightness 6" },
        { "words", "engine flite\nlevel peak" }, { "words", "engine flite\ngain lfo(2, -12, 0)\nrate auto(1:0.8, 2:1.5)" }, { "words", "engine humanico\nduration_policy gate" },
    };

    [Theory]
    [MemberData(nameof(Voices))]
    public async Task Every_mode_engine_and_moving_value_is_the_take_of_the_build(string mode, string lines)
    {
        RenderRequest request = Request(Made(mode, "Hello there, little comet. Fly.", lines));
        short[][] take = await TakeAsync(request);
        Assert.Contains(take[0], s => s != 0);
        SpeechUnitMemo memo = new();
        using (SpeechStream first = Ready(request, memo)) Assert.Equal(take[0], Play(first, 480));
        using SpeechStream again = Ready(request, memo);   // from the memo: the same samples
        Assert.True(memo.Hits > 0);
        Assert.Equal(take[0], Play(again, 480));
    }

    private static BlockNode Made(string mode, string text, string lines)
    {
        BlockNode block = Block(text);
        block.Parameters.Clear();
        foreach (string line in (lines + "\nmode " + mode).Split('\n'))
        {
            int space = line.IndexOf(' ', StringComparison.Ordinal);
            block.Parameters.Add(new Parameter(line[..space], line[(space + 1)..], 0));
        }

        block.Parameters.Add(new Parameter("text", "\"" + text + "\"", 0));
        return block;
    }

    [Theory]
    [InlineData("\"controls\":[{\"cc\":7,\"unit\":\"db\",\"value\":\"auto(1:0, 2:-20)\"},{\"cc\":10,\"unit\":\"pan\",\"value\":\"-40\"}]")]
    [InlineData("\"bend\":\"auto(1:0, 2:200)\"")]
    public async Task The_levels_and_the_bend_of_the_clip_are_in_it(string more)
    {
        string notes = Notes.TrimEnd().TrimEnd('}') + "," + more + "}";
        RenderRequest request = Request(Block("one two three")) with { Inputs = new Dictionary<string, byte[]> { ["notes"] = System.Text.Encoding.UTF8.GetBytes(notes) } };
        short[][] take = await TakeAsync(request);
        using SpeechStream stream = Ready(request, new SpeechUnitMemo());
        short[][] live = PlayStereo(stream, take[0].Length);
        Assert.Equal(take[0], live[0]);
        Assert.Equal(take[^1], live[1]);
        Assert.Equal(take.Length, stream.Channels);
    }

    // a knob: the voice goes on as it was until the new one is there, then fades to it; nothing is silent and no step is larger than the two takes and the fade make
    [Fact]
    public async Task A_new_value_goes_on_with_the_old_voice_and_fades_to_the_new_one()
    {
        SpeechUnitMemo memo = new();
        RenderRequest before = Request(Block("one two three")), after = Request(Block("one two three", "gain -12 dB\n"));
        short[] old = (await TakeAsync(before))[0], fresh = (await TakeAsync(after))[0];
        using SpeechStream playing = Ready(before, memo);
        int at = Enumerable.Range(5000, 20000).MaxBy(i => Math.Abs((int)old[i])) - 100;
        Assert.True(playing.SkipTo(at - 512));
        int[] chunk = new int[512];
        playing.Render(chunk, 512, 1);

        using SpeechStream turned = SpeechStream.Of(after, memo)!;
        Assert.True(((IRetunableInstrument)turned).CanTakeOver(playing));
        Assert.True(turned.TakeOver(playing));
        Assert.True(await turned.Finished.WaitAsync(TimeSpan.FromSeconds(60)));
        int[] next = new int[2048];
        turned.Render(next, 2048, 1);
        for (int i = 0; i < 2048; i++)
        {
            double share = i < SpeechStream.FadeFrames ? (SpeechStream.FadeFrames - i) / (SpeechStream.FadeFrames + 1.0) : 0;
            Assert.InRange(next[i], (fresh[at + i] * (1 - share)) + (old[at + i] * share) - 1.01, (fresh[at + i] * (1 - share)) + (old[at + i] * share) + 1.01);
        }

        Assert.Equal(fresh[at + 2047], next[2047]);
    }

    // twenty turns in a row, none of them waited for: there is always a voice, and the last value is the one that stays
    [Fact]
    public async Task A_knob_that_keeps_turning_is_never_silent_and_ends_at_its_last_value()
    {
        SpeechUnitMemo memo = new();
        SpeechStream playing = Ready(Request(Block("one two three")), memo);
        int[] chunk = new int[64];
        playing.Render(chunk, 64, 1);
        RenderRequest last = Request(Block("one two three"));
        for (int turn = 1; turn <= 20; turn++)
        {
            last = Request(Block("one two three", FormattableString.Invariant($"gain -{turn} dB\nrate {1 + (turn * 0.02)}\n")));
            SpeechStream turned = SpeechStream.Of(last, memo)!;
            Assert.True(turned.TakeOver(playing));
            turned.Render(chunk, 64, 1);
            Assert.Equal(0, turned.Underruns);
            playing = turned;
        }

        Assert.True(await playing.Finished.WaitAsync(TimeSpan.FromSeconds(60)));
        short[] take = (await TakeAsync(last))[0];
        Assert.Equal(take, Play(playing, 512));
    }

    [Fact]
    public async Task A_voice_the_build_refuses_leaves_the_old_one_sounding()
    {
        SpeechUnitMemo memo = new();
        RenderRequest good = Request(Block("one two three"));
        using SpeechStream playing = Ready(good, memo);
        using SpeechStream bad = SpeechStream.Of(Request(Block("one", "tuning sideways\n")), memo)!;
        Assert.True(bad.TakeOver(playing));
        Assert.False(await bad.Finished.WaitAsync(TimeSpan.FromSeconds(60)));
        Assert.True(bad.Failed);
        Assert.Equal((await TakeAsync(good))[0], Play(bad, 512));
    }

    // a fault of a kind nobody counted on, on the thread that makes the takes, ended the program (without the catch this test ends the test host)
    [Fact]
    public async Task A_fault_of_any_kind_is_a_take_that_failed_and_the_next_one_is_made()
    {
        SpeechUnitMemo memo = new();
        RenderRequest good = Request(Block("one two three"));
        using SpeechStream bad = SpeechStream.Of(good with { Inputs = new Dictionary<string, byte[]>(good.Inputs, new OnlyHere()) }, memo)!;
        Assert.False(await bad.Finished.WaitAsync(TimeSpan.FromSeconds(60)));
        Assert.True(bad.Failed);
        using SpeechStream next = Ready(good, memo);
        Assert.True(next.Ready);
    }

    // the inputs of a request that can be read on the thread of the test only: the thread that makes the take gets an exception of another kind
    private sealed class OnlyHere : IEqualityComparer<string>
    {
        private readonly Thread here = Thread.CurrentThread;

        public bool Equals(string? x, string? y) => string.Equals(x, y, StringComparison.Ordinal);

        public int GetHashCode(string obj) =>
            ReferenceEquals(here, Thread.CurrentThread) ? StringComparer.Ordinal.GetHashCode(obj) : throw new NotSupportedException("not on this thread");
    }

    [Fact]
    public void The_audio_thread_allocates_nothing_also_while_a_new_voice_comes_in()
    {
        SpeechUnitMemo memo = new();
        using SpeechStream first = Ready(Request(Block("one two three")), memo), second = Ready(Request(Block("one two three", "gain -6 dB\n")), memo);
        int[] chunk = new int[512];
        for (int i = 0; i < 10; i++) first.Render(chunk, 512, 1);
        Assert.True(second.TakeOver(first));
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 80; i++) second.Render(chunk, 512, 1);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    // Pulse and an export work ahead of the sound and would hear the silence before the voice is made
    [Fact]
    public void Only_the_live_tree_gets_this_twin()
    {
        Assert.DoesNotContain("speech", StreamingInstruments.Types);
        Assert.True(StreamingInstruments.PlaysInRealTime("speech"));
        Assert.NotNull(StreamingInstruments.TakeReason(Block("one"), null));
        Assert.Null(StreamingInstruments.Create(Block("one"), EngineRig.Spec.Templates["speech"], System.Text.Encoding.UTF8.GetBytes(Notes),
            Ample.Testing.TwinTimings.Sixteen(1, Bar, Rate, Rate), Bars, 5, Path.GetTempPath()));
    }
}
