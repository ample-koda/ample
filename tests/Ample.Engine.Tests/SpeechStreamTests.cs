using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// A4 of plan/live-all: the live twin of the speech block in words mode. Every word is a unit; the twin is the build's take bit for bit, an edit of one word makes that word only,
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

    [Fact]
    public void Text_mode_and_level_peak_play_their_take_and_the_audio_thread_allocates_nothing()
    {
        BlockNode text = Block("one two");
        text.Parameters.RemoveAll(p => p.Name == "mode");
        Assert.NotNull(SpeechStream.TakeReason(text));
        Assert.Null(SpeechStream.Of(Request(text), new SpeechUnitMemo()));
        Assert.NotNull(SpeechStream.TakeReason(Block("one", "level peak\n")));

        using SpeechStream stream = Ready(Request(Block("one two three")), new SpeechUnitMemo());
        int[] chunk = new int[512];
        for (int i = 0; i < 10; i++) stream.Render(chunk, 512, 1);
        stream.Restart();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 80; i++) stream.Render(chunk, 512, 1);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
