using Ample.Audio.Instruments;

namespace Ample.Core.Tests.Instruments;

/// <summary>
/// A SoundFont is shared by blocks that render at the same time (finding 165): the limits of its samples hold for all of them together. The other thread is
/// started at the moment that counts, from the function that opens the font, so nothing here depends on timing.
/// </summary>
public sealed class Sf3ConcurrentDecodeTests
{
    [Fact]
    public void Two_blocks_that_decode_two_samples_at_once_share_the_room()
    {
        Font font = new(compressed: true);
        int length = new Font(compressed: true).Bank.ReadSampleData(0).Length;
        font.Bank.MaxDecodedFrames = length + 10;
        long keptAtTheSecond = -1;
        Other second = new(() => font.Bank.ReadSampleData(1));
        font.Opened = turn =>
        {
            if (turn == 1) second.StartAndMeet(() => font.Opens > 1);
            else keptAtTheSecond = font.Bank.DecodedFrames;
        };

        Assert.Equal(length, font.Bank.ReadSampleData(0).Length);
        Assert.Contains("AMP5311", Assert.IsType<Sf2FormatException>(second.End()).Message, StringComparison.Ordinal);
        Assert.Equal(length, keptAtTheSecond);   // the second one began when the first was counted, with 10 frames of room
        Assert.Equal(length, font.Bank.DecodedFrames);
    }

    [Fact]
    public void Two_blocks_that_want_the_same_sample_decode_it_once()
    {
        Font font = new(compressed: true);
        short[]? other = null;
        Other second = new(() => other = font.Bank.ReadSampleData(0));
        font.Opened = turn => { if (turn == 1) second.StartAndMeet(() => font.Opens > 1); };

        short[] mine = font.Bank.ReadSampleData(0);
        Assert.Null(second.End());
        Assert.Same(mine, other);
        Assert.Equal(1, font.Opens);
        Assert.Equal(mine.Length, font.Bank.DecodedFrames);
    }

    [Fact]
    public void A_sample_that_fails_gives_its_turn_and_its_room_back()
    {
        Font font = new(compressed: true);
        font.Opened = turn => { if (turn == 1) throw new IOException("the disk is away"); };
        Assert.Throws<IOException>(() => font.Bank.ReadSampleData(0));
        Assert.Equal(0, font.Bank.DecodedFrames);
        short[]? later = null;
        Other second = new(() => later = font.Bank.ReadSampleData(0));
        second.Start();
        Assert.Null(second.End());
        Assert.NotEmpty(later!);
    }

    [Fact]
    public void A_copy_that_two_blocks_made_at_once_is_kept_and_counted_once()
    {
        Font font = new(compressed: false);
        using Barrier both = new(2);
        font.Opened = _ => Meet(both);
        int[]? first = null, second = null;
        Other other = new(() => second = font.Bank.ReadSampleFrames(0));
        other.Start();
        first = font.Bank.ReadSampleFrames(0);
        Assert.Null(other.End());
        Assert.Same(first, second);
        Assert.Equal(first.Length * 4L, font.Bank.CachedBytes);

        int[]? low = null, lowToo = null;
        Func<int[]> make = () => { Meet(both); return new int[100]; };
        other = new(() => lowToo = font.Bank.Smoothed(0, 7, make));
        other.Start();
        low = font.Bank.Smoothed(0, 7, make);
        Assert.Null(other.End());
        Assert.Same(low, lowToo);
        Assert.Equal((first.Length + 100) * 4L, font.Bank.CachedBytes);
    }

    private static void Meet(Barrier both) => Assert.True(both.SignalAndWait(TimeSpan.FromSeconds(30)), "the other block did not come");

    // a font that counts how often its samples are read from the file
    private sealed class Font
    {
        private int opens;

        public Font(bool compressed)
        {
            byte[] ogg = Convert.FromBase64String(Sf2FeatureTests.Tone);
            byte[] font = Sf2Fixture.Build([("tone", 0, (100u, 5000u), 60)], [("i", [new Sf2Fixture.Zone((Sf2Fixture.SampleId, 0))])],
                [("Lead", 5, 0, [new Sf2Fixture.Zone((Sf2Fixture.Instrument, 0))])], ogg: compressed ? ogg : null);
            Bank = Sf2Reader.Read(() =>
            {
                if (Opened is { } hook) hook(Interlocked.Increment(ref opens));
                return new MemoryStream(font, writable: false);
            });
            Opened = _ => { };
            if (!compressed) return;
            Sf2Sample first = Bank.Samples[0];
            Bank.Samples.Add(new Sf2Sample { Type = first.Type, ByteStart = first.ByteStart, ByteEnd = first.ByteEnd, Rate = first.Rate, LaidOut = false });
        }

        public Sf2Bank Bank { get; }

        public Action<int>? Opened { get; set; }

        public int Opens => Volatile.Read(ref opens);
    }

    // the other block, on a thread of its own
    private sealed class Other
    {
        private readonly Thread thread;
        private Exception? raised;

        public Other(Action work) => thread = new Thread(() =>
        {
            try { work(); }
            catch (Exception ex) { raised = ex; }
        })
        { IsBackground = true };

        public void Start() => thread.Start();

        // starts the other block and comes back when it either came through or stands waiting for this one
        public void StartAndMeet(Func<bool> cameThrough)
        {
            thread.Start();
            Assert.True(SpinWait.SpinUntil(() => cameThrough() || !thread.IsAlive || (thread.ThreadState & ThreadState.WaitSleepJoin) != 0, TimeSpan.FromSeconds(30)),
                "the other block neither came through nor waits");
        }

        public Exception? End()
        {
            Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "the other block did not end");
            return raised;
        }
    }
}
