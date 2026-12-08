using System.IO;
using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Stairway.Performance;
using Ample.Stairway.Playback;
using NAudio.Wave;

namespace Ample.Stairway.Tests;

/// <summary>
/// L3, the set as it plays (plan/native-studio-performance.md 3, 5, 6): the lanes are swaps of one tree, a launch is a hand-over on a frame of the set, a
/// scene lands on one frame, a stop is silence from its frame, a lap is the take from its start again. The tree is pulled here as the audio thread pulls
/// it (no device, no rings), and compared with the clips' own takes.
/// </summary>
public sealed class PerformanceSetTests
{
    private const int Rate = 44100;
    private const int Bar = 4410;   // a short bar keeps the test quick: a tenth of a second
    private const int Lap = 2 * Bar;

    private sealed class Clip(double hz, int seed)
    {
        private readonly byte[] wav = Wav(hz, seed);

        public List<TakeStream> Takes { get; } = [];

        public TakeStream Take()
        {
            TakeStream take = new(new WaveFileReader(new MemoryStream(wav)), Rate, 2, "clip");
            take.SetLoop(0, take.LengthFrames);
            Takes.Add(take);
            return take;
        }

        public ClipSound Sound() => new(new FuseChainVoice(Take(), []), new FuseChainVoice(Take(), []), Lap, [], false, string.Empty);

        // the clip's own take from its frame 0, pulled alone: what the set must give from the frame it was launched on
        public int[] Reference(int frames)
        {
            FuseChainVoice alone = new(Take(), []);
            int[] all = new int[frames * 2];
            Pulled(alone, Takes, all, frames, null);
            return all;
        }
    }

    private static PerformanceSet Set(params string[] lanes)
    {
        PerformanceLayout layout = PerformanceLayout.Empty;
        foreach (string l in lanes) layout = layout.AddLane(l).Layout!;
        return new PerformanceSet(layout, new StreamTiming(1, Bar, Rate, Rate, 4), workers: null);
    }

    [Fact]
    public async Task A_cue_that_changes_twice_quickly_never_seeks_a_clip_twice_at_once_and_the_clip_ends_at_the_last_cue()
    {
        using PerformanceSet set = Set("drums", "bass");
        Clip a = new(220, 1), b = new(330, 2);
        set.Use("drums", "a", a.Sound());
        set.Use("bass", "b", b.Sound());
        SceneEntry[] entries = [new("drums", SceneIntent.Start, "a"), new("bass", SceneIntent.Start, "b")];
        List<Task> seeks = [];
        for (int round = 0; round < 40; round++)
        {
            set.StartSkipFrames = (round % 2 == 0 ? 3 : 5) * Bar;   // the cue box changes its mind again and again while the earlier seek still runs
            seeks.Add(set.PreSeekAsync(entries));
        }

        set.StartSkipFrames = 7 * Bar;   // the last cue
        seeks.Add(set.PreSeekAsync(entries));
        await Task.WhenAll(seeks);   // no seek faults: they ran one after the other
        Assert.True(seeks.All(t => t.IsCompletedSuccessfully));
        foreach ((string lane, string clip) in new[] { ("drums", "a"), ("bass", "b") })
        {
            FuseChainVoice branch = set.SoundOf(lane, clip)!.First;
            long wanted = ClipInput.PlacedOf(branch) + (7 * Bar);
            if (branch.LoopFrames > 0) wanted %= branch.LoopFrames;
            Assert.Equal(wanted, branch.Position + branch.LatencyFrames + branch.OutputLatencyFrames);   // it ended at the last cue
        }
    }

    [Fact]
    public void A_clip_that_came_in_before_the_tick_is_kept_when_its_sound_is_made_again_and_its_next_lap_plays()
    {
        // the frozen deck of the DJ check: the audio thread took the launch in between the tick's check and its refresh, a Pulse remake refreshed the lane,
        // and the lane lost track of the clip that played (no lap after it, and the old sound could be retired under it)
        Clip a = new(220, 7);
        using PerformanceSet set = Set("lead");
        set.Use("lead", "a", a.Sound());
        Assert.Equal(Bar, set.Engine.LaunchScene([new("lead", SceneIntent.Start, "a")]));
        int[] early = new int[(Bar + 960) * 2];
        Pulled(set.Voice, a.Takes, early, Bar + 960, null);   // the audio thread passes the launch frame; no tick yet
        set.Use("lead", "a", a.Sound());   // the clip is made again (a take landed) before the tick runs
        int frames = Lap + (Lap / 2);
        int[] later = new int[frames * 2];
        Pulled(set.Voice, a.Takes, later, frames, set);
        int lapEnds = Bar + Lap - (Bar + 960);   // where the first lap ends inside the later buffer
        Assert.Contains(later.Skip((lapEnds + 480) * 2), s => s != 0);   // the next lap came in: the lane is not silent after its first lap
    }

