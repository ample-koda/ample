using System.IO;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>The log of the gaps in the live sound: a line per block, what the ring held, and not more than one in a second.</summary>
public sealed class RingGapsTests
{
    private static readonly DateTime Now = new(2026, 12, 30, 23, 1, 2, 500, DateTimeKind.Local);

    private static RingGapRow Row(long gaps, string block = "lead", long ring = 1) => new(ring, block, gaps, true, 30, 3.24, 10, Now.AddMilliseconds(-155));

    [Fact]
    public void A_gap_is_one_line_with_its_time_and_what_the_ring_held()
    {
        RingGaps gaps = new();
        Assert.Empty(gaps.Look([], [Row(0)], Now, 40));
        Assert.Equal(["2026-12-30T23:01:02.345 lead: 1 gap, short ring of 30 ms, held 3.2 of 10.0 ms asked, output 40 ms"], gaps.Look([], [Row(1)], Now, 40));
        Assert.Empty(gaps.Look([], [Row(1)], Now.AddSeconds(5), 40));   // told once
    }

    [Fact]
    public void A_block_has_one_line_in_a_second_and_loses_no_gap()
    {
        RingGaps gaps = new();
        Assert.Single(gaps.Look([], [Row(1)], Now, 40));
        Assert.Empty(gaps.Look([], [Row(4)], Now.AddMilliseconds(300), 40));
        Assert.True(gaps.Waits);
        Assert.Single(gaps.Look([], [Row(4), Row(1, "bass", 2)], Now.AddMilliseconds(400), 40));   // another block does not wait for it
        Assert.Contains("lead: 3 gaps", Assert.Single(gaps.Look([], [Row(4), Row(1, "bass", 2)], Now.AddSeconds(1), 40)), StringComparison.Ordinal);
        Assert.False(gaps.Waits);
    }

    // Pins: a jump, a Stop or another song took the ring away, and the gaps that waited for their second were never written
    [Fact]
    public void A_ring_that_goes_with_a_gap_that_waits_has_its_line_at_once()
    {
        RingGaps gaps = new();
        gaps.Look([], [Row(1)], Now, 40);
        Assert.Empty(gaps.Look([], [Row(4)], Now.AddMilliseconds(300), 40));
        Assert.Contains("lead: 4 gaps", Assert.Single(gaps.Look([Row(5)], [], Now.AddMilliseconds(400), 40)), StringComparison.Ordinal);
        Assert.False(gaps.Waits);
    }

    [Fact]
    public void At_Stop_nothing_waits()
    {
        RingGaps gaps = new();
        gaps.Look([], [Row(1)], Now, 40);
        Assert.Contains("lead: 1 gap,", Assert.Single(gaps.Look([], [Row(2)], Now.AddMilliseconds(300), 40, last: true)), StringComparison.Ordinal);
        Assert.False(gaps.Waits);
    }

    [Fact]
    public void A_new_ring_of_the_same_block_counts_from_nothing()
    {
        RingGaps gaps = new();
        gaps.Look([], [Row(7)], Now, 40);
        Assert.Contains("lead: 2 gaps", Assert.Single(gaps.Look([Row(7)], [Row(2, ring: 2)], Now.AddSeconds(3), 40)), StringComparison.Ordinal);
    }

    // the ring notes what it had when it was asked for more; nobody fills it here. What it counted is there after it went
    [Fact]
    public void A_ring_says_what_it_held_when_it_was_empty_also_after_it_went()
    {
        using FuseWorkers none = new(0);
        FuseBranch branch = new(new FuseChainVoice(new Steady(), []), none, 44100);
        branch.TryFill();
        int[] got = new int[2 * 1000];
        DateTime before = DateTime.Now;
        branch.ReadInTime(got, 1000);
        RingGapRow row = RingGaps.RowOf(branch);
        Assert.Equal((1L, FuseBranch.ChunkFrames, 1000), (row.Gaps, branch.LastGap.Had, branch.LastGap.Asked));
        Assert.InRange(row.When, before.AddSeconds(-1), DateTime.Now.AddSeconds(1));
        Assert.Equal(1000 / 44.1, row.AskedMs, 3);
        Assert.False(none.AnyGone);
        branch.RetireAll();
        Assert.Empty(none.All);
        Assert.Equal((row.Ring, 1L), Assert.Single(none.TakeGone()) is var left ? (left.Ring, left.Gaps) : default);
        Assert.False(none.AnyGone);
        branch.RetireAll();   // the tree and the hand-over of Pulse can both let one go: it is told once
        Assert.False(none.AnyGone);
    }

    [Fact]
    public async Task The_file_begins_again_when_it_is_large_and_keeps_the_one_before()
    {
        string folder = Directory.CreateTempSubdirectory("ample-gaps-").FullName;
        try
        {
            string path = Path.Combine(folder, "live-gaps.log");
            RingGapFile file = new(path, most: 10);
            _ = file.Add(["the first line"]);
            await file.Add(["the second line"]);
            Assert.Equal(["the second line"], await File.ReadAllLinesAsync(path));
            Assert.Equal(["the first line"], await File.ReadAllLinesAsync(Path.Combine(folder, "live-gaps.old.log")));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private sealed class Steady : IFuseInput
    {
        private long frame;

        public int Channels => 2;

        public TakeStream? FirstTake => null;

        public int SampleRate => 44100;

        public int Contiguous() => 4096;

        public long NextFrame() => frame;

        public int Pull(Span<int> into, int frames)
        {
            into[..(frames * 2)].Fill(500);
            frame += frames;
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
}
