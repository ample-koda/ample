using Ample.Audio.Streaming;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>A knob or a curve of a block whose tone runs on from the start of the song, turned late in it: the audio thread never walks there itself.</summary>
public sealed class TurnWithRunningCountsTests
{
    private const int Rate = 44100, Buffer = 480;
    private const long Late = 9L * 60 * Rate;
    private static readonly StreamTiming Timing = new(1, 2 * Rate, Rate, Rate, 4, 4, false, false);

    [Fact]
    public void The_block_plays_on_until_the_new_counts_are_known_and_a_drag_ends_on_its_last_value()
    {
        IStreamingEffect old = Known("0");
        IStreamingEffect reference = Known("0");
        FuseChainVoice voice = new(new Level(), [("ring", old, new BlockMeter())]);
        voice.Makers["ring"] = (_, values, _) => StreamingEffects.Create("ringmod", values, Rate, 2, timing: Timing);
        long at = Late;
        int[] Pull()
        {
            int[] sound = new int[2 * Buffer];
            Assert.Equal(Buffer, voice.Pull(sound, Buffer));
            at += Buffer;
            return sound;
        }

        int[] Of(IStreamingEffect effect)
        {
            int[] sound = [.. Enumerable.Repeat(Level.Value, 2 * Buffer)];
            effect.Process(sound, Buffer, at - Buffer);
            return sound;
        }

        for (int i = 0; i < 20; i++) Assert.Equal(Pull(), Of(reference));
        BlockNode node = new() { Name = "ring", Type = "ringmod" };
        for (int step = 1; step <= 6; step++) Assert.True(voice.Turn(node, Values($"auto(1:{step}, 200:12)"), "stereo"));
        Assert.Equal(Pull(), Of(reference));   // nine minutes of counts are not there yet: it plays on as it was

        IStreamingEffect last = Known("auto(1:6, 200:12)");
        bool ended = SpinWait.SpinUntil(() => Pull().SequenceEqual(Of(last)), TimeSpan.FromSeconds(60));   // test-pattern-ok: a hang limit
        Assert.True(ended, "the last value of the drag was never heard");
        for (int i = 0; i < 20; i++) Assert.Equal(Pull(), Of(last));
    }

    private static Func<string, string> Values(string rate) => name => name switch
    {
        "wobble_rate" => rate,
        "wobble_depth" => "40",
        _ => string.Empty,
    };

    private static IStreamingEffect Known(string rate)
    {
        IStreamingEffect made = StreamingEffects.WithPlaces(() => StreamingEffects.Create("ringmod", Values(rate), Rate, 2, timing: Timing), out PlacesAhead ahead)!;
        ahead.Ask();
        Assert.True(SpinWait.SpinUntil(() => ahead.Reach(Late), TimeSpan.FromSeconds(60)));   // test-pattern-ok: a hang limit
        return made;
    }

    private sealed class Level : IFuseInput
    {
        public const int Value = 9000;
        private long next = Late;

        public int Channels => 2;

        public TakeStream? FirstTake => null;

        public int SampleRate => Rate;

        public int Contiguous() => Buffer;

        public long NextFrame() => next;

        public int Pull(Span<int> into, int frames)
        {
            into[..(frames * 2)].Fill(Value);
            next += frames;
            return frames;
        }

        public void ReadyNow()
        {
        }

        public void RetireAll()
        {
        }

        public void SeekTo(long frame) => next = frame;
    }
}
