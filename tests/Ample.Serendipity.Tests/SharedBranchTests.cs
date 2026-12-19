using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

public class SharedBranchTests
{
    [Fact]
    public async Task A_tap_tells_whether_it_has_frames_while_another_tap_pulls_the_branch()
    {
        // Forever Electric under load (2026-12-17): a worker asked a tap of a shared branch whether it had frames and waited on the branch's lock
        // while another tap rendered the branch inside it
        using ManualResetEventSlim release = new(false);
        Held held = new(release);
        SharedBranch shared = new(new FuseChainVoice(held, []));
        FuseChainVoice first = shared.Tap("first"), second = shared.Tap("second");
        Task pulling = Task.Factory.StartNew(() => first.Pull(new int[512 * 2], 512), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        try
        {
            Assert.True(held.Entered.Wait(5000), "the first tap pulls the branch");
            Task<int> asked = Task.Factory.StartNew(() => second.Input.Contiguous(), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            Assert.True(await Task.WhenAny(asked, Task.Delay(1000)) == asked, "the question does not wait for the pull");
        }
        finally
        {
            release.Set();
            await pulling.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    [Fact]
    public void A_tap_further_behind_than_the_history_plays_again_after_one_gap()
    {
        // Transcendence in Pulse with a start buffer of 1 s (2026-12-17): a key tap deep in the tree read the kick bus 2 s ahead of its tap in the
        // premix, the history held 1.5 s, so the premix tap fell behind it on every read and the kick, drums, perc and leads stayed silent
        SharedBranch shared = new(new FuseChainVoice(new Counting(), []), historyFrames: 4096);
        FuseChainVoice ahead = shared.Tap("key"), behind = shared.Tap("mix");
        ahead.SeekTo(0);
        behind.SeekTo(0);
        int[] buffer = new int[512 * 2];
        for (int k = 0; k < 20; k++) Assert.Equal(512, ahead.Pull(buffer, 512));   // 10240 frames ahead, more than the history holds
        long behindAt = 0, wrong = 0, read = 0;
        for (int k = 0; k < 200; k++)
        {
            Assert.Equal(512, ahead.Pull(buffer, 512));
            int got = behind.Pull(buffer, 512);
            for (int f = 0; f < got; f++, behindAt++)
            {
                if (k >= 40)
                {
                    read++;
                    if (buffer[f * 2] != Counting.Of(behindAt)) wrong++;
                }
            }
        }

        Assert.True(read > 40000, $"the tap behind read {read} frames");
        Assert.Equal(0, wrong);
        Assert.True(shared.HistoryFrames >= 10240, $"the history grew to {shared.HistoryFrames} frames");
    }

    [Fact]
    public void A_tap_ahead_of_the_branch_pulls_it_on_and_the_tap_behind_keeps_its_frames()
    {
        // a seek of the tap behind went last, so the branch stood behind the deep tap: that tap got silence on every read and never caught up
        SharedBranch shared = new(new FuseChainVoice(new Counting(), []), historyFrames: 4096);
        FuseChainVoice ahead = shared.Tap("key"), behind = shared.Tap("mix");
        ahead.SeekTo(30000);
        behind.SeekTo(20000);
        int[] buffer = new int[512 * 2];
        long aheadAt = 30000, behindAt = 20000, wrong = 0;
        for (int k = 0; k < 100; k++)
        {
            int got = behind.Pull(buffer, 512);
            for (int f = 0; f < got; f++, behindAt++) wrong += buffer[f * 2] == Counting.Of(behindAt) ? 0 : 1;
            got = ahead.Pull(buffer, 512);
            for (int f = 0; f < got; f++, aheadAt++) wrong += buffer[f * 2] == Counting.Of(aheadAt) ? 0 : 1;
        }

        Assert.Equal(0, wrong);
        Assert.Equal(0, shared.Misses);
        Assert.True(aheadAt > 70000 && behindAt > 60000, $"ahead at {aheadAt}, behind at {behindAt}");
    }

    // an input that gives the number of each frame (plus one), so a test sees which frame a tap got
    private sealed class Counting : IFuseInput
    {
        private long at;

        public int Channels => 2;

        public TakeStream? FirstTake => null;

        public int SampleRate => 44100;

        public static int Of(long frame) => (int)(frame % 30000) + 1;

        public int Contiguous() => 4096;

        public long NextFrame() => at;

        public int Pull(Span<int> into, int frames)
        {
            for (int f = 0; f < frames; f++, at++) into[f * 2] = into[(f * 2) + 1] = Of(at);
            return frames;
        }

        public void ReadyNow()
        {
        }

        public void RetireAll()
        {
        }

        public void SeekTo(long to) => at = to;
    }

    // an input whose pull waits until the test lets it go
    private sealed class Held(ManualResetEventSlim release) : IFuseInput
    {
        public ManualResetEventSlim Entered { get; } = new(false);

        public int Channels => 2;

        public TakeStream? FirstTake => null;

        public int SampleRate => 44100;

        public int Contiguous() => 512;

        public long NextFrame() => 0;

        public int Pull(Span<int> into, int frames)
        {
            Entered.Set();
            release.Wait(10000);
            into[..(frames * 2)].Clear();
            return frames;
        }

        public void ReadyNow()
        {
        }

        public void RetireAll()
        {
        }

        public void SeekTo(long to)
        {
        }
    }
}
