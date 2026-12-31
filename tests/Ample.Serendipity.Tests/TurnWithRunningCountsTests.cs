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

    /// <summary>
    /// A twin whose counts will not come is never handed to the audio thread (its first buffer would walk there itself): the block plays on as it was, and
    /// the turn is said not to be heard.
    /// </summary>
    /// <param name="fault">What the count threw, or null for counts that stand still.</param>
    /// <param name="says">What is said.</param>
    [Theory]
    [InlineData("InvalidOperationException: the curve", "could not be worked out (InvalidOperationException: the curve)")]
    [InlineData(null, "stand still")]
    [InlineData(null, "do not catch up with the song")]   // places keep coming, and the song runs on faster: no wait without an end
    public void A_twin_whose_counts_do_not_come_is_not_handed_over_and_that_is_said(string? fault, string says)
    {
        IStreamingEffect reference = Known("0");
        FuseChainVoice voice = new(new Level(), [("ring", Known("0"), new BlockMeter())]);
        NeverThere never = new() { Fault = fault, Rises = says.StartsWith("do not", StringComparison.Ordinal) };
        Closing? made = null;
        voice.Makers["ring"] = (_, values, _) =>
        {
            StreamingEffects.Reads(never, Timing);
            // the count that never comes is the only one that is read, unless the row lets places rise: the counts of a rate that moves are
            // worked out meanwhile, and on a fast machine their places came between two looks ("do not catch up" where "stand still" was meant)
            return made = new Closing(never.Rises ? StreamingEffects.Create("ringmod", values, Rate, 2, timing: Timing)! : Known("0"));
        };
        string? told = null;
        voice.TurnNotHeard = (block, why) => Volatile.Write(ref told, block + ": " + why);
        long at = Late;
        int[] Pull()
        {
            int[] sound = new int[2 * Buffer];
            Assert.Equal(Buffer, voice.Pull(sound, Buffer));
            at += Buffer;
            return sound;
        }

        int[] Old()
        {
            int[] sound = [.. Enumerable.Repeat(Level.Value, 2 * Buffer)];
            reference.Process(sound, Buffer, at - Buffer);
            return sound;
        }

        int standStill = FuseChainVoice.StandStillMs;
        FuseChainVoice.StandStillMs = 300;
        try
        {
            Assert.True(voice.Turn(new BlockNode { Name = "ring", Type = "ringmod" }, Values("auto(1:6, 200:12)"), "stereo"));
            bool said = SpinWait.SpinUntil(   // test-pattern-ok: a hang limit
                () =>
                {
                    for (int i = 0; never.Rises && i < 64; i++) Pull();   // the song plays on, faster than the places come
                    return Volatile.Read(ref told) is not null;
                },
                TimeSpan.FromSeconds(30));
            Assert.True(said, "nothing was said");
            Assert.Equal("ring: its running counts " + says, told);
            Assert.True(made!.Closed, "the twin that is never heard was left open");
            for (int i = 0; i < 20; i++)
            {
                int[] heard = Pull();
                Assert.Equal(Old(), heard);   // the rate that moves was never heard: the twin of before plays
            }
        }
        finally
        {
            FuseChainVoice.StandStillMs = standStill;
        }
    }

    // a count of which no further place comes
    private sealed class NeverThere : PlaceLanes.IFill
    {
        public long Order { get; set; }

        private readonly long made = Environment.TickCount64;

        // places that keep coming, 50 a second, of which none is ever the one that is asked: the song runs on as fast
        public bool Rises { get; init; }

        public int Done => Rises ? 3 + (int)((Environment.TickCount64 - made) / 20) : 3;

        public bool More => false;

        public string? Fault { get; set; }

        public bool Reaches(long sample) => false;

        public void Want(long sample)
        {
        }

        public bool FillOne() => false;
    }

    // a twin that says whether it was closed, as one with a host of its own must be
    private sealed class Closing(IStreamingEffect inner) : IStreamingEffect, IDisposable
    {
        public bool Closed { get; private set; }

        public string BlockType => inner.BlockType;

        public bool Exact => inner.Exact;

        public int LatencyFrames => inner.LatencyFrames;

        public void Process(Span<int> interleaved, int frames) => inner.Process(interleaved, frames);

        public void Process(Span<int> interleaved, int frames, long takeFrame) => inner.Process(interleaved, frames, takeFrame);

        public void Reset() => inner.Reset();

        public void Dispose() => Closed = true;
    }

    [Fact]
    public void What_a_turn_that_gives_up_says_is_said_on_the_thread_of_the_window()
    {
        // who listens to the status writes in the window (MainWindow.Listen.cs), and the turn gives up on a thread of the pool
        System.Windows.Threading.Dispatcher? ui = null;
        using ManualResetEventSlim started = new();
        Thread window = new(() =>
        {
            ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            started.Set();
            System.Windows.Threading.Dispatcher.Run();
        });
        window.Start();
        Assert.True(started.Wait(TimeSpan.FromSeconds(30)));
        try
        {
            int saidOn = -1;
            string? said = null;
            using ManualResetEventSlim heard = new();
            Action<string, string> say = FuseChainHost.OnThread(ui!, (block, why) =>
            {
                (saidOn, said) = (Environment.CurrentManagedThreadId, block + ": " + why);
                heard.Set();
            });
            Thread pool = new(() => say("ring", "why"));   // not the thread of the window, as the turn that gives up
            pool.Start();
            Assert.True(pool.Join(TimeSpan.FromSeconds(30)));
            Assert.True(heard.Wait(TimeSpan.FromSeconds(30)), "nothing was said");
            Assert.Equal(window.ManagedThreadId, saidOn);
            Assert.Equal("ring: why", said);
        }
        finally
        {
            ui!.InvokeShutdown();
            window.Join(TimeSpan.FromSeconds(30));
        }
    }

    [Fact]
    public void A_thread_without_a_dispatcher_is_not_taken_for_the_window()
    {
        // Dispatcher.CurrentDispatcher would make one that nobody runs: what is said through it is lost
        bool none = false, stillNone = false;
        Thread plain = new(() =>
        {
            none = FuseChainHost.WindowThread() is null;
            stillNone = System.Windows.Threading.Dispatcher.FromThread(Thread.CurrentThread) is null;
        });
        plain.Start();
        Assert.True(plain.Join(TimeSpan.FromSeconds(30)));
        Assert.True(none, "a thread without a dispatcher was taken for the window");
        Assert.True(stillNone, "asking made a dispatcher");
    }

    [Fact]
    public void A_twin_for_a_block_that_cannot_take_it_is_closed()
    {
        // under the top a turn that changes the look-ahead is refused, and a block that left has no stage: the twin was made already
        FuseChainVoice voice = new(new Level(), [("ring", Known("0"), new BlockMeter())]);
        Closing? made = null;
        voice.Makers["gone"] = (_, values, _) => made = new Closing(StreamingEffects.Create("ringmod", values, Rate, 2, timing: Timing)!);
        Assert.False(voice.Turn(new BlockNode { Name = "gone", Type = "ringmod" }, Values("0"), "stereo"));
        Assert.True(made!.Closed, "the twin of a block that is not in the chain was left open");
    }

    // a turn that throws while it waits left the block waiting for good: every later turn was put behind it and never heard
    [Fact]
    public void A_turn_that_throws_is_said_and_the_next_turn_of_the_block_is_heard()
    {
        FuseChainVoice voice = new(new Level(), [("ring", Known("0"), new BlockMeter())]);
        NeverThere never = new();
        bool fails = true;
        voice.Makers["ring"] = (_, values, _) =>
        {
            if (!fails) return Known(values("wobble_rate"));
            StreamingEffects.Reads(never, Timing);
            return new Breaks(StreamingEffects.Create("ringmod", values, Rate, 2, timing: Timing)!);
        };
        string? told = null;
        voice.TurnNotHeard = (block, why) => Volatile.Write(ref told, block + ": " + why);
        int standStill = FuseChainVoice.StandStillMs;
        FuseChainVoice.StandStillMs = 300;
        try
        {
            BlockNode node = new() { Name = "ring", Type = "ringmod" };
            Assert.True(voice.Turn(node, Values("auto(1:6, 200:12)"), "stereo"));
            Assert.True(voice.Turn(node, Values("auto(1:7, 200:12)"), "stereo"));   // waits behind the first
            Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref told) is not null, TimeSpan.FromSeconds(30)), "nothing was said");   // test-pattern-ok: a hang limit
            Assert.Equal("ring: InvalidOperationException: this twin cannot be closed", told);
            fails = false;
            IStreamingEffect last = Known("5");
            Assert.True(voice.Turn(node, Values("5"), "stereo"));
            long at = Late;
            bool heard = SpinWait.SpinUntil(   // test-pattern-ok: a hang limit
                () =>
                {
                    int[] sound = new int[2 * Buffer], want = [.. Enumerable.Repeat(Level.Value, 2 * Buffer)];
                    Assert.Equal(Buffer, voice.Pull(sound, Buffer));
                    last.Process(want, Buffer, at);
                    at += Buffer;
                    return sound.SequenceEqual(want);
                },
                TimeSpan.FromSeconds(30));
            Assert.True(heard, "the turn after the one that threw was never heard");
        }
        finally
        {
            FuseChainVoice.StandStillMs = standStill;
        }
    }

    // throws when it is closed
    private sealed class Breaks(IStreamingEffect inner) : IStreamingEffect, IDisposable
    {
        public string BlockType => inner.BlockType;

        public bool Exact => inner.Exact;

        public int LatencyFrames => inner.LatencyFrames;

        public void Process(Span<int> interleaved, int frames) => inner.Process(interleaved, frames);

        public void Process(Span<int> interleaved, int frames, long takeFrame) => inner.Process(interleaved, frames, takeFrame);

        public void Reset() => inner.Reset();

        public void Dispose() => throw new InvalidOperationException("this twin cannot be closed");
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