    [Fact]
    public void A_deck_runner_can_be_made_and_gives_the_mixer_of_A_the_length_of_its_echo()
    {
        using PerformanceSet a = Set("drums");
        using PerformanceSet b = Set("drums");
        DeckRunner runner = new(a, b, []);
        Assert.False(runner.BStarted);
        Assert.True(a.Mixer.EchoFrames > 0);
        Assert.Equal(0.0, b.Mixer.Echo);
    }

    [Fact]
    public void A_scene_of_3_clips_starts_on_one_frame_bit_for_bit_the_clips_takes_from_that_frame()
    {
        Clip a = new(220, 1), b = new(330, 2), c = new(55, 3);
        using PerformanceSet set = Set("drums", "bass", "keys");
        set.Use("drums", "a", a.Sound());
        set.Use("bass", "b", b.Sound());
        set.Use("keys", "c", c.Sound());
        long at = set.Engine.LaunchScene([new("drums", SceneIntent.Start, "a"), new("bass", SceneIntent.Start, "b"), new("keys", SceneIntent.Start, "c")]);
        Assert.Equal(Bar, at);   // the first bar line after the horizon
        int frames = Bar + Lap + (Lap / 2);   // the scene, a whole lap and half of the next one
        int[] got = Play(set, [a, b, c], frames);
        int[] ra = a.Reference(2 * Lap), rb = b.Reference(2 * Lap), rc = c.Reference(2 * Lap);
        for (int i = 0; i < 2 * Bar; i++) Assert.Equal(0, got[i]);   // nothing before the frame
        Assert.Contains(ra, s => s != 0);
        for (int f = Bar; f < frames; f++)
        {
            int own = (f - Bar) % Lap;   // the second lap is the take from its start again
            for (int ch = 0; ch < 2; ch++)
            {
                int i = (own * 2) + ch;
                int want = FixedAudio.Limit((long)ra[i] + rb[i] + rc[i], true);
                if (got[(f * 2) + ch] != want)
                {
                    int firstGot = Array.FindIndex(got, s => s != 0) / 2, firstRef = Array.FindIndex(ra, s => s != 0) / 2;
                    Assert.Fail($"frame {f} channel {ch}: {got[(f * 2) + ch]}, the three takes give {want} (the set first sounds at frame {firstGot}, the take at its frame {firstRef})");
                }
            }
        }

        // the engine saw the three come in on the one frame (each lap after it is the set's, not a new start)
        Assert.Equal<(string, long)?>(("a", Bar), set.Engine.PlayingOn("drums"));
        Assert.Equal<(string, long)?>(("b", Bar), set.Engine.PlayingOn("bass"));
        Assert.Equal<(string, long)?>(("c", Bar), set.Engine.PlayingOn("keys"));
    }

    [Fact]
    public void A_launch_replaces_the_clip_of_its_lane_on_one_frame_and_a_stop_is_silence_from_its_frame()
    {
        Clip a = new(220, 4), b = new(440, 5);
        using PerformanceSet set = Set("lead");
        set.Use("lead", "a", a.Sound());
        set.Use("lead", "b", b.Sound());
        Assert.Equal(Bar, set.Engine.Launch("lead", "a"));
        // a start can land only where the rings have not rendered yet (the horizon: the read-ahead of the chain, with the key lock about two thousand frames,
        // and a chunk), so the launches are asked early enough in a bar for this short bar of 4410 frames
        int[] first = Play(set, [a, b], Bar + (Bar / 4));
        Assert.Equal(2 * Bar, set.Engine.Launch("lead", "b"));   // the next bar line, inside a's first lap
        int[] second = Play(set, [a, b], Bar - (Bar / 4));
        Assert.Equal(3 * Bar, set.Engine.Stop("lead"));
        int[] third = Play(set, [a, b], Bar + (Bar / 2));
        int[] all = [.. first, .. second, .. third];
        int[] ra = a.Reference(Lap), rb = b.Reference(Lap);
        for (int f = Bar; f < 2 * Bar; f++) Assert.Equal(ra[(f - Bar) * 2], all[f * 2]);
        for (int f = 2 * Bar; f < 3 * Bar; f++) Assert.Equal(rb[(f - (2 * Bar)) * 2], all[f * 2]);   // b from its start, a not one frame more
        for (int f = 3 * Bar; f < all.Length / 2; f++) Assert.Equal(0, all[f * 2]);
    }

    [Fact]
    public void A_clip_of_a_block_the_song_places_later_starts_with_its_own_sound_at_once()
    {
        // the branch of a block placed at bar 4 is silent before its place (PlacedInput); the clip reads it from there, so it sounds from its launch
        Clip a = new(330, 6);
        long place = 3 * Bar;
        FuseChainVoice Placed() => new(new PlacedInput(new TakeInput(a.Take()), place, Lap), []) { PlacedAt = place };
        using PerformanceSet set = Set("lead");
        set.Use("lead", "a", new ClipSound(Placed(), Placed(), Lap, [], false, string.Empty));
        Assert.Equal(Bar, set.Engine.Launch("lead", "a"));
        int[] got = Play(set, [a], 2 * Bar);
        int[] ra = a.Reference(Bar);
        for (int f = Bar; f < 2 * Bar; f++) Assert.Equal(ra[(f - Bar) * 2], got[f * 2]);
    }

    [Fact]
    public void The_crossfader_is_exact_at_its_ends()
    {
        Assert.Equal((1.0, 0.0), LaneGain.Crossfade(0));
        Assert.Equal((0.0, 1.0), LaneGain.Crossfade(1));
        (double ga, double gb) = LaneGain.Crossfade(0.5);
        Assert.Equal(1.0, (ga * ga) + (gb * gb), 12);   // equal power in the middle
        LaneGain unity = new();
        int[] s = [1000, -1000, 32767, -32768];
        unity.Process(s, 2);
        Assert.Equal([1000, -1000, 32767, -32768], s);   // unity passes the samples as they are
        unity.Set(0);
        unity.Process(s, 2);   // the ramp reaches 0 at the end of the buffer
        Assert.Equal(0, s[2]);
        Assert.Equal(0, s[3]);
    }

    // pulled as the audio thread pulls the set, 480 frames at a time, with the UI timer's tick between buffers (the laps are set there)
    private static int[] Play(PerformanceSet set, Clip[] clips, int frames)
    {
        int[] all = new int[frames * 2];
        List<TakeStream> takes = [.. clips.SelectMany(c => c.Takes)];
        Pulled(set.Voice, takes, all, frames, set);
        return all;
    }

    private static void Pulled(FuseChainVoice top, IReadOnlyList<TakeStream> takes, int[] into, int frames, PerformanceSet? set)
    {
        int done = 0;
        while (done < frames)
        {
            for (int guard = 0; guard < 5000 && !top.Ready(); guard++)
            {
                foreach (TakeStream t in takes) t.Pump();
                Thread.Sleep(1);
            }

            foreach (TakeStream t in takes) t.Pump();
            int n = Math.Min(480, frames - done);
            int got = top.Pull(into.AsSpan(done * 2, n * 2), n);
            Assert.Equal(n, got);
            done += n;
            set?.Tick();
        }
    }

    // two laps' worth of a tone with noise under it, stereo, at the song's rate
    private static byte[] Wav(double hz, int seed)
    {
        using MemoryStream bytes = new();
        using (WaveFileWriter writer = new(bytes, new WaveFormat(Rate, 16, 2)))
        {
            Random noise = new(seed);
            short[] pcm = new short[Lap * 2];
            for (int f = 0; f < Lap; f++)
            {
                pcm[2 * f] = (short)((9000 * Math.Sin(2 * Math.PI * hz * f / Rate)) + noise.Next(-900, 900));
                pcm[(2 * f) + 1] = (short)((7000 * Math.Sin(2 * Math.PI * hz * 1.01 * f / Rate)) + noise.Next(-900, 900));
            }

            writer.WriteSamples(pcm, 0, pcm.Length);
        }

        return bytes.ToArray();
    }
}
